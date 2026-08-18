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
using ONI_Together.Multiplayer.GameBridge.Native;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class ProductionClientSnapshotLoaderInputs
    {
        public ProductionClientSnapshotStatePorts State { get; }
        public ProductionFrozenRegistries Registries { get; }

        public ProductionClientSnapshotLoaderInputs(
            ProductionClientSnapshotStatePorts state,
            ProductionFrozenRegistries registries)
        {
            State = state ?? throw new ArgumentNullException(nameof(state));
            Registries = registries
                ?? throw new ArgumentNullException(nameof(registries));
        }
    }

    public sealed class ProductionClientSnapshotStatePorts
    {
        public IProductionNativeRuntime NativeRuntime { get; }
        public ICanonicalDeterministicStatePort DeterministicState { get; }
        public LifecycleRegistry Lifecycles { get; }

        public ProductionClientSnapshotStatePorts(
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

    public sealed class ProductionFrozenRegistries
    {
        public SyncRegistry Executions { get; }
        public ProposalRegistry Proposals { get; }

        public ProductionFrozenRegistries(
            SyncRegistry executions,
            ProposalRegistry proposals)
        {
            Executions = executions ?? throw new ArgumentNullException(nameof(executions));
            Proposals = proposals ?? throw new ArgumentNullException(nameof(proposals));
        }
    }

    public static class ProductionClientSnapshotLoaderFactory
    {
        public static SnapshotLoadCoordinator Create(
            ProductionClientSnapshotLoaderInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            var deterministic = inputs.State.DeterministicState
                as CanonicalDeterministicStatePort
                ?? throw new InvalidOperationException(
                    "snapshot restore requires the canonical deterministic state port.");
            var lifecycleRestore = new ProductionLifecycleSnapshotRestorePort(
                inputs.State.Lifecycles,
                deterministic.CreatePostNativeRestorePort(),
                new NativeRestoreIdentityPrefabPort());
            var restore = new CanonicalSnapshotRestorePort(
                inputs.State.NativeRuntime.WorldLoads,
                lifecycleRestore);
            var states = new ProductionSnapshotStateProvider(
                new ProductionSnapshotObservationPorts(
                    inputs.State.NativeRuntime.NativeSaveObservations,
                    inputs.State.NativeRuntime.SnapshotState,
                    inputs.State.DeterministicState),
                inputs.Registries);
            return new SnapshotLoadCoordinator(
                inputs.Registries.Executions,
                inputs.Registries.Proposals,
                new SnapshotLoadPorts(
                    new ProductionSnapshotLoader(restore),
                    new ProductionSnapshotValidator(
                        new CanonicalSnapshotReadOnlyValidator()),
                    states));
        }
    }

    internal sealed class ProductionClientSnapshotActivationFactory
        : IClientSnapshotActivationFactory
    {
        private readonly IProductionNativeRuntime _nativeRuntime;
        private readonly LifecycleRegistry _lifecycles;
        private readonly SyncRegistry _executions;
        private readonly ProposalRegistry _proposals;
        private readonly ProductionWorldLoadCompletionRouter _worldLoads;
        private readonly WorldLoadLifecycleStateMachine _worldLoadLifecycle;

        public ProductionClientSnapshotActivationFactory(
            IProductionNativeRuntime nativeRuntime,
            LifecycleRegistry lifecycles,
            SyncRegistry executions,
            ProposalRegistry proposals,
            ProductionWorldLoadCompletionRouter worldLoads,
            WorldLoadLifecycleStateMachine worldLoadLifecycle)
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
            _worldLoadLifecycle = worldLoadLifecycle
                ?? throw new ArgumentNullException(nameof(worldLoadLifecycle));
        }

        public ClientSnapshotActivation Create(
            ClientSnapshotAssemblyMaterial material,
            GenerationSimulationAggregate simulation)
        {
            if (material == null) throw new ArgumentNullException(nameof(material));
            if (simulation == null) throw new ArgumentNullException(nameof(simulation));
            if (material.Preload.Projection.Admission.Mode != AdmissionMode.Fresh)
                throw new InvalidOperationException(
                    "Only a fresh admission can load a client snapshot.");
            if (simulation.CanonicalGeneration != material.CanonicalGeneration)
                throw new ArgumentException(
                    "Client snapshot activation targets another generation.",
                    nameof(simulation));
            SnapshotLoadCoordinator loader =
                ProductionClientSnapshotLoaderFactory.Create(
                    new ProductionClientSnapshotLoaderInputs(
                        new ProductionClientSnapshotStatePorts(
                            _nativeRuntime,
                            simulation.DeterministicState,
                            _lifecycles),
                        new ProductionFrozenRegistries(
                            _executions,
                            _proposals)));
            var worldLoadFence = new ClientWorldLoadFence(
                _worldLoadLifecycle);
            _worldLoads.BindClient(material.CanonicalGeneration, worldLoadFence);
            try
            {
                ClientSessionStart start = material.Preload.CreateStart(
                    loader, worldLoadFence);
                return new ClientSnapshotActivation(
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

    internal sealed class ProductionSnapshotLoader : ISnapshotLoader
    {
        private readonly CanonicalSnapshotRestorePort _restore;

        internal ProductionSnapshotLoader(CanonicalSnapshotRestorePort restore)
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
                return SnapshotLoadResult.Failure("snapshot load inputs are absent.");
            NativeWorldLoadResult result = _restore.LoadNative(
                snapshot,
                snapshotGeneration,
                capability);
            return result?.Succeeded == true
                ? SnapshotLoadResult.Success
                : SnapshotLoadResult.Failure(
                    result?.FailureDetail ?? "Native  snapshot load returned no result.");
        }

        public SnapshotLoadResult RestoreDeterministicState(
            CanonicalSnapshot snapshot,
            ClientEpochBinding binding,
            NativeWorldLoadCompletion completion)
        {
            if (snapshot == null || binding == null || completion == null)
                return SnapshotLoadResult.Failure("snapshot restore inputs are absent.");
            try
            {
                _restore.RestoreDeterministicState(snapshot, completion);
                return SnapshotLoadResult.Success;
            }
            catch (Exception exception)
            {
                // The type name alone says nothing -- every failure inside the
                // restore is an InvalidOperationException. The message and the
                // frame that threw it are the diagnosis.
                Diagnostics.ProductionLog.LogWarning(
                    "[client-snapshot-restore] deterministic restore threw: "
                    + exception);
                return SnapshotLoadResult.Failure(
                    "deterministic snapshot restore threw "
                    + exception.GetType().FullName + ": " + exception.Message);
            }
        }
    }

    internal sealed class ProductionSnapshotValidator : ISnapshotValidator
    {
        private readonly CanonicalSnapshotReadOnlyValidator _validator;

        internal ProductionSnapshotValidator(
            CanonicalSnapshotReadOnlyValidator validator)
        {
            _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        }

        public SnapshotValidationResult Validate(
            CanonicalSnapshotManifest manifest,
            IReadOnlySnapshotState observedState)
        {
            if (manifest == null || observedState is not ProductionSnapshotState state)
                return SnapshotValidationResult.Invalid(
                    "snapshot validation did not receive the production observation.");
            if (!state.ProposalRegistryDigest.Equals(
                    manifest.ProposalRegistryFingerprint.Digest)
                || !state.RegistryDigest.Equals(manifest.RegistryFingerprint.Digest))
            {
                return SnapshotValidationResult.Invalid(
                    "frozen registry fingerprints do not match the snapshot.");
            }
            CanonicalSnapshotValidationResult result = _validator.Validate(
                manifest, state.NativeSaveDigest, state.DeterministicState);
            return result.IsValid
                ? SnapshotValidationResult.Valid
                : SnapshotValidationResult.Invalid(result.FailureDetail);
        }
    }

    internal sealed class ProductionSnapshotStateProvider
        : IReadOnlySnapshotStateProvider
    {
        private readonly ICanonicalNativeSaveObservationSource _nativeSaves;
        private readonly IReadOnlyWorldSnapshotStatePort _world;
        private readonly ICanonicalDeterministicStatePort _deterministicState;
        private readonly SyncRegistry _executions;
        private readonly ProposalRegistry _proposals;

        internal ProductionSnapshotStateProvider(
            ProductionSnapshotObservationPorts observations,
            ProductionFrozenRegistries registries)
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
            => new ProductionSnapshotState(
                new ProductionSnapshotStateDigests(
                    _nativeSaves.ObserveNativeSaveDigest(),
                    _world.GridDigest),
                _deterministicState.Observe(),
                new ProductionRegistryDigests(
                    _executions.Fingerprint.Digest,
                    _proposals.Fingerprint.Digest));
    }

    internal sealed class ProductionSnapshotObservationPorts
    {
        internal ICanonicalNativeSaveObservationSource NativeSaves { get; }
        internal IReadOnlyWorldSnapshotStatePort World { get; }
        internal ICanonicalDeterministicStatePort DeterministicState { get; }

        internal ProductionSnapshotObservationPorts(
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

    internal sealed class ProductionSnapshotState : IReadOnlySnapshotState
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

        internal ProductionSnapshotState(
            ProductionSnapshotStateDigests state,
            CanonicalSnapshotStateObservation deterministicState,
            ProductionRegistryDigests registries)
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

    internal sealed class ProductionSnapshotStateDigests
    {
        internal ImmutableDigest NativeSave { get; }
        internal ImmutableDigest Grid { get; }

        internal ProductionSnapshotStateDigests(
            ImmutableDigest nativeSave,
            ImmutableDigest grid)
        {
            NativeSave = nativeSave
                ?? throw new ArgumentNullException(nameof(nativeSave));
            Grid = grid ?? throw new ArgumentNullException(nameof(grid));
        }
    }

    internal sealed class ProductionRegistryDigests
    {
        internal ImmutableDigest Execution { get; }
        internal ImmutableDigest Proposal { get; }

        internal ProductionRegistryDigests(
            ImmutableDigest execution,
            ImmutableDigest proposal)
        {
            Execution = execution
                ?? throw new ArgumentNullException(nameof(execution));
            Proposal = proposal ?? throw new ArgumentNullException(nameof(proposal));
        }
    }
}
