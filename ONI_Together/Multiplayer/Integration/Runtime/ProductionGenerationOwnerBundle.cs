using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Host;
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

    internal sealed class ProductionGenerationOwnerBundle
    {
        private readonly ProductionPreRootComposition _preRoot;

        internal MultiplayerCommandPlanes Planes { get; }
        internal BootstrapBoundaries Boundaries { get; }
        internal IAuthorityTransportPort AuthorityTransport { get; }
        internal IClientProposalTransportPort ClientProposalTransport { get; }
        internal WorldLoadDispatchGate WorldDispatch { get; }
        internal SessionRandomStateSlot Random { get; }
        internal ProductionGenerationStateSlot State { get; }
        internal IIncubationPendingLifecyclePort PendingCommands { get; }
        internal ICanonicalSnapshotCaptureSource SnapshotCapture { get; }
        internal P13SealedArtifactCaptureHandoff InitialCapture { get; }
        internal HostWorldActivationPortSlot WorldActivation { get; }
        internal ClientSessionPorts ClientPorts { get; }
        internal ProductionClientReconnectActivationSlot ClientReconnectActivation
            { get; }
        internal ProductionClientSessionRuntimePublicationSlot ClientPublication
            { get; }
        internal IClientReconnectActivationInputsFactory ClientReconnectInputsFactory
            { get; }
        internal ProductionP13SessionControlFactory SessionControlFactory { get; }
        internal ProductionHostSessionRuntimePublicationSlot HostPublication
            { get; }

        internal LifecycleRegistry Lifecycles => _preRoot.Identities.Lifecycles;
        internal HostAuthoritySessionSlot HostSession
            => _preRoot.Identities.HostSession;
        internal P13SessionTerminationSlot SessionTermination
            => _preRoot.Generation.Termination;
        internal P13LocalAuthorityIdentitySlot LocalAuthority
            => _preRoot.Generation.LocalAuthority;
        internal P13SealedArtifactLifecycle Artifacts
            => _preRoot.Generation.Artifacts;
        internal HostAuthorityLifecycleBindingSlot HostLifecycle
            => _preRoot.Generation.HostLifecycle;
        internal ProductionProcessTransportBindingSlot GenerationTransport
            => _preRoot.Generation.Transport;
        internal P13CanonicalWireIngressSlot CanonicalWireIngress
            => _preRoot.Generation.CanonicalWire;

        internal ProductionGenerationOwnerBundle(
            ProductionPreRootComposition preRoot,
            MultiplayerCommandPlanes planes,
            BootstrapBoundaries boundaries,
            BootstrapTransport transport,
            WorldLoadDispatchGate worldDispatch,
            SessionRandomStateSlot random,
            ProductionGenerationStateSlot state,
            IIncubationPendingLifecyclePort pendingCommands,
            ICanonicalSnapshotCaptureSource snapshotCapture,
            P13SealedArtifactCaptureHandoff initialCapture,
            HostWorldActivationPortSlot worldActivation,
            ClientSessionPorts clientPorts,
            ProductionClientReconnectActivationSlot clientReconnectActivation,
            ProductionClientSessionRuntimePublicationSlot clientPublication,
            IClientReconnectActivationInputsFactory clientReconnectInputsFactory,
            ProductionP13SessionControlFactory sessionControlFactory,
            ProductionHostSessionRuntimePublicationSlot hostPublication)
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
            ClientReconnectInputsFactory = clientReconnectInputsFactory
                ?? throw new ArgumentNullException(nameof(clientReconnectInputsFactory));
            SessionControlFactory = sessionControlFactory
                ?? throw new ArgumentNullException(nameof(sessionControlFactory));
            HostPublication = hostPublication
                ?? throw new ArgumentNullException(nameof(hostPublication));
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
    }
}
