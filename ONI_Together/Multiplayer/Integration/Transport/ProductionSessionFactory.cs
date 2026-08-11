using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class HostGenerationPorts
    {
        public IAuthorityAdmissionMaterialIssuer Issuer { get; }
        public ISnapshotTransferVerifier SnapshotTransfers { get; }

        public HostGenerationPorts(
            IAuthorityAdmissionMaterialIssuer issuer,
            ISnapshotTransferVerifier snapshotTransfers)
        {
            Issuer = issuer ?? throw new ArgumentNullException(nameof(issuer));
            SnapshotTransfers = snapshotTransfers
                ?? throw new ArgumentNullException(nameof(snapshotTransfers));
            if (!ReferenceEquals(Issuer, SnapshotTransfers))
                throw new ArgumentException(
                    "generation admission issuer and transfer source must be one instance.",
                    nameof(snapshotTransfers));
        }
    }

    public sealed class HostGenerationInputs
    {
        public FrozenManifest FrozenManifest { get; }
        public SessionCapacities SessionCapacities { get; }
        public HostGenerationPorts Ports { get; }

        public HostGenerationInputs(
            FrozenManifest frozenManifest,
            SessionCapacities sessionCapacities,
            HostGenerationPorts ports)
        {
            FrozenManifest = frozenManifest
                ?? throw new ArgumentNullException(nameof(frozenManifest));
            SessionCapacities = sessionCapacities
                ?? throw new ArgumentNullException(nameof(sessionCapacities));
            Ports = ports ?? throw new ArgumentNullException(nameof(ports));
        }
    }

    public sealed class ClientGenerationInputs
    {
        public ClientSessionCatalogs Catalogs { get; }
        public ClientSessionPorts Ports { get; }
        public ClientSessionCapacities Capacities { get; }

        public ClientGenerationInputs(
            ClientSessionCatalogs catalogs,
            ClientSessionPorts ports,
            ClientSessionCapacities capacities)
        {
            Catalogs = catalogs ?? throw new ArgumentNullException(nameof(catalogs));
            Ports = ports ?? throw new ArgumentNullException(nameof(ports));
            Capacities = capacities ?? throw new ArgumentNullException(nameof(capacities));
        }
    }

    public sealed class GenerationBoundaryInputs
    {
        public ICanonicalWireIngress WireIngress { get; }
        public ISessionDispatchTerminationPort DispatchTermination { get; }

        public GenerationBoundaryInputs(
            ICanonicalWireIngress wireIngress,
            ISessionDispatchTerminationPort dispatchTermination)
        {
            WireIngress = wireIngress ?? throw new ArgumentNullException(nameof(wireIngress));
            DispatchTermination = dispatchTermination
                ?? throw new ArgumentNullException(nameof(dispatchTermination));
        }
    }

    public sealed class GenerationDependencies
    {
        public HostGenerationInputs Host { get; }
        public ClientGenerationInputs Client { get; }
        public GenerationBoundaryInputs Boundary { get; }

        public GenerationDependencies(
            HostGenerationInputs host,
            ClientGenerationInputs client,
            GenerationBoundaryInputs boundary)
        {
            Host = host ?? throw new ArgumentNullException(nameof(host));
            Client = client ?? throw new ArgumentNullException(nameof(client));
            Boundary = boundary ?? throw new ArgumentNullException(nameof(boundary));
        }
    }

    public sealed class CanonicalGenerationInputs
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public FrozenManifest FrozenManifest { get; }
        public SessionCapacities SessionCapacities { get; }
        public IAuthorityAdmissionMaterialIssuer HostIssuer { get; }
        public ISnapshotTransferVerifier SnapshotTransfers { get; }
        public ClientSessionCatalogs ClientCatalogs { get; }
        public ClientSessionPorts ClientPorts { get; }
        public ClientSessionCapacities ClientCapacities { get; }
        public ICanonicalWireIngress WireIngress { get; }
        public ISessionDispatchTerminationPort DispatchTermination { get; }

        public CanonicalGenerationInputs(
            CanonicalEpochGeneration canonicalGeneration,
            GenerationDependencies dependencies)
        {
            if (dependencies == null)
                throw new ArgumentNullException(nameof(dependencies));
            CanonicalGeneration = canonicalGeneration.Value > 0
                ? canonicalGeneration
                : throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            FrozenManifest = dependencies.Host.FrozenManifest;
            SessionCapacities = dependencies.Host.SessionCapacities;
            HostIssuer = dependencies.Host.Ports.Issuer;
            SnapshotTransfers = dependencies.Host.Ports.SnapshotTransfers;
            ClientCatalogs = dependencies.Client.Catalogs;
            ClientPorts = dependencies.Client.Ports;
            ClientCapacities = dependencies.Client.Capacities;
            WireIngress = dependencies.Boundary.WireIngress;
            DispatchTermination = dependencies.Boundary.DispatchTermination;
        }
    }

    public sealed class HostSessionAdmissionSlot
        : IHostSessionAdmissionPort, IHostJournalBacklogSource
    {
        private readonly object _gate = new object();
        private CanonicalEpochGeneration? _generation;
        private ISessionAdmissionPort _admissions;
        private HostAuthorityCoordinator _coordinator;
        private IHostCanonicalSnapshotRefreshSource _captures;
        private IHostGenerationAdmissionFactsSource _facts;
        private ISnapshotTransferIdentitySource _transfers;

        internal void PrepareGeneration(CanonicalEpochGeneration generation)
        {
            if (generation.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(generation));
            lock (_gate)
            {
                if (_generation.HasValue || _admissions != null)
                    throw new InvalidOperationException(
                        "The  host admission generation is already prepared.");
                _generation = generation;
            }
        }

        public void Bind(ISessionAdmissionPort admissions)
        {
            if (admissions == null) throw new ArgumentNullException(nameof(admissions));
            lock (_gate)
            {
                if (!_generation.HasValue || _admissions != null)
                    throw new InvalidOperationException(
                        "The  host admission port is not prepared or is already bound.");
                _admissions = admissions;
            }
        }

        public void BindJournalBacklog(HostAuthorityCoordinator coordinator)
        {
            if (coordinator == null)
                throw new ArgumentNullException(nameof(coordinator));
            lock (_gate)
            {
                if (!_generation.HasValue || _coordinator != null)
                    throw new InvalidOperationException(
                        "The  host journal backlog source is not prepared or is"
                        + " already bound.");
                _coordinator = coordinator;
            }
        }

        public bool TryReadBacklogAfterAnchor(
            CommandPrefixAnchor anchor,
            out IReadOnlyList<ImmutablePayload> frames)
        {
            frames = null;
            if (anchor == null) return false;
            HostAuthorityCoordinator coordinator;
            lock (_gate) coordinator = _coordinator;
            if (coordinator == null) return false;
            try
            {
                frames = coordinator.ReadJournalBacklogAfterAnchor(anchor);
                return frames != null;
            }
            // A backlog the host cannot produce refuses one joiner. It must not
            // escape into the inbound pump as an opaque transport fault.
            // HostAuthorityTerminalException derives from this, so one clause
            // covers both the "not retained" refusal and a terminal authority.
            catch (InvalidOperationException)
            {
                frames = null;
                return false;
            }
        }

        /// <summary>
        /// Opens the Ready handoff for a peer the host has just admitted.
        /// </summary>
        /// <remarks>
        /// The host can build the joiner's proof itself: the admission already
        /// fixes its Ready binding, its snapshot, and the receipt the loaded
        /// world will sit on. Preparing here means the ReadyPrepared message --
        /// which carries the commit token the client must echo -- is on its way
        /// while the joiner is still loading, and the client answers as soon as
        /// its tail is covered.
        /// </remarks>
        public bool TryPrepareReady(ClientAdmission admission)
        {
            HostAuthorityCoordinator coordinator = ReadCoordinator();
            if (admission == null || coordinator == null) return false;
            try
            {
                var proof = new ReadyHandoffProof(
                    admission.Peer,
                    admission.ReadyBinding,
                    admission.SnapshotTransfer.Manifest.SnapshotId,
                    admission.InitialReceipt,
                    admission.InitialReceipt.RequiredJournalCommitment);
                coordinator.PrepareReady(
                    new ReadyPreparationRequest(
                        proof,
                        new ReadyHandoffRevision(admission.LeaseRevision.Value)));
                return true;
            }
            // Named, not swallowed: the refusal reason is the only thing that
            // distinguishes a proof the host rejected from a peer it never had.
            catch (InvalidOperationException error)
            {
                ONI_Together.Diagnostics.ProductionLog.LogWarning(
                    "[ready] the host refused to prepare the handoff: "
                    + error.Message);
                return false;
            }
            catch (ArgumentException error)
            {
                ONI_Together.Diagnostics.ProductionLog.LogWarning(
                    "[ready] the Ready proof could not be built: "
                    + error.Message);
                return false;
            }
        }

        public void BindSnapshotSources(
            IHostGenerationAdmissionFactsSource facts,
            ISnapshotTransferIdentitySource transfers)
        {
            lock (_gate)
            {
                _facts = facts ?? throw new ArgumentNullException(nameof(facts));
                _transfers = transfers
                    ?? throw new ArgumentNullException(nameof(transfers));
            }
        }

        public void BindSnapshotCaptures(
            IHostCanonicalSnapshotRefreshSource captures)
        {
            lock (_gate)
                _captures = captures
                    ?? throw new ArgumentNullException(nameof(captures));
        }

        /// <summary>
        /// Re-cuts the served snapshot onto the moment the host is in now.
        /// </summary>
        /// <remarks>
        /// The joiner is admitted onto the host's applied receipt and Ready
        /// compares the two field by field, so a snapshot from genesis can only
        /// serve a host that has not ticked since. Everything downstream is
        /// re-pointed together -- the artifact, its transfer identity, the
        /// admission facts and the published cut -- because a joiner that got
        /// any two of them from different cuts would fail verification instead
        /// of loading.
        /// </remarks>
        public bool TryRefreshSnapshotForAdmission()
        {
            HostAuthorityCoordinator coordinator;
            IHostCanonicalSnapshotRefreshSource captures;
            IHostGenerationAdmissionFactsSource facts;
            ISnapshotTransferIdentitySource transfers;
            lock (_gate)
            {
                coordinator = _coordinator;
                captures = _captures;
                facts = _facts;
                transfers = _transfers;
            }
            if (coordinator == null || captures == null
                || facts == null || transfers == null)
                return false;
            try
            {
                HostSnapshotRefreshPoint point =
                    coordinator.ReadSnapshotRefreshPoint();
                if (point == null) return true;
                CanonicalEpochGeneration generation =
                    point.PrefixAnchor.CanonicalGeneration;
                if (!facts.TryRead(generation, out HostGenerationAdmissionFacts current)
                    || current?.PublishedArtifact == null)
                    return false;
                CanonicalSnapshotManifest served =
                    current.PublishedArtifact.Snapshot.Manifest;
                var request = new CanonicalSnapshotCaptureRequest(
                    served.SnapshotId + "#" + point.PrefixAnchor.MarkerOrdinal,
                    served.GameBuildId,
                    point.PrefixAnchor,
                    served.ProposalRegistryFingerprint,
                    served.RegistryFingerprint);
                if (!captures.TryCaptureAndPublishRefreshed(
                        request, out SealedCanonicalArtifact artifact)
                    || artifact == null)
                    return false;
                SnapshotTransferIdentity transfer =
                    transfers.CreateExactTransfer(artifact);
                facts.RebindRefreshedSnapshot(
                    generation, point.StateHash, transfer, artifact);
                coordinator.PublishRefreshedSnapshot(artifact.Snapshot);
                ONI_Together.Diagnostics.ProductionLog.Log(
                    "[snapshot-refresh] re-cut the served world at tick "
                    + point.PrefixAnchor.CutTick + " frame "
                    + point.PrefixAnchor.MarkerOrdinal + ".");
                return true;
            }
            catch (InvalidOperationException error)
            {
                ONI_Together.Diagnostics.ProductionLog.LogWarning(
                    "[snapshot-refresh] the served world could not be re-cut: "
                    + error.Message);
                return false;
            }
            catch (ArgumentException error)
            {
                ONI_Together.Diagnostics.ProductionLog.LogWarning(
                    "[snapshot-refresh] the re-cut was refused: " + error.Message);
                return false;
            }
        }

        private HostAuthorityCoordinator ReadCoordinator()
        {
            lock (_gate) return _coordinator;
        }

        internal void ReleaseGeneration(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (!_generation.HasValue || _generation.Value != generation)
                    throw new InvalidOperationException(
                        "Only the exact  host admission generation may release.");
                _admissions = null;
                _coordinator = null;
                _generation = null;
            }
        }

        public HostAdmissionResult AdmitHello(
            ClientHello hello,
            TrustedTransportBinding source)
            => Admit(source, admission => admission.Admit(hello, source.Source));

        public HostAdmissionResult AdmitReconnect(
            ClientReconnect reconnect,
            TrustedTransportBinding source)
            => Admit(source, admission => admission.Reconnect(reconnect, source.Source));

        private HostAdmissionResult Admit(
            TrustedTransportBinding source,
            Func<ISessionAdmissionPort, ClientAdmission> invoke)
        {
            if (source == null || invoke == null)
                return HostAdmissionResult.Rejected("admission source is absent.");
            try
            {
                ISessionAdmissionPort admissions;
                CanonicalEpochGeneration? generation;
                lock (_gate)
                {
                    admissions = _admissions;
                    generation = _generation;
                }
                if (admissions == null || !generation.HasValue)
                    return HostAdmissionResult.Terminal(
                        "host admission is not bound to authority.");
                if (source.Source.SessionEpoch != generation.Value.Value)
                    return HostAdmissionResult.Terminal(
                        "host admission source targets another generation.");
                ClientAdmission result = invoke(admissions);
                return result != null && result.LeaseBinding.Equals(
                    source.LeaseBinding)
                    ? HostAdmissionResult.Accepted(result)
                    : HostAdmissionResult.Terminal(
                        "host admission returned mismatched lease material.");
            }
            catch (HostAuthorityTerminalException exception)
            {
                return HostAdmissionResult.Terminal(exception.Message);
            }
            catch (InvalidOperationException exception)
            {
                return HostAdmissionResult.Rejected(exception.Message);
            }
        }
    }

    public sealed class AuthenticatedClientSessionProjectionMaterializer
        : IAuthenticatedClientSessionProjectionMaterializer
    {
        private readonly ClientSessionCapacities _capacities;

        public AuthenticatedClientSessionProjectionMaterializer(
            ClientSessionCapacities capacities)
        {
            _capacities = capacities ?? throw new ArgumentNullException(nameof(capacities));
        }

        public bool TryMaterialize(
            ClientAdmission admission,
            TrustedTransportBinding trustedHost,
            out AuthenticatedClientSessionProjection projection)
        {
            projection = null;
            if (admission == null || trustedHost == null
                || !trustedHost.Source.SenderIsHost
                || !admission.LeaseBinding.Equals(
                    trustedHost.LeaseBinding))
            {
                return false;
            }
            if (admission.RestoreDescriptor == null
                || admission.RestoreDescriptor.Mode != admission.Mode)
            {
                return false;
            }
            try
            {
                var transport = new ClientTransportLease(
                    trustedHost.Connection,
                    admission.LeaseBinding,
                    admission.LeaseRevision,
                    admission.ReadyBinding.BarrierOwnerId,
                    admission.ReadyBinding.TailOwnerId,
                    admission.WorldFenceId);
                var lease = new ClientEpochLease(
                    new ClientLeaseIdentity(admission.ReadyBinding.CapabilityId),
                    transport,
                    new ClientRegistryLease(
                        admission.SnapshotTransfer.Manifest.ProposalRegistryFingerprint,
                        admission.SnapshotTransfer.Manifest.ExecutionRegistryFingerprint));
                if (admission.Mode == AdmissionMode.Reconnect
                    && admission.RestoreDescriptor.SourceKind
                        == ClientRestoreSourceKind.AppliedCheckpointStore
                    && admission.RestoreDescriptor.ExecutionKind
                        == ClientRestoreExecutionKind.LiveNativeRebind)
                {
                    projection = new AuthenticatedClientSessionProjection(
                        admission,
                        lease,
                        _capacities,
                        admission.ReadyToken);
                    return true;
                }
                ClientAppliedCheckpoint initialCheckpoint = CreateInitialCheckpoint(
                    admission);
                if (!initialCheckpoint.Identity.ExactlyEquals(
                        admission.RestoreDescriptor.ExpectedCheckpointIdentity))
                    return false;
                projection = new AuthenticatedClientSessionProjection(
                    admission,
                    lease,
                    initialCheckpoint,
                    admission.TailReplayTarget,
                    _capacities,
                    admission.ReadyToken);
                return true;
            }
            catch (ArgumentException)
            {
                projection = null;
                return false;
            }
        }

        private static ClientAppliedCheckpoint CreateInitialCheckpoint(
            ClientAdmission admission)
        {
            SnapshotManifestIdentity manifest = admission.SnapshotTransfer.Manifest;
            var identity = new ClientAppliedCheckpointIdentity(
                admission.InitialReceipt.Peer,
                manifest.CanonicalGeneration,
                manifest.SnapshotId,
                manifest.ProposalRegistryFingerprint,
                manifest.ExecutionRegistryFingerprint,
                admission.InitialPrefix);
            var emptyTail = new ClientPendingJournalTail(
                admission.InitialPrefix,
                admission.InitialPrefix,
                Array.Empty<ImmutablePayload>());
            return new ClientAppliedCheckpoint(
                identity,
                admission.InitialReceipt,
                admission.InitialPrefix,
                emptyTail,
                0);
        }
    }

    public sealed class ProductionSessionControlFactory
    {
        private readonly SessionTerminationSlot _termination;
        private readonly INativeTransportFactory _nativeTransports;
        private readonly ProductionClientReconnectActivationSlot _reconnectActivation;
        private readonly IClientReconnectActivationInputsFactory _reconnectInputs;
        private readonly IClientSessionRuntimePublication _publication;

        public ProductionSessionControlFactory(
            SessionTerminationSlot termination,
            INativeTransportFactory nativeTransports,
            ProductionClientReconnectActivationSlot reconnectActivation,
            IClientReconnectActivationInputsFactory reconnectInputs,
            IClientSessionRuntimePublication publication)
        {
            _termination = termination
                ?? throw new ArgumentNullException(nameof(termination));
            _nativeTransports = nativeTransports
                ?? throw new ArgumentNullException(nameof(nativeTransports));
            _reconnectActivation = reconnectActivation
                ?? throw new ArgumentNullException(nameof(reconnectActivation));
            _reconnectInputs = reconnectInputs
                ?? throw new ArgumentNullException(nameof(reconnectInputs));
            _publication = publication
                ?? throw new ArgumentNullException(nameof(publication));
        }

        internal IClientReconnectActivation ReconnectActivation
            => _reconnectActivation;

        public AuthenticatedControlBootstrap PrepareBootstrap(
            AuthenticatedControlBootstrapInputs inputs)
            => new AuthenticatedControlBootstrap(
                inputs ?? throw new ArgumentNullException(nameof(inputs)),
                _nativeTransports);

        internal void PrepareGeneration(
            CanonicalGenerationInputs inputs,
            IGenerationNativeStepPlanPort nativeStepPlans,
            AuthenticatedControlBootstrap bootstrap)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            if (nativeStepPlans == null)
                throw new ArgumentNullException(nameof(nativeStepPlans));
            (bootstrap ?? throw new ArgumentNullException(nameof(bootstrap)))
                .PrepareGeneration(inputs, nativeStepPlans);
        }

        internal ProductionSessionControl ActivateGeneration(
            CanonicalGenerationInputs inputs,
            IGenerationNativeStepPlanPort nativeStepPlans,
            AuthenticatedControlBootstrap bootstrap,
            GenerationCommandPlane commandPlane)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            if (nativeStepPlans == null)
                throw new ArgumentNullException(nameof(nativeStepPlans));
            if (bootstrap == null) throw new ArgumentNullException(nameof(bootstrap));
            if (commandPlane == null)
                throw new ArgumentNullException(nameof(commandPlane));
            if (bootstrap.CanonicalGeneration != inputs.CanonicalGeneration
                || commandPlane.CanonicalGeneration != inputs.CanonicalGeneration
                || commandPlane.SessionFactories.CanonicalGeneration
                    != inputs.CanonicalGeneration
                || !ReferenceEquals(commandPlane.NativeStepPlans, nativeStepPlans)
                || !ReferenceEquals(
                    commandPlane.HostAdmissionPorts.FrozenManifest,
                    inputs.FrozenManifest)
                || !ReferenceEquals(
                    commandPlane.HostAdmissionPorts.Capacities,
                    inputs.SessionCapacities)
                || !ReferenceEquals(
                    commandPlane.HostAdmissionPorts.TrustedBindings,
                    bootstrap.TrustedBindings)
                || !ReferenceEquals(
                    commandPlane.HostAdmissionPorts.Issuer,
                    inputs.HostIssuer)
                || !ReferenceEquals(
                    commandPlane.HostAdmissionPorts.SnapshotTransfers,
                    inputs.SnapshotTransfers))
            {
                throw new ArgumentException(
                    "Bootstrap, command plane, and control inputs must target one generation.");
            }
            var clientFactory = commandPlane.SessionFactories.Client;
            var reconnectActivation = new ProductionClientReconnectActivation(
                _reconnectInputs.Create(bootstrap.ClientProjections, clientFactory),
                _publication);
            bool reconnectBound = false;
            try
            {
                _reconnectActivation.Bind(reconnectActivation);
                reconnectBound = true;
                var components = new GenerationControlComponents
                {
                    Bootstrap = bootstrap,
                    Connections = bootstrap.Connections,
                    TransportLifecycle = bootstrap.TransportLifecycle,
                    TransportActivation = bootstrap.TransportActivation,
                    BindingResolver = bootstrap.TrustedBindings,
                    HostAdmissionPorts = commandPlane.HostAdmissionPorts,
                    HostAdmissions = bootstrap.HostAdmissions,
                    ClientProjections = bootstrap.ClientProjections,
                    ClientTailBuffer = bootstrap.ClientTailBuffer,
                    ClientRuntimeFactory = clientFactory,
                    ClientHandshakeTransport = bootstrap.ClientHandshakeTransport,
                    HostAdmissionTransport = bootstrap.HostAdmissionTransport,
                    ClientHandshake = bootstrap.ClientHandshake,
                    Ingress = bootstrap.Ingress,
                    ClientActivation = bootstrap.ClientActivation,
                    ReconnectActivation = _reconnectActivation,
                    ReconnectActivationInstance = reconnectActivation,
                    NativeStepPlans = nativeStepPlans
                };
                var control = new ProductionSessionControl(
                    inputs, _termination, components);
                commandPlane.FinalizeControl(bootstrap);
                bootstrap.CompleteGenerationActivation(
                    inputs, nativeStepPlans, control);
                return control;
            }
            catch
            {
                reconnectActivation.Close();
                if (reconnectBound)
                    _reconnectActivation.ClearExact(reconnectActivation);
                commandPlane.ReleaseUnpublished();
                bootstrap.AbortPreparedGeneration(inputs.CanonicalGeneration);
                throw;
            }
        }
    }
}
