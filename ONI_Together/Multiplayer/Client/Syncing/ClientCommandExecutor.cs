using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class ClientCommandExecutor
    {
        private readonly SyncRegistry _registry;
        private readonly ISessionRandomStatePort _randomState;

        public ClientCommandExecutor(
            SyncRegistry registry,
            ISessionRandomStatePort randomState)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _randomState = randomState
                ?? throw new ArgumentNullException(nameof(randomState));
            if (!_randomState.IsBound)
                throw new InvalidOperationException(
                    "Client command random state is not bound to the session.");
        }

        public ClientStepResult Execute(
            ReceivedAuthorityFrame item,
            CommandExecutionMode mode)
        {
            if (item == null || !item.IsCommand)
                throw new ArgumentException("A decoded command frame is required.", nameof(item));

            ONIScheduledCommand command = item.Command;
            ClientStepResult binding = ResolveBinding(command, out ISyncRegistration registration);
            if (binding.IsFailure)
                return binding;
            try
            {
                return ExecuteRegistered(command, registration, mode);
            }
            catch (Exception exception)
            {
                return ClientStepResult.Terminal(
                    ClientFailureCode.HandlerThrew,
                    "Registered command handler threw " + exception.GetType().FullName + ".");
            }
        }

        private ClientStepResult ExecuteRegistered(
            ONIScheduledCommand command,
            ISyncRegistration registration,
            CommandExecutionMode mode)
        {
            if (!registration.DecodePayload(command.Payload, out ICommandPayload payload, out string decodeError))
                return ClientStepResult.Terminal(
                    ClientFailureCode.PayloadDecodeFailed,
                    string.IsNullOrWhiteSpace(decodeError)
                        ? "Registered payload codec rejected the command bytes."
                        : decodeError);
            if (!registration.ResolveTarget(
                payload,
                command.Target,
                out IResolvedSyncTarget target,
                out TargetResolutionFailure resolutionFailure))
                return MapResolutionFailure(resolutionFailure);
            RandomStreamId streamId = RandomStreamId.Command(
                command.CanonicalGeneration,
                command.Target.WorldId,
                command.Sequence);
            ICommandRandomScope random;
            try
            {
                random = _randomState.Create(streamId);
            }
            catch (Exception exception)
            {
                return ClientStepResult.Terminal(
                    ClientFailureCode.InvalidStateTransition,
                    "Command random stream creation failed with "
                    + exception.GetType().FullName + ".");
            }
            if (random == null || !random.StreamId.Equals(streamId))
                return ClientStepResult.Terminal(
                    ClientFailureCode.InvalidStateTransition,
                    "Command random port returned a mismatched stream.");
            CommandExecutionResult execution = registration.Execute(
                new CommandExecutionContext(
                    command,
                    random,
                    mode),
                payload,
                target);
            if (execution == null || !execution.Succeeded)
            {
                string detail = execution == null
                    ? "Registered command handler returned no result."
                    : execution.FailureDetail;
                return ClientStepResult.Freeze(
                    ClientFailureCode.HandlerRejected,
                    string.IsNullOrWhiteSpace(detail)
                        ? "Registered command handler rejected execution."
                        : detail);
            }
            return ClientStepResult.Of(ClientStepStatus.Applied);
        }

        private ClientStepResult ResolveBinding(
            ONIScheduledCommand command,
            out ISyncRegistration registration)
        {
            if (!_registry.TryGet(command.RegistryId, out registration))
                return ClientStepResult.Terminal(
                    ClientFailureCode.RegistrationMissing,
                    "Command registry id is absent from the frozen registry.");
            if (registration.Kind != command.Kind || registration.Scope != command.Scope)
                return ClientStepResult.Terminal(
                    ClientFailureCode.RegistrationMismatch,
                    "Command kind or scope does not match its frozen registration.");
            return ClientStepResult.Of(ClientStepStatus.Ready);
        }

        private static ClientStepResult MapResolutionFailure(TargetResolutionFailure failure)
        {
            return failure switch
            {
                TargetResolutionFailure.Missing => ClientStepResult.Freeze(
                    ClientFailureCode.TargetMissing, "Registered target is missing."),
                TargetResolutionFailure.RevisionMismatch => ClientStepResult.Terminal(
                    ClientFailureCode.TargetRevisionMismatch, "Registered target revision does not match."),
                TargetResolutionFailure.Tombstoned => ClientStepResult.Terminal(
                    ClientFailureCode.TargetTombstoned, "Registered target is tombstoned."),
                TargetResolutionFailure.ScopeMismatch => ClientStepResult.Terminal(
                    ClientFailureCode.TargetScopeMismatch, "Registered target scope does not match."),
                _ => ClientStepResult.Terminal(
                    ClientFailureCode.TargetMissing, "Target resolver returned an invalid failure value.")
            };
        }

    }
}
