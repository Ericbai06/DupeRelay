using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionHostSessionRuntimePublicationSlot
    {
        private readonly object _gate = new object();
        private MultiplayerPersistentRoot _root;
        private CanonicalEpochGeneration? _active;

        internal void Bind(MultiplayerPersistentRoot root)
        {
            lock (_gate)
            {
                if (_root != null)
                    throw new InvalidOperationException(
                        "Host session publication root is already bound.");
                _root = root ?? throw new ArgumentNullException(nameof(root));
            }
        }

        internal void Publish(HostAuthoritySeed seed)
        {
            if (seed == null) throw new ArgumentNullException(nameof(seed));
            lock (_gate)
            {
                if (_active.HasValue)
                    throw new InvalidOperationException(
                        "A host session is already published.");
                MultiplayerPersistentRoot root = _root
                    ?? throw new InvalidOperationException(
                        "Host session publication root is not bound.");
                root.BindHostSession(seed);
                _active = seed.Position.CanonicalGeneration;
            }
        }

        internal void ClearExact(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (_active != generation)
                    throw new InvalidOperationException(
                        "Only the exact published host session may clear.");
                (_root ?? throw new InvalidOperationException(
                    "Host session publication root is not bound."))
                    .ResetSession();
                _active = null;
            }
        }
    }

    /// <summary>
    /// The joiner's mirror of <see cref="ProductionHostSessionRuntimePublicationSlot"/>.
    /// Binding the client session is what reaches ClientRuntimeFactory.Create,
    /// and through it CreateColdStart and StartNativeLoad -- i.e. it is what
    /// actually loads the transferred world. Without it a joiner completed its
    /// whole handshake, received the snapshot, assembled its generation, and
    /// then sat on the main menu forever.
    /// </summary>
    internal sealed class ProductionClientWorldBindingSlot
    {
        private readonly object _gate = new object();
        private MultiplayerPersistentRoot _root;
        private CanonicalEpochGeneration? _active;

        internal void Bind(MultiplayerPersistentRoot root)
        {
            lock (_gate)
            {
                if (_root != null)
                    throw new InvalidOperationException(
                        "Client session publication root is already bound.");
                _root = root ?? throw new ArgumentNullException(nameof(root));
            }
        }

        internal void Publish(ClientSessionStart start)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));
            lock (_gate)
            {
                if (_active.HasValue)
                    throw new InvalidOperationException(
                        "A client session is already published.");
                MultiplayerPersistentRoot root = _root
                    ?? throw new InvalidOperationException(
                        "Client session publication root is not bound.");
                root.BindClientSession(start);
                _active = start.Epoch.Snapshot.Manifest.PrefixAnchor
                    .CanonicalGeneration;
            }
        }

        internal void ClearExact(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (_active != generation)
                    throw new InvalidOperationException(
                        "Only the exact published client session may clear.");
                (_root ?? throw new InvalidOperationException(
                    "Client session publication root is not bound."))
                    .ResetSession();
                _active = null;
            }
        }
    }

    internal sealed class ProductionGenerationOwnerBundle
    {
        private readonly ProductionPreRootComposition _preRoot;

        internal MultiplayerCommandPlanes Planes { get; }
        internal BootstrapBoundaries Boundaries { get; }
        internal IAuthorityTransportPort AuthorityTransport { get; }
        internal IClientProposalTransportPort ClientProposalTransport { get; }
        internal WorldLoadDispatchGate WorldDispatch { get; }
        internal WorldLoadLifecycleStateMachine WorldLoadLifecycle { get; }
        internal HostWorldReloadFence HostReloadFence { get; }
        internal SessionRandomStateSlot Random { get; }
        internal ProductionGenerationStateSlot State { get; }
        internal IIncubationPendingLifecyclePort PendingCommands { get; }
        internal ICanonicalSnapshotCaptureSource SnapshotCapture { get; }
        internal SealedArtifactCaptureHandoff InitialCapture { get; }
        internal HostWorldActivationPortSlot WorldActivation { get; }
        internal ClientSessionPorts ClientPorts { get; }
        internal ProductionClientReconnectActivationSlot ClientReconnectActivation
            { get; }
        internal ProductionClientSessionRuntimePublicationSlot ClientPublication
            { get; }
        internal FreshHostGenesisIdentityAllocator CanonicalGenerationAllocator
            { get; }
        internal SnapshotGenerationAllocator SnapshotGenerations { get; }
        internal IClientReconnectActivationInputsFactory ClientReconnectInputsFactory
            { get; }
        internal ProductionSessionControlFactory SessionControlFactory { get; }
        internal ProductionHostSessionRuntimePublicationSlot HostPublication
            { get; }
        internal ProductionClientWorldBindingSlot ClientWorldBinding { get; }
        internal ProductionSessionLifecycleBridge SessionLifecycle { get; private set; }

        internal LifecycleRegistry Lifecycles => _preRoot.Identities.Lifecycles;
        internal HostAuthoritySessionSlot HostSession
            => _preRoot.Identities.HostSession;
        internal SessionTerminationSlot SessionTermination
            => _preRoot.Generation.Termination;
        internal LocalAuthorityIdentitySlot LocalAuthority
            => _preRoot.Generation.LocalAuthority;
        internal SealedArtifactLifecycle Artifacts
            => _preRoot.Generation.Artifacts;
        internal HostAuthorityLifecycleBindingSlot HostLifecycle
            => _preRoot.Generation.HostLifecycle;
        internal ProductionProcessTransportBindingSlot GenerationTransport
            => _preRoot.Generation.Transport;
        internal CanonicalWireIngressSlot CanonicalWireIngress
            => _preRoot.Generation.CanonicalWire;

        internal ProductionGenerationOwnerBundle(
            ProductionPreRootComposition preRoot,
            MultiplayerCommandPlanes planes,
            BootstrapBoundaries boundaries,
            BootstrapTransport transport,
            WorldLoadDispatchGate worldDispatch,
            WorldLoadLifecycleStateMachine worldLoadLifecycle,
            HostWorldReloadFence hostReloadFence,
            SessionRandomStateSlot random,
            ProductionGenerationStateSlot state,
            IIncubationPendingLifecyclePort pendingCommands,
            ICanonicalSnapshotCaptureSource snapshotCapture,
            SealedArtifactCaptureHandoff initialCapture,
            HostWorldActivationPortSlot worldActivation,
            ClientSessionPorts clientPorts,
            ProductionClientReconnectActivationSlot clientReconnectActivation,
            ProductionClientSessionRuntimePublicationSlot clientPublication,
            FreshHostGenesisIdentityAllocator canonicalGenerationAllocator,
            SnapshotGenerationAllocator snapshotGenerations,
            IClientReconnectActivationInputsFactory clientReconnectInputsFactory,
            ProductionSessionControlFactory sessionControlFactory,
            ProductionHostSessionRuntimePublicationSlot hostPublication,
            ProductionClientWorldBindingSlot clientWorldBinding)
        {
            _preRoot = preRoot ?? throw new ArgumentNullException(nameof(preRoot));
            Planes = planes ?? throw new ArgumentNullException(nameof(planes));
            Boundaries = boundaries
                ?? throw new ArgumentNullException(nameof(boundaries));
            if (transport == null) throw new ArgumentNullException(nameof(transport));
            AuthorityTransport = transport.AuthorityPort;
            ClientProposalTransport = transport.ClientProposalPort;
            WorldDispatch = worldDispatch
                ?? throw new ArgumentNullException(nameof(worldDispatch));
            WorldLoadLifecycle = worldLoadLifecycle
                ?? throw new ArgumentNullException(nameof(worldLoadLifecycle));
            HostReloadFence = hostReloadFence
                ?? throw new ArgumentNullException(nameof(hostReloadFence));
            Random = random ?? throw new ArgumentNullException(nameof(random));
            State = state ?? throw new ArgumentNullException(nameof(state));
            PendingCommands = pendingCommands
                ?? throw new ArgumentNullException(nameof(pendingCommands));
            SnapshotCapture = snapshotCapture
                ?? throw new ArgumentNullException(nameof(snapshotCapture));
            InitialCapture = initialCapture
                ?? throw new ArgumentNullException(nameof(initialCapture));
            WorldActivation = worldActivation
                ?? throw new ArgumentNullException(nameof(worldActivation));
            ClientPorts = clientPorts
                ?? throw new ArgumentNullException(nameof(clientPorts));
            ClientReconnectActivation = clientReconnectActivation
                ?? throw new ArgumentNullException(nameof(clientReconnectActivation));
            ClientPublication = clientPublication
                ?? throw new ArgumentNullException(nameof(clientPublication));
            CanonicalGenerationAllocator = canonicalGenerationAllocator
                ?? throw new ArgumentNullException(nameof(canonicalGenerationAllocator));
            SnapshotGenerations = snapshotGenerations
                ?? throw new ArgumentNullException(nameof(snapshotGenerations));
            ClientReconnectInputsFactory = clientReconnectInputsFactory
                ?? throw new ArgumentNullException(nameof(clientReconnectInputsFactory));
            SessionControlFactory = sessionControlFactory
                ?? throw new ArgumentNullException(nameof(sessionControlFactory));
            HostPublication = hostPublication
                ?? throw new ArgumentNullException(nameof(hostPublication));
            ClientWorldBinding = clientWorldBinding
                ?? throw new ArgumentNullException(nameof(clientWorldBinding));
        }

        internal void RequireOwnerOf(ProductionPreRootComposition preRoot)
        {
            if (preRoot == null) throw new ArgumentNullException(nameof(preRoot));
            if (!ReferenceEquals(_preRoot, preRoot))
            {
                throw new ArgumentException(
                    "Persistent generation owners belong to another pre-root.",
                    nameof(preRoot));
            }
        }

        internal void BindSessionLifecycle(ProductionSessionLifecycleBridge lifecycle)
        {
            if (lifecycle == null) throw new ArgumentNullException(nameof(lifecycle));
            if (SessionLifecycle != null)
                throw new InvalidOperationException(
                    "Production session lifecycle is already bound to generation owners.");
            SessionLifecycle = lifecycle;
        }
    }
}
