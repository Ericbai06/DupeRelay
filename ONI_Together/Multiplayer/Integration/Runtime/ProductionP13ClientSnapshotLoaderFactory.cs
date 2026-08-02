using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class ProductionP13ClientSnapshotLoaderInputs
    {
        public ProductionP13ClientSnapshotStatePorts State { get; }
        public ProductionP13FrozenRegistries Registries { get; }

        public ProductionP13ClientSnapshotLoaderInputs(
            ProductionP13ClientSnapshotStatePorts state,
            ProductionP13FrozenRegistries registries)
        {
            State = state ?? throw new ArgumentNullException(nameof(state));
            Registries = registries
                ?? throw new ArgumentNullException(nameof(registries));
        }
    }

    public sealed class ProductionP13ClientSnapshotStatePorts
    {
        public IProductionNativeRuntime NativeRuntime { get; }
        public ICanonicalDeterministicStatePort DeterministicState { get; }
        public LifecycleRegistry Lifecycles { get; }

        public ProductionP13ClientSnapshotStatePorts(
            IProductionNativeRuntime nativeRuntime,
            ICanonicalDeterministicStatePort deterministicState,
            LifecycleRegistry lifecycles)
        {
            NativeRuntime = nativeRuntime
                ?? throw new ArgumentNullException(nameof(nativeRuntime));
            DeterministicState = deterministicState
                ?? throw new ArgumentNullException(nameof(deterministicState));
            Lifecycles = lifecycles
                ?? throw new ArgumentNullException(nameof(lifecycles));
        }
    }

    public sealed class ProductionP13FrozenRegistries
    {
        public SyncRegistry Executions { get; }
        public ProposalRegistry Proposals { get; }

        public ProductionP13FrozenRegistries(
            SyncRegistry executions,
            ProposalRegistry proposals)
        {
            Executions = executions ?? throw new ArgumentNullException(nameof(executions));
            Proposals = proposals ?? throw new ArgumentNullException(nameof(proposals));
        }
    }

    public static class ProductionP13ClientSnapshotLoaderFactory
    {
        public static SnapshotLoadCoordinator Create(
            ProductionP13ClientSnapshotLoaderInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            var deterministic = inputs.State.DeterministicState
                as CanonicalDeterministicStatePort
                ?? throw new InvalidOperationException(
                    "P13 snapshot restore requires the canonical deterministic state port.");
            var lifecycleRestore = new ProductionLifecycleSnapshotRestorePort(
                inputs.State.Lifecycles,
                deterministic.CreatePostNativeRestorePort());
            var restore = new CanonicalSnapshotRestorePort(
                inputs.State.NativeRuntime.WorldLoads,
                lifecycleRestore);
            var states = new ProductionP13SnapshotStateProvider(
                new ProductionP13SnapshotObservationPorts(
                    inputs.State.NativeRuntime.NativeSaveObservations,
                    inputs.State.NativeRuntime.SnapshotState,
                    inputs.State.DeterministicState),
                inputs.Registries);
            return new SnapshotLoadCoordinator(
                inputs.Registries.Executions,
                inputs.Registries.Proposals,
                new SnapshotLoadPorts(
                    new ProductionP13SnapshotLoader(restore),
                    new ProductionP13SnapshotValidator(
                        new CanonicalSnapshotReadOnlyValidator()),
                    states));
        }
    }

    internal sealed class ProductionP13ClientSnapshotActivationFactory
        : IP13ClientSnapshotActivationFactory
    {
        private readonly IProductionNativeRuntime _nativeRuntime;
        private readonly LifecycleRegistry _lifecycles;
        private readonly SyncRegistry _executions;
        private readonly ProposalRegistry _proposals;
        private readonly ProductionWorldLoadCompletionRouter _worldLoads;

        public ProductionP13ClientSnapshotActivationFactory(
            IProductionNativeRuntime nativeRuntime,
            LifecycleRegistry lifecycles,
            SyncRegistry executions,
            ProposalRegistry proposals,
            ProductionWorldLoadCompletionRouter worldLoads)
        {
            _nativeRuntime = nativeRuntime
                ?? throw new ArgumentNullException(nameof(nativeRuntime));
            _lifecycles = lifecycles
                ?? throw new ArgumentNullException(nameof(lifecycles));
            _executions = executions
                ?? throw new ArgumentNullException(nameof(executions));
            _proposals = proposals
                ?? throw new ArgumentNullException(nameof(proposals));
            _worldLoads = worldLoads
                ?? throw new ArgumentNullException(nameof(worldLoads));
        }

        public P13ClientSnapshotActivation Create(
            P13ClientSnapshotAssemblyMaterial material,
            GenerationSimulationAggregate simulation)
        {
            if (material == null) throw new ArgumentNullException(nameof(material));
            if (simulation == null) throw new ArgumentNullException(nameof(simulation));
            if (material.Preload.Projection.Admission.Mode != P13AdmissionMode.Fresh)
                throw new InvalidOperationException(
                    "Reconnect admission requires a native-world rebind port.");
            if (simulation.CanonicalGeneration != material.CanonicalGeneration)
                throw new ArgumentException(
                    "Client snapshot activation targets another generation.",
                    nameof(simulation));
            SnapshotLoadCoordinator loader =
                ProductionP13ClientSnapshotLoaderFactory.Create(
                    new ProductionP13ClientSnapshotLoaderInputs(
                        new ProductionP13ClientSnapshotStatePorts(
                            _nativeRuntime,
                            simulation.DeterministicState,
                            _lifecycles),
                        new ProductionP13FrozenRegistries(
                            _executions,
                            _proposals)));
            var worldLoadFence = new ClientWorldLoadFence(
                new WorldLoadLifecycleStateMachine());
            _worldLoads.BindClient(material.CanonicalGeneration, worldLoadFence);
            try
            {
                ClientSessionStart start = material.Preload.CreateStart(
                    loader, worldLoadFence);
                return new P13ClientSnapshotActivation(
                    start,
                    new System.Action(
                        () => _worldLoads.ClearClientExact(
                            material.CanonicalGeneration)));
            }
            catch
            {
                _worldLoads.ClearClientExact(material.CanonicalGeneration);
                throw;
            }
        }
    }

    internal sealed class ProductionP13SnapshotLoader : ISnapshotLoader
    {
        private readonly CanonicalSnapshotRestorePort _restore;

        internal ProductionP13SnapshotLoader(CanonicalSnapshotRestorePort restore)
        {
            _restore = restore ?? throw new ArgumentNullException(nameof(restore));
        }

        public SnapshotLoadResult LoadNative(
            CanonicalSnapshot snapshot,
            ClientEpochBinding binding,
            SnapshotGeneration snapshotGeneration,
            WorldLoadCapability capability)
        {
            if (snapshot == null || binding == null || capability == null)
                return SnapshotLoadResult.Failure("P13 snapshot load inputs are absent.");
            NativeWorldLoadResult result = _restore.LoadNative(
                snapshot,
                snapshotGeneration,
                capability);
            return result?.Succeeded == true
                ? SnapshotLoadResult.Success
                : SnapshotLoadResult.Failure(
                    result?.FailureDetail ?? "Native P13 snapshot load returned no result.");
        }

        public SnapshotLoadResult RestoreDeterministicState(
            CanonicalSnapshot snapshot,
            ClientEpochBinding binding,
            NativeWorldLoadCompletion completion)
        {
            if (snapshot == null || binding == null || completion == null)
                return SnapshotLoadResult.Failure("P13 snapshot restore inputs are absent.");
            try
            {
                _restore.RestoreDeterministicState(snapshot, completion);
                return SnapshotLoadResult.Success;
            }
            catch (Exception exception)
            {
                return SnapshotLoadResult.Failure(
                    "P13 deterministic snapshot restore threw "
                    + exception.GetType().FullName + ".");
            }
        }
    }

    internal sealed class ProductionP13SnapshotValidator : ISnapshotValidator
    {
        private readonly CanonicalSnapshotReadOnlyValidator _validator;

        internal ProductionP13SnapshotValidator(
            CanonicalSnapshotReadOnlyValidator validator)
        {
            _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        }

        public SnapshotValidationResult Validate(
            CanonicalSnapshotManifest manifest,
            IReadOnlySnapshotState observedState)
        {
            if (manifest == null || observedState is not ProductionP13SnapshotState state)
                return SnapshotValidationResult.Invalid(
                    "P13 snapshot validation did not receive the production observation.");
            if (!state.ProposalRegistryDigest.Equals(
                    manifest.ProposalRegistryFingerprint.Digest)
                || !state.RegistryDigest.Equals(manifest.RegistryFingerprint.Digest))
            {
                return SnapshotValidationResult.Invalid(
                    "P13 frozen registry fingerprints do not match the snapshot.");
            }
            CanonicalSnapshotValidationResult result = _validator.Validate(
                manifest, state.NativeSaveDigest, state.DeterministicState);
            return result.IsValid
                ? SnapshotValidationResult.Valid
                : SnapshotValidationResult.Invalid(result.FailureDetail);
        }
    }

    internal sealed class ProductionP13SnapshotStateProvider
        : IReadOnlySnapshotStateProvider
    {
        private readonly ICanonicalNativeSaveObservationSource _nativeSaves;
        private readonly IReadOnlyWorldSnapshotStatePort _world;
        private readonly ICanonicalDeterministicStatePort _deterministicState;
        private readonly SyncRegistry _executions;
        private readonly ProposalRegistry _proposals;

        internal ProductionP13SnapshotStateProvider(
            ProductionP13SnapshotObservationPorts observations,
            ProductionP13FrozenRegistries registries)
        {
            if (observations == null)
                throw new ArgumentNullException(nameof(observations));
            if (registries == null)
                throw new ArgumentNullException(nameof(registries));
            _nativeSaves = observations.NativeSaves;
            _world = observations.World;
            _deterministicState = observations.DeterministicState;
            _executions = registries.Executions;
            _proposals = registries.Proposals;
        }

        public IReadOnlySnapshotState Observe()
            => new ProductionP13SnapshotState(
                new ProductionP13SnapshotStateDigests(
                    _nativeSaves.ObserveNativeSaveDigest(),
                    _world.GridDigest),
                _deterministicState.Observe(),
                new ProductionP13RegistryDigests(
                    _executions.Fingerprint.Digest,
                    _proposals.Fingerprint.Digest));
    }

    internal sealed class ProductionP13SnapshotObservationPorts
    {
        internal ICanonicalNativeSaveObservationSource NativeSaves { get; }
        internal IReadOnlyWorldSnapshotStatePort World { get; }
        internal ICanonicalDeterministicStatePort DeterministicState { get; }

        internal ProductionP13SnapshotObservationPorts(
            ICanonicalNativeSaveObservationSource nativeSaves,
            IReadOnlyWorldSnapshotStatePort world,
            ICanonicalDeterministicStatePort deterministicState)
        {
            NativeSaves = nativeSaves
                ?? throw new ArgumentNullException(nameof(nativeSaves));
            World = world ?? throw new ArgumentNullException(nameof(world));
            DeterministicState = deterministicState
                ?? throw new ArgumentNullException(nameof(deterministicState));
        }
    }

    internal sealed class ProductionP13SnapshotState : IReadOnlySnapshotState
    {
        internal CanonicalSnapshotStateObservation DeterministicState { get; }
        public ImmutableDigest NativeSaveDigest { get; }
        public ImmutableDigest GridDigest { get; }
        public ImmutableDigest LifecycleDigest
            => DeterministicState.LifecycleStateDigest;
        public ImmutableDigest ProposalRegistryDigest { get; }
        public ImmutableDigest RegistryDigest { get; }
        public ImmutableDigest SchedulerDigest
            => DeterministicState.SchedulerStateDigest;
        public ImmutableDigest RandomStateDigest
            => DeterministicState.RandomStateDigest;
        public ImmutableDigest EntityAllocatorDigest
            => DeterministicState.EntityAllocatorStateDigest;
        public ImmutableDigest PendingCommandsDigest
            => DeterministicState.PendingCommandsDigest;
        public ImmutableDigest SemanticSealsDigest
            => DeterministicState.SemanticSealsDigest;

        internal ProductionP13SnapshotState(
            ProductionP13SnapshotStateDigests state,
            CanonicalSnapshotStateObservation deterministicState,
            ProductionP13RegistryDigests registries)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (registries == null)
                throw new ArgumentNullException(nameof(registries));
            NativeSaveDigest = state.NativeSave;
            GridDigest = state.Grid;
            DeterministicState = deterministicState
                ?? throw new ArgumentNullException(nameof(deterministicState));
            RegistryDigest = registries.Execution;
            ProposalRegistryDigest = registries.Proposal;
        }
    }

    internal sealed class ProductionP13SnapshotStateDigests
    {
        internal ImmutableDigest NativeSave { get; }
        internal ImmutableDigest Grid { get; }

        internal ProductionP13SnapshotStateDigests(
            ImmutableDigest nativeSave,
            ImmutableDigest grid)
        {
            NativeSave = nativeSave
                ?? throw new ArgumentNullException(nameof(nativeSave));
            Grid = grid ?? throw new ArgumentNullException(nameof(grid));
        }
    }

    internal sealed class ProductionP13RegistryDigests
    {
        internal ImmutableDigest Execution { get; }
        internal ImmutableDigest Proposal { get; }

        internal ProductionP13RegistryDigests(
            ImmutableDigest execution,
            ImmutableDigest proposal)
        {
            Execution = execution
                ?? throw new ArgumentNullException(nameof(execution));
            Proposal = proposal ?? throw new ArgumentNullException(nameof(proposal));
        }
    }
}
