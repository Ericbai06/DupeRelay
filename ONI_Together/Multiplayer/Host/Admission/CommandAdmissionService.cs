using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Host.Admission
{
    internal sealed class PreparedEncodedCommand
    {
        internal ISyncRegistration Registration { get; }
        internal SyncTargetId Target { get; }
        internal ImmutablePayload Payload { get; }

        internal PreparedEncodedCommand(
            ISyncRegistration registration,
            SyncTargetId target,
            ImmutablePayload payload)
        {
            Registration = registration;
            Target = target;
            Payload = payload;
        }
    }

        internal sealed class PreparedProposal
    {
        internal TrustedProposalIngress Ingress { get; }
        internal IReadOnlyList<PreparedEncodedCommand> Commands { get; }

        internal PreparedProposal(
            TrustedProposalIngress ingress,
            IReadOnlyList<PreparedEncodedCommand> commands)
        {
            Ingress = ingress;
            Commands = commands;
        }
    }

    internal sealed class CommandAdmissionService
    {
        private readonly ProposalRouter _router;
        private readonly SyncRegistry _executions;
        private readonly ITrustedProposalValidator _validator;
        private readonly HostCommandPlannerRegistry _planners;

        internal CommandAdmissionService(
            ProposalRouter router,
            SyncRegistry executions,
            ITrustedProposalValidator validator,
            HostCommandPlannerRegistry planners)
        {
            _router = router ?? throw new ArgumentNullException(nameof(router));
            _executions = executions ?? throw new ArgumentNullException(nameof(executions));
            _validator = validator ?? throw new ArgumentNullException(nameof(validator));
            _planners = planners ?? throw new ArgumentNullException(nameof(planners));
        }

        internal bool TryPrepare(
            TrustedProposalIngress ingress,
            HostPlanningSnapshot authority,
            IAuthorityPlanReservationCollector reservations,
            out PreparedProposal prepared,
            out CommandRejection rejection)
        {
            prepared = null;
            if (authority.IsTerminal)
                return Reject(CommandRejectionCode.InvalidCommand, "Authority generation is terminal.", out rejection);
            if (!_router.TryRoute(ingress.Intent.ProposalId, out IProposalRegistration proposalRegistration, out rejection))
                return false;
            rejection = _validator.Validate(ingress, proposalRegistration, authority);
            if (rejection != null) return false;
            if (!proposalRegistration.Decode(ingress.Intent.ProposalBytes,
                out ICommandProposal proposal, out string error))
                return Reject(CommandRejectionCode.InvalidPayload,
                    string.IsNullOrWhiteSpace(error) ? "Proposal decoder rejected the payload." : error,
                    out rejection);
            // Planning runs inside the guard, not outside it. A planner reads
            // live world state and refuses by throwing -- "this cell is
            // occupied", "this orientation is not permitted". Outside the
            // guard those throws left TryPrepare entirely, escaped the
            // coordinator, and reached the Harmony patch boundary, which
            // terminates the session: one player placing a building on a cell
            // another player had just filled took the whole game down instead
            // of getting their proposal refused.
            try
            {
                if (!_planners.TryPlan(ingress.Intent.ProposalId, ingress, proposal,
                    authority, reservations, out HostCommandPlan plan))
                    return Reject(CommandRejectionCode.UnknownRegistration,
                        "Frozen proposal registration has no matching host planner.", out rejection);
                if (TryEncodePlan(ingress, proposalRegistration, plan, authority, out prepared, out rejection))
                    return true;
            }
            catch (Exception exception)
            {
                rejection = new CommandRejection(CommandRejectionCode.InvalidCommand, exception.Message);
            }
            prepared = new PreparedProposal(
                ingress, Array.Empty<PreparedEncodedCommand>());
            return false;
        }

        private bool TryEncodePlan(
            TrustedProposalIngress ingress,
            IProposalRegistration proposalRegistration,
            HostCommandPlan plan,
            HostPlanningSnapshot authority,
            out PreparedProposal prepared,
            out CommandRejection rejection)
        {
            HashSet<RegistryId> allowed = new HashSet<RegistryId>(
                proposalRegistration.AllowedOutputRegistrations);
            List<PreparedEncodedCommand> commands = new List<PreparedEncodedCommand>();
            foreach (PreparedCommand command in plan.Commands)
            {
                if (!allowed.Contains(command.ExecutionRegistrationId)
                    || !_executions.TryGet(command.ExecutionRegistrationId, out ISyncRegistration registration))
                    return Reject(CommandRejectionCode.RegistrationMismatch,
                        "Planned execution registration is not declared by the proposal.", out prepared, out rejection);
                if (command.Target.Scope != registration.Scope)
                    return Reject(CommandRejectionCode.RegistrationMismatch,
                        "Planned target scope conflicts with its execution registration.", out prepared, out rejection);
                CommandRejection policyRejection = _validator.ValidatePlannedCommand(
                    ingress, proposalRegistration, registration, command, authority);
                if (policyRejection != null)
                {
                    prepared = null;
                    rejection = policyRejection;
                    return false;
                }
                ImmutablePayload encoded;
                try { encoded = registration.EncodePayload(command.Payload); }
                catch (ArgumentException exception)
                {
                    return Reject(CommandRejectionCode.InvalidPayload, exception.Message, out prepared, out rejection);
                }
                if (encoded.Length > registration.MaximumPayloadBytes)
                    return Reject(CommandRejectionCode.CommandTooLarge,
                        "Planned command payload exceeds its execution registration limit.", out prepared, out rejection);
                if (!TryValidatePreparedExecution(
                        registration,
                        command.Target,
                        encoded,
                        out string validationFailure))
                    return Reject(CommandRejectionCode.InvalidCommand,
                        validationFailure, out prepared, out rejection);
                commands.Add(new PreparedEncodedCommand(registration, command.Target, encoded));
            }
            prepared = new PreparedProposal(ingress, commands.AsReadOnly());
            rejection = null;
            return true;
        }

        private static bool TryValidatePreparedExecution(
            ISyncRegistration registration,
            SyncTargetId target,
            ImmutablePayload encoded,
            out string failure)
        {
            if (!registration.DecodePayload(
                    encoded, out ICommandPayload decoded, out string decodeFailure))
            {
                failure = string.IsNullOrWhiteSpace(decodeFailure)
                    ? "Execution codec rejected its prepared payload."
                    : decodeFailure;
                return false;
            }
            ImmutablePayload canonical = registration.EncodePayload(decoded);
            if (!canonical.Equals(encoded))
            {
                failure = "Prepared execution payload is not canonical.";
                return false;
            }
            if (!registration.ResolveTarget(
                    decoded,
                    target,
                    out IResolvedSyncTarget resolved,
                    out TargetResolutionFailure resolutionFailure))
            {
                failure = "Prepared execution target failed exact resolution: "
                    + resolutionFailure;
                return false;
            }
            if (resolved == null || !resolved.TargetId.Equals(target))
            {
                failure = "Prepared execution resolver returned a conflicting target.";
                return false;
            }
            failure = string.Empty;
            return true;
        }

        private static bool Reject(CommandRejectionCode code, string detail, out CommandRejection rejection)
        {
            rejection = new CommandRejection(code, detail);
            return false;
        }

        private static bool Reject(
            CommandRejectionCode code,
            string detail,
            out PreparedProposal prepared,
            out CommandRejection rejection)
        {
            prepared = null;
            return Reject(code, detail, out rejection);
        }
    }
}
