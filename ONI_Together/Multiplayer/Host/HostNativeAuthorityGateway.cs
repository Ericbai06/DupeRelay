using System;
using System.Collections.Generic;
using System.Threading;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Journal;
using ONI_Together.Multiplayer.Host.Transport;

namespace ONI_Together.Multiplayer.Host
{
    public sealed partial class HostAuthorityCoordinator
        : IHostNativeObservationCapturePort,
            IHostNativeAuthorityProofValidator,
            IHostNativeAuthorityAdmissionPort
    {
        private int _nextNativeOrdinal;
        private NativeCaptureGrant _activeNativeCapture;

        public void Capture(HostNativeObservationCapture capture)
        {
            if (capture == null)
                throw new ArgumentNullException(nameof(capture));
            var handoffs = new List<AuthorityDispatchHandoff>();
            try
            {
                lock (_gate.SyncRoot)
                    CaptureLocked(capture, handoffs);
                DispatchOutsideGate(handoffs);
            }
            catch (HostAuthorityTerminalException exception)
            {
                TerminalizeOutsideGate(exception);
                throw;
            }
        }

        public bool IsCurrentHostAuthority(HostNativeAuthorityProof proof)
        {
            if (proof == null)
                return false;
            lock (_gate.SyncRoot)
            {
                return !_terminal
                    && !_terminalFence.IsTripped
                    && _activeNativeCapture != null
                    && !_activeNativeCapture.IsPublished
                    && _activeNativeCapture.Matches(proof);
            }
        }

        public HostNativeObservationOutcome Admit(
            HostNativePreparedCommand command)
        {
            if (command == null)
                throw new ArgumentNullException(nameof(command));
            if (Monitor.IsEntered(_gate.SyncRoot))
            {
                NativeCaptureGrant active = _activeNativeCapture;
                if (active == null)
                    return Rejected("No host-native capture is awaiting admission.");
                return AdmitLocked(command, active.Handoffs);
            }

            var handoffs = new List<AuthorityDispatchHandoff>();
            HostNativeObservationOutcome outcome;
            try
            {
                lock (_gate.SyncRoot)
                    outcome = AdmitLocked(command, handoffs);
                DispatchOutsideGate(handoffs);
                return outcome;
            }
            catch (HostAuthorityTerminalException exception)
            {
                TerminalizeOutsideGate(exception);
                throw;
            }
        }

        private void CaptureLocked(
            HostNativeObservationCapture capture,
            ICollection<AuthorityDispatchHandoff> handoffs)
        {
            EnsureNativeCaptureWindow();
            NativeCaptureGrant grant = PrepareNativeCapture(capture, handoffs);
            _activeNativeCapture = grant;
            try
            {
                CompleteNativeCapture(grant);
            }
            catch
            {
                if (grant.IsPublished)
                    MarkTerminal();
                else
                    grant.Reservations.AbortBeforePublication();
                throw;
            }
            finally
            {
                _activeNativeCapture = null;
            }
        }

        private void EnsureNativeCaptureWindow()
        {
            EnsureActive();
            if (_cut.BlocksAdmissions)
            {
                throw new InvalidOperationException(
                    "Host-native admission is fenced between CUT and RESTORE.");
            }
            if (_activeNativeCapture != null)
            {
                throw new InvalidOperationException(
                    "A host-native capture is already awaiting admission.");
            }
        }

        private NativeCaptureGrant PrepareNativeCapture(
            HostNativeObservationCapture capture,
            ICollection<AuthorityDispatchHandoff> handoffs)
        {
            HostNativeCaptureEvidence evidence = HostNativeCaptureEvidence.Parse(capture);
            SequenceAllocation allocation = _sequencer.Preview(
                _scheduler.EarliestAdmissionTick);
            var publication = new NativeCapturePublication(
                allocation,
                new AuthorityPlanReservationTransaction(),
                handoffs);
            HostNativeAuthorityContext authority = CreateNativeAuthority(
                evidence, publication);
            HostNativeCapturePlan plan;
            try
            {
                plan = _ports.Admission.NativeCapturePlanner.Prepare(
                    capture, authority);
                evidence.ValidatePlan(plan, authority);
            }
            catch
            {
                publication.Reservations.AbortBeforePublication();
                throw;
            }
            return new NativeCaptureGrant(
                authority,
                new NativeCaptureValidation(evidence, plan),
                publication);
        }

        private HostNativeAuthorityContext CreateNativeAuthority(
            HostNativeCaptureEvidence evidence,
            NativeCapturePublication publication)
        {
            int ordinal = checked(_nextNativeOrdinal + 1);
            ulong authoritySequence = checked((ulong)publication.Allocation.Sequence);
            var proof = new HostNativeAuthorityProof(
                publication.Allocation.CanonicalGeneration.Value,
                publication.Allocation.Tick,
                authoritySequence,
                _lifecycleBinding.LifecycleBindingId);
            var ticket = new HostCausalTicket(
                publication.Allocation.CanonicalGeneration.Value,
                publication.Allocation.Tick,
                authoritySequence,
                ordinal);
            RandomStreamId stream = RandomStreamId.Command(
                publication.Allocation.CanonicalGeneration,
                evidence.WorldId,
                publication.Allocation.Sequence);
            return new HostNativeAuthorityContext(
                proof, ticket, stream, publication.Reservations);
        }

        private void CompleteNativeCapture(NativeCaptureGrant grant)
        {
            HostNativeObservationOutcome outcome =
                _ports.Admission.NativeObservations.Observe(
                    grant.Evidence.CreateObservation(grant.Authority, grant.Plan));
            if (!outcome.IsAccepted || !grant.IsPublished)
            {
                throw new InvalidOperationException(
                    "Host-native capture was not committed by its matching admission.");
            }
            _nextNativeOrdinal = grant.Ticket.NativeOrdinal;
        }

        private HostNativeObservationOutcome AdmitLocked(
            HostNativePreparedCommand command,
            ICollection<AuthorityDispatchHandoff> handoffs)
        {
            EnsureActive();
            NativeCaptureGrant grant = _activeNativeCapture;
            if (grant == null || grant.IsPublished)
                return Rejected("No host-native capture is awaiting admission.");
            if (!grant.Matches(command.AuthorityProof)
                || !grant.Ticket.Equals(command.CausalTicket)
                || !grant.RandomStream.Equals(command.RandomStream))
            {
                return Rejected(
                    "Host-native admission proof does not match the active capture.");
            }
            if (!string.Equals(
                    command.Correlation.Value,
                    grant.Correlation.Value,
                    StringComparison.Ordinal))
            {
                return Rejected(
                    "Host-native admission correlation does not match the active capture.");
            }
            if (!ReferenceEquals(command.Command.Payload, grant.Plan.Commit))
            {
                return Rejected(
                    "Host-native admission payload does not originate from the active capture.");
            }

            PreparedEncodedCommand encoded;
            try
            {
                encoded = ValidateNativePrepared(command.Command, grant.Plan);
            }
            catch (ArgumentException exception)
            {
                return Rejected(exception.Message);
            }
            ONIScheduledCommand scheduled = CreateNativeCommand(
                encoded, grant.Allocation, grant.Correlation);
            AuthorityFrameSubmission submission = _frames.CreateCommand(
                scheduled,
                _configuration.Codecs.Command.Encode(
                    scheduled, _configuration.Registry));
            PublishCommandPlan(
                grant.Reservations,
                new[] { submission },
                new[] { grant.Allocation },
                new[] { scheduled },
                handoffs);
            grant.MarkPublished();
            return new HostNativeObservationOutcome(
                HostNativeObservationStatus.Accepted,
                string.Empty);
        }

        private PreparedEncodedCommand ValidateNativePrepared(
            PreparedCommand prepared,
            HostNativeCapturePlan plan)
        {
            if (prepared == null)
                throw new ArgumentNullException(nameof(prepared));
            if (plan == null)
                throw new ArgumentNullException(nameof(plan));
            NativeCaptureRoute route = ResolveNativeRoute(plan);
            if (!prepared.ExecutionRegistrationId.Equals(route.Registration)
                || !prepared.Target.Equals(route.Target))
            {
                throw new ArgumentException(
                    "Host-native admission changed the planned registration or target.",
                    nameof(prepared));
            }
            if (!_configuration.Registry.TryGet(
                    prepared.ExecutionRegistrationId,
                    out ISyncRegistration registration))
            {
                throw new ArgumentException(
                    "Host-native admission selected an unknown registration.",
                    nameof(prepared));
            }
            if (prepared.Target.Scope != registration.Scope
                || registration.AuthorityPolicy != AuthorityPolicy.HostOnly)
            {
                throw new ArgumentException(
                    "Host-native command registration is not exact host-only authority.",
                    nameof(prepared));
            }
            return EncodeNativePayload(registration, prepared);
        }

        private static NativeCaptureRoute ResolveNativeRoute(
            HostNativeCapturePlan plan)
        {
            switch (plan.Commit)
            {
                case EntityLifecycleCommand lifecycle
                    when lifecycle.Operation == EntityLifecycleOperation.Create
                        && lifecycle.Identity.Descriptor.Family
                            == EntityFamily.ElementResource:
                    return new NativeCaptureRoute(
                        EntityLifecycleContractIds.Command,
                        lifecycle.Identity.ToTarget());
                case IncubationTransitionCommit incubation:
                    return new NativeCaptureRoute(
                        WorldContractIds.IncubationTransitionCommit,
                        incubation.IncubatorTarget);
                default:
                    throw new ArgumentException(
                        "Host-native plan contains an unsupported commit.",
                        nameof(plan));
            }
        }

        private static PreparedEncodedCommand EncodeNativePayload(
            ISyncRegistration registration,
            PreparedCommand prepared)
        {
            ImmutablePayload payload = registration.EncodePayload(prepared.Payload);
            if (payload.Length == 0 || payload.Length > registration.MaximumPayloadBytes)
            {
                throw new ArgumentException(
                    "Host-native command payload violates its registry bounds.",
                    nameof(prepared));
            }
            return new PreparedEncodedCommand(registration, prepared.Target, payload);
        }

        private ONIScheduledCommand CreateNativeCommand(
            PreparedEncodedCommand encoded,
            SequenceAllocation allocation,
            HostNativeLocalCorrelation correlation)
            => new ONIScheduledCommand(
                _configuration.ProtocolVersion,
                allocation.CanonicalGeneration,
                allocation.Tick,
                allocation.Sequence,
                encoded.Registration.Kind,
                encoded.Target.Scope,
                encoded.Target,
                LogicalPeerId.HostSystem,
                correlation.Value,
                encoded.Payload,
                encoded.Registration.Id);

        private static HostNativeObservationOutcome Rejected(string detail)
            => new HostNativeObservationOutcome(
                HostNativeObservationStatus.Rejected,
                detail);

        private sealed class NativeCaptureGrant
        {
            private readonly HostNativeAuthorityContext _authority;
            private readonly NativeCaptureValidation _validation;
            private readonly NativeCapturePublication _publication;

            internal HostNativeAuthorityProof Proof => _authority.AuthorityProof;
            internal HostNativeAuthorityContext Authority => _authority;
            internal HostCausalTicket Ticket => _authority.CausalTicket;
            internal RandomStreamId RandomStream => _authority.RandomStream;
            internal HostNativeCapturePlan Plan => _validation.Plan;
            internal HostNativeCaptureEvidence Evidence => _validation.Evidence;
            internal HostNativeLocalCorrelation Correlation => _validation.Evidence.Correlation;
            internal AuthorityPlanReservationTransaction Reservations
                => _publication.Reservations;
            internal ICollection<AuthorityDispatchHandoff> Handoffs
                => _publication.Handoffs;
            internal SequenceAllocation Allocation => _publication.Allocation;
            internal bool IsPublished { get; private set; }

            internal NativeCaptureGrant(
                HostNativeAuthorityContext authority,
                NativeCaptureValidation validation,
                NativeCapturePublication publication)
            {
                _authority = authority
                    ?? throw new ArgumentNullException(nameof(authority));
                _validation = validation
                    ?? throw new ArgumentNullException(nameof(validation));
                _publication = publication
                    ?? throw new ArgumentNullException(nameof(publication));
            }

            internal bool Matches(HostNativeAuthorityProof proof)
                => proof != null
                    && proof.CanonicalGeneration == Proof.CanonicalGeneration
                    && proof.Tick == Proof.Tick
                    && proof.AuthoritySequence == Proof.AuthoritySequence
                    && string.Equals(
                        proof.AuthorityBindingFingerprint,
                        Proof.AuthorityBindingFingerprint,
                        StringComparison.Ordinal);

            internal void MarkPublished()
            {
                if (IsPublished)
                {
                    throw new InvalidOperationException(
                        "Host-native capture was admitted more than once.");
                }
                IsPublished = true;
            }
        }

        private sealed class NativeCaptureValidation
        {
            internal HostNativeCaptureEvidence Evidence { get; }
            internal HostNativeCapturePlan Plan { get; }

            internal NativeCaptureValidation(
                HostNativeCaptureEvidence evidence,
                HostNativeCapturePlan plan)
            {
                Evidence = evidence ?? throw new ArgumentNullException(nameof(evidence));
                Plan = plan ?? throw new ArgumentNullException(nameof(plan));
            }
        }

        private sealed class NativeCaptureRoute
        {
            internal RegistryId Registration { get; }
            internal SyncTargetId Target { get; }

            internal NativeCaptureRoute(
                RegistryId registration,
                SyncTargetId target)
            {
                Registration = registration
                    ?? throw new ArgumentNullException(nameof(registration));
                Target = target ?? throw new ArgumentNullException(nameof(target));
            }
        }

        private sealed class NativeCapturePublication
        {
            internal SequenceAllocation Allocation { get; }
            internal AuthorityPlanReservationTransaction Reservations { get; }
            internal ICollection<AuthorityDispatchHandoff> Handoffs { get; }

            internal NativeCapturePublication(
                SequenceAllocation allocation,
                AuthorityPlanReservationTransaction reservations,
                ICollection<AuthorityDispatchHandoff> handoffs)
            {
                Allocation = allocation
                    ?? throw new ArgumentNullException(nameof(allocation));
                Reservations = reservations
                    ?? throw new ArgumentNullException(nameof(reservations));
                Handoffs = handoffs
                    ?? throw new ArgumentNullException(nameof(handoffs));
            }
        }
    }
}
