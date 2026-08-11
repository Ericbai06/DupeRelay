using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal static class ProductionPersistentRootComposition
    {
        internal static MultiplayerPersistentRoot Compose(
            ProductionPreRootComposition preRoot,
            ProductionGenerationOwnerBundle owners)
        {
            if (preRoot == null) throw new ArgumentNullException(nameof(preRoot));
            if (owners == null) throw new ArgumentNullException(nameof(owners));
            owners.RequireOwnerOf(preRoot);
            RequireOperationalAssembly(preRoot);
            MultiplayerPersistentRoot root = new MultiplayerPersistentRoot(
                owners.Planes,
                owners.Boundaries,
                preRoot.Protocol.Codecs,
                preRoot.Protocol.ControlExecution,
                preRoot.Generation.Control,
                preRoot.Generation.Control,
                owners.SessionLifecycle,
                owners.AuthorityTransport,
                owners.ClientProposalTransport,
                preRoot.Identities.Mutations,
                owners.WorldDispatch,
                preRoot.Identities.Roles,
                owners.Random,
                preRoot.Generation.Artifacts,
                owners.SnapshotCapture,
                owners.InitialCapture);
            preRoot.Generation.SessionSimulationLoop.Bind(
                root.GenerationSimulationLoop);
            BindRoot(preRoot, owners, root);
            root.BindSaveArtifactCatalog(
                preRoot.Protocol.NativeRuntime.SaveArtifactCatalog);
            var activation = new ProductionSessionActivationOwner(
                root,
                owners.SessionLifecycle,
                preRoot.Protocol.NativeRuntime,
                owners.WorldLoadLifecycle,
                owners.HostReloadFence,
                owners.CanonicalGenerationAllocator,
                owners.SnapshotGenerations,
                preRoot.Identities.WorldLoadCompletions,
                preRoot.Protocol.NativeRuntime.SnapshotArtifacts,
                preRoot.Protocol.NativeRuntime.WorldLoads);
            root.BindSessionActivation(activation);
            return root;
        }

        private static void RequireOperationalAssembly(
            ProductionPreRootComposition preRoot)
        {
            if (preRoot == null) throw new ArgumentNullException(nameof(preRoot));
            preRoot.Generation.RequireOperationalAssemblyBinding();
        }

        internal static ProductionGenerationOwnerBundle PrepareOwners(
            ProductionPreRootComposition preRoot,
            MultiplayerDurableStorageRoot durableStorage)
        {
            if (preRoot == null) throw new ArgumentNullException(nameof(preRoot));
            if (durableStorage == null)
                throw new ArgumentNullException(nameof(durableStorage));
            var pendingCommands = preRoot.Protocol.NativeRuntime.PendingIncubations;
            ProductionGenerationStateSlot state = CreateState(preRoot);
            MultiplayerCommandPlanes planes = CreatePersistentPlanes(preRoot);
            var boundaries = new BootstrapBoundaries(
                preRoot.Generation.Transport,
                preRoot.Generation.LocalAuthority);
            var transport = new BootstrapTransport(
                preRoot.Generation.Transport,
                preRoot.Generation.Transport,
                preRoot.Generation.Transport);
            var worldLoadLifecycle = new WorldLoadLifecycleStateMachine();
            var worldDispatch = new WorldLoadDispatchGate(
                planes,
                preRoot.Identities.Mutations,
                worldLoadLifecycle);
            var hostReloadFence = new HostWorldReloadFence(worldLoadLifecycle);
            var random = new SessionRandomStateSlot();
            var checkpointStoreOwner = new ProductionClientCheckpointStoreOwner(
                durableStorage.InstallScopedPath,
                new ClientAppliedCheckpointCodec());
            IClientAppliedCheckpointStore checkpointStore = checkpointStoreOwner.Store;
            var clientSessionPorts = new ClientSessionPorts(
                state,
                random,
                new ZeroCommandTickRandomPort(
                    random,
                    preRoot.Protocol.NativeRuntime.ActiveWorlds),
                checkpointStore,
                new ProductionClientNativeWorldRebindPort(
                    preRoot.Protocol.NativeRuntime.NativeSaveObservations,
                    preRoot.Protocol.NativeRuntime.ActiveWorlds,
                    state),
                transport.ClientReadyPort,
                preRoot.Protocol.Codecs.ReadyPreparedAck,
                new ProductionClientLocalWorldResumePort());
            var snapshotCapture = new CanonicalSnapshotCaptureSource(
                preRoot.Protocol.NativeRuntime.SnapshotArtifacts,
                state);
            SealedArtifactCaptureHandoff initialCapture = preRoot.Generation
                .Artifacts.CreateCaptureHandoff(snapshotCapture);
            var clientReconnectActivation =
                new ProductionClientReconnectActivationSlot();
            var clientPublication =
                new ProductionClientSessionRuntimePublicationSlot();
            var clientReconnectInputsFactory =
                new ProductionClientReconnectActivationInputsFactory(
                    preRoot.Generation.Artifacts,
                    preRoot.Protocol.NativeRuntime,
                    preRoot.Identities.Lifecycles,
                    state,
                    preRoot.Protocol.Catalogs.Executions,
                    preRoot.Protocol.Catalogs.Proposals,
                    (IClientNativeWorldRebindProof)clientSessionPorts.NativeWorldRebind,
                    checkpointStore,
                    worldLoadLifecycle);
            var sessionControlFactory = new ProductionSessionControlFactory(
                preRoot.Generation.Termination,
                new NativeTransportFactory(),
                clientReconnectActivation,
                clientReconnectInputsFactory,
                clientPublication);
            return new ProductionGenerationOwnerBundle(
                preRoot,
                planes,
                boundaries,
                transport,
                worldDispatch,
                worldLoadLifecycle,
                hostReloadFence,
                random,
                state,
                pendingCommands,
                snapshotCapture,
                initialCapture,
                new HostWorldActivationPortSlot(),
                clientSessionPorts,
                clientReconnectActivation,
                clientPublication,
                new FreshHostGenesisIdentityAllocator(),
                new SnapshotGenerationAllocator(),
                clientReconnectInputsFactory,
                sessionControlFactory,
                new ProductionHostSessionRuntimePublicationSlot(),
                new ProductionClientWorldBindingSlot());
        }

        private static void BindRoot(
            ProductionPreRootComposition preRoot,
            ProductionGenerationOwnerBundle owners,
            MultiplayerPersistentRoot root)
        {
            if (preRoot == null) throw new ArgumentNullException(nameof(preRoot));
            if (owners == null) throw new ArgumentNullException(nameof(owners));
            if (root == null) throw new ArgumentNullException(nameof(root));
            preRoot.Generation.CanonicalWire.BindRoot(root);
            owners.WorldActivation.Bind(root.WorldLoadDispatchGate);
            owners.HostPublication.Bind(root);
            owners.ClientWorldBinding.Bind(root);
            owners.ClientPublication.Bind(root);
            preRoot.Protocol.NativeRuntime.BindProposalIngress(
                preRoot.Protocol.Catalogs.Proposals,
                new NativeProposalIntentSink(root.IntentPort));
        }

        private static ProductionGenerationStateSlot CreateState(
            ProductionPreRootComposition preRoot)
            => new ProductionGenerationStateSlot(
                preRoot.Identities.Lifecycles,
                preRoot.Protocol.NativeRuntime.PendingIncubations);

        private static MultiplayerCommandPlanes CreatePersistentPlanes(
            ProductionPreRootComposition preRoot)
        {
            var clientSlot = new ClientSessionSlot();
            return new MultiplayerCommandPlanes(
                preRoot.Identities.HostSession,
                preRoot.Generation.SessionFactories,
                clientSlot,
                clientSlot,
                clientSlot,
                clientSlot,
                preRoot.Generation.SessionFactories,
                preRoot.Protocol.NativeRuntime.Presentation);
        }
    }

    internal sealed class ProductionGenerationAssemblyCompositionException
        : InvalidOperationException
    {
        internal const string CompositionSeam = "generation.assembly.providers";
        internal const string CompositionDetailId =
            "generation_assembly_providers_not_composed";

        internal System.Collections.Generic.IReadOnlyList<string>
            MissingProviderIds { get; }

        internal ProductionGenerationAssemblyCompositionException(
            System.Collections.Generic.IReadOnlyList<string> missingProviderIds)
            : base(CreateMessage(missingProviderIds))
        {
            MissingProviderIds = missingProviderIds
                ?? throw new ArgumentNullException(nameof(missingProviderIds));
        }

        private static string CreateMessage(
            System.Collections.Generic.IReadOnlyList<string> missingProviderIds)
        {
            if (missingProviderIds == null)
                throw new ArgumentNullException(nameof(missingProviderIds));
            return "Production generation assembly providers are not composed. "
                + "Missing provider ids: " + string.Join(", ", missingProviderIds)
                + ".";
        }
    }
}
