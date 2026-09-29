using System.Collections.Generic;
using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Simulation;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public sealed class TypedHostSimulatorDependencies
    {
        public NativeMutationGate MutationGate { get; }
        public ISessionRandomStatePort RandomState { get; }
        public StateHashCollector StateHash { get; }
        public IZeroCommandTickRandomPort ZeroCommandTickRandom { get; }
        public LifecycleRegistry Lifecycles { get; }

        public TypedHostSimulatorDependencies(
            NativeMutationGate mutationGate,
            ISessionRandomStatePort randomState,
            ICanonicalNativeSimulationSnapshotPort nativeSimulationState,
            LifecycleRegistry lifecycles,
            IActiveSimulationWorldSource activeWorlds,
            IReadOnlyStateHashContributor pendingCommands)
        {
            MutationGate = mutationGate
                ?? throw new ArgumentNullException(nameof(mutationGate));
            RandomState = randomState
                ?? throw new ArgumentNullException(nameof(randomState));
            ZeroCommandTickRandom = new ZeroCommandTickRandomPort(
                RandomState,
                activeWorlds ?? throw new ArgumentNullException(nameof(activeWorlds)));
            Lifecycles = lifecycles
                ?? throw new ArgumentNullException(nameof(lifecycles));
            if (nativeSimulationState == null)
                throw new ArgumentNullException(nameof(nativeSimulationState));
            if (pendingCommands == null)
                throw new ArgumentNullException(nameof(pendingCommands));
            var contributors = new List<IReadOnlyStateHashContributor>
            {
                RandomState,
                nativeSimulationState,
                new LifecycleStateHashContributor(Lifecycles),
                pendingCommands
            };
            contributors.AddRange(nativeSimulationState.SplitContributors);
            StateHash = new StateHashCollector(
                contributors, nativeSimulationState.ObservationContributors);
        }
    }

    public sealed class TypedHostSimulatorPort :
        IHostTypedSimulatorPort,
        IHostStateHashPort
    {
        private readonly SyncRegistry _registry;
        private readonly TypedHostSimulatorDependencies _dependencies;

        public IZeroCommandTickRandomPort ZeroCommandTickRandom
            => _dependencies.ZeroCommandTickRandom;

        public TypedHostSimulatorPort(
            SyncRegistry registry,
            TypedHostSimulatorDependencies dependencies)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _dependencies = dependencies
                ?? throw new ArgumentNullException(nameof(dependencies));
        }

        public void ExecuteCommands(HostTickExecution execution)
        {
            if (execution == null)
                throw new ArgumentNullException(nameof(execution));
            foreach (ONIScheduledCommand command in execution.Commands)
                ExecuteCommand(command);
        }

        public ImmutableDigest ComputeStateHash(
            HostTickExecution execution,
            StateHashSealPhase phase)
        {
            if (execution == null)
                throw new ArgumentNullException(nameof(execution));
            return _dependencies.StateHash
                .Collect(
                    execution.CanonicalGeneration,
                    execution.Tick,
                    execution.LastExecutedSequence,
                    phase)
                .CombinedDigest;
        }

        private void ExecuteCommand(ONIScheduledCommand command)
        {
            if (command == null
                || !_registry.TryGet(
                    command.RegistryId, out ISyncRegistration registration)
                || registration.Kind != command.Kind
                || registration.Scope != command.Scope)
            {
                throw new InvalidOperationException(
                    "Host command does not match the frozen typed registry.");
            }
            if (!registration.DecodePayload(
                    command.Payload,
                    out ICommandPayload payload,
                    out string decodeFailure))
            {
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(decodeFailure)
                        ? "Host command payload decoding failed."
                        : decodeFailure);
            }
            if (!registration.ResolveTarget(
                    payload,
                    command.Target,
                    out IResolvedSyncTarget target,
                    out TargetResolutionFailure resolutionFailure))
            {
                throw new InvalidOperationException(
                    "Host command target resolution failed: " + resolutionFailure + ".");
            }

            RandomStreamId streamId = RandomStreamId.Command(
                command.CanonicalGeneration,
                command.Target.WorldId,
                command.Sequence);
            ICommandRandomScope random = _dependencies.RandomState.Create(streamId);
            if (random == null || !random.StreamId.Equals(streamId))
                throw new InvalidOperationException(
                    "Host command random port returned a mismatched stream.");
            var context = new CommandExecutionContext(
                command, random, CommandExecutionMode.Live);
            using IDisposable mutation =
                _dependencies.MutationGate.EnterExecution(context);
            CommandExecutionResult result = registration.Execute(
                context, payload, target);
            if (result == null || !result.Succeeded)
            {
                throw new InvalidOperationException(
                    result == null || string.IsNullOrWhiteSpace(result.FailureDetail)
                        ? "Host typed command executor rejected execution."
                        : result.FailureDetail);
            }
        }
    }
}
