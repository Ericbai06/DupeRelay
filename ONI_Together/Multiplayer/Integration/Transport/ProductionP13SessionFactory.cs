using System;
using ONI_Together.Multiplayer.Client;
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
    public sealed class P13HostGenerationPorts
    {
        public IP13AuthorityAdmissionMaterialIssuer Issuer { get; }
        public IP13SnapshotTransferVerifier SnapshotTransfers { get; }

        public P13HostGenerationPorts(
            IP13AuthorityAdmissionMaterialIssuer issuer,
            IP13SnapshotTransferVerifier snapshotTransfers)
        {
            Issuer = issuer ?? throw new ArgumentNullException(nameof(issuer));
            SnapshotTransfers = snapshotTransfers
                ?? throw new ArgumentNullException(nameof(snapshotTransfers));
            if (!ReferenceEquals(Issuer, SnapshotTransfers))
                throw new ArgumentException(
                    "P13 generation admission issuer and transfer source must be one instance.",
                    nameof(snapshotTransfers));
        }
    }

    public sealed class P13HostGenerationInputs
    {
        public P13FrozenManifest FrozenManifest { get; }
        public P13SessionCapacities SessionCapacities { get; }
        public P13HostGenerationPorts Ports { get; }

        public P13HostGenerationInputs(
            P13FrozenManifest frozenManifest,
            P13SessionCapacities sessionCapacities,
            P13HostGenerationPorts ports)
        {
            FrozenManifest = frozenManifest
                ?? throw new ArgumentNullException(nameof(frozenManifest));
            SessionCapacities = sessionCapacities
                ?? throw new ArgumentNullException(nameof(sessionCapacities));
            Ports = ports ?? throw new ArgumentNullException(nameof(ports));
        }
    }

    public sealed class P13ClientGenerationInputs
    {
        public ClientSessionCatalogs Catalogs { get; }
        public ClientSessionPorts Ports { get; }
        public ClientSessionCapacities Capacities { get; }

        public P13ClientGenerationInputs(
            ClientSessionCatalogs catalogs,
            ClientSessionPorts ports,
            ClientSessionCapacities capacities)
        {
            Catalogs = catalogs ?? throw new ArgumentNullException(nameof(catalogs));
            Ports = ports ?? throw new ArgumentNullException(nameof(ports));
            Capacities = capacities ?? throw new ArgumentNullException(nameof(capacities));
        }
    }

    public sealed class P13GenerationBoundaryInputs
    {
        public IP13CanonicalWireIngress WireIngress { get; }
        public IP13SessionDispatchTerminationPort DispatchTermination { get; }

        public P13GenerationBoundaryInputs(
            IP13CanonicalWireIngress wireIngress,
            IP13SessionDispatchTerminationPort dispatchTermination)
        {
            WireIngress = wireIngress ?? throw new ArgumentNullException(nameof(wireIngress));
            DispatchTermination = dispatchTermination
                ?? throw new ArgumentNullException(nameof(dispatchTermination));
        }
    }

    public sealed class P13GenerationDependencies
    {
        public P13HostGenerationInputs Host { get; }
        public P13ClientGenerationInputs Client { get; }
        public P13GenerationBoundaryInputs Boundary { get; }

        public P13GenerationDependencies(
            P13HostGenerationInputs host,
            P13ClientGenerationInputs client,
            P13GenerationBoundaryInputs boundary)
        {
            Host = host ?? throw new ArgumentNullException(nameof(host));
            Client = client ?? throw new ArgumentNullException(nameof(client));
            Boundary = boundary ?? throw new ArgumentNullException(nameof(boundary));
        }
    }

    public sealed class P13CanonicalGenerationInputs
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public P13FrozenManifest FrozenManifest { get; }
        public P13SessionCapacities SessionCapacities { get; }
        public IP13AuthorityAdmissionMaterialIssuer HostIssuer { get; }
        public IP13SnapshotTransferVerifier SnapshotTransfers { get; }
        public ClientSessionCatalogs ClientCatalogs { get; }
        public ClientSessionPorts ClientPorts { get; }
        public ClientSessionCapacities ClientCapacities { get; }
        public IP13CanonicalWireIngress WireIngress { get; }
        public IP13SessionDispatchTerminationPort DispatchTermination { get; }

        public P13CanonicalGenerationInputs(
            CanonicalEpochGeneration canonicalGeneration,
            P13GenerationDependencies dependencies)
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

    public sealed class P13HostSessionAdmissionSlot
        : IP13HostSessionAdmissionPort
    {
        private readonly object _gate = new object();
        private CanonicalEpochGeneration? _generation;
        private IP13SessionAdmissionPort _admissions;

        internal void PrepareGeneration(CanonicalEpochGeneration generation)
        {
            if (generation.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(generation));
            lock (_gate)
            {
                if (_generation.HasValue || _admissions != null)
                    throw new InvalidOperationException(
                        "The P13 host admission generation is already prepared.");
                _generation = generation;
            }
        }

        public void Bind(IP13SessionAdmissionPort admissions)
        {
            if (admissions == null) throw new ArgumentNullException(nameof(admissions));
            lock (_gate)
            {
                if (!_generation.HasValue || _admissions != null)
                    throw new InvalidOperationException(
                        "The P13 host admission port is not prepared or is already bound.");
                _admissions = admissions;
            }
        }

        internal void ReleaseGeneration(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (!_generation.HasValue || _generation.Value != generation)
                    throw new InvalidOperationException(
                        "Only the exact P13 host admission generation may release.");
                _admissions = null;
                _generation = null;
            }
        }

        public P13HostAdmissionResult AdmitHello(
            P13ClientHello hello,
            P13TrustedTransportBinding source)
            => Admit(source, admission => admission.Admit(hello, source.Source));

        public P13HostAdmissionResult AdmitReconnect(
            P13ClientReconnect reconnect,
            P13TrustedTransportBinding source)
            => Admit(source, admission => admission.Reconnect(reconnect, source.Source));

        private P13HostAdmissionResult Admit(
            P13TrustedTransportBinding source,
            Func<IP13SessionAdmissionPort, P13ClientAdmission> invoke)
        {
            if (source == null || invoke == null)
                return P13HostAdmissionResult.Rejected("P13 admission source is absent.");
            try
            {
                IP13SessionAdmissionPort admissions;
                CanonicalEpochGeneration? generation;
                lock (_gate)
                {
                    admissions = _admissions;
                    generation = _generation;
                }
                if (admissions == null || !generation.HasValue)
                    return P13HostAdmissionResult.Terminal(
                        "P13 host admission is not bound to authority.");
                if (source.Source.SessionEpoch != generation.Value.Value)
                    return P13HostAdmissionResult.Terminal(
                        "P13 host admission source targets another generation.");
                P13ClientAdmission result = invoke(admissions);
                return result != null && result.LeaseBinding.Equals(
                    P13LeaseBinding.FromTrustedConnection(source.Connection))
                    ? P13HostAdmissionResult.Accepted(result)
                    : P13HostAdmissionResult.Terminal(
                        "P13 host admission returned mismatched lease material.");
            }
            catch (HostAuthorityTerminalException exception)
            {
                return P13HostAdmissionResult.Terminal(exception.Message);
            }
            catch (InvalidOperationException exception)
            {
                return P13HostAdmissionResult.Rejected(exception.Message);
            }
        }
    }

    public sealed class P13AuthenticatedClientSessionProjectionMaterializer
        : IAuthenticatedClientSessionProjectionMaterializer
    {
        private readonly ClientSessionCapacities _capacities;

        public P13AuthenticatedClientSessionProjectionMaterializer(
            ClientSessionCapacities capacities)
        {
            _capacities = capacities ?? throw new ArgumentNullException(nameof(capacities));
        }

        public bool TryMaterialize(
            P13ClientAdmission admission,
            P13TrustedTransportBinding trustedHost,
            out AuthenticatedClientSessionProjection projection)
        {
            projection = null;
            if (admission == null || trustedHost == null
                || !trustedHost.Source.SenderIsHost
                || !admission.LeaseBinding.Equals(
                    P13LeaseBinding.FromTrustedConnection(trustedHost.Connection)))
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
                if (admission.Mode == P13AdmissionMode.Reconnect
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
            P13ClientAdmission admission)
        {
            P13SnapshotManifestIdentity manifest = admission.SnapshotTransfer.Manifest;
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

    public sealed class ProductionP13SessionControlFactory
    {
        private readonly P13SessionTerminationSlot _termination;
        private readonly IP13NativeTransportFactory _nativeTransports;
        private readonly ProductionClientReconnectActivationSlot _reconnectActivation;
        private readonly IClientReconnectActivationInputsFactory _reconnectInputs;
        private readonly IClientSessionRuntimePublication _publication;

        public ProductionP13SessionControlFactory(
            P13SessionTerminationSlot termination,
            IP13NativeTransportFactory nativeTransports,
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

        public P13AuthenticatedControlBootstrap PrepareBootstrap(
            P13AuthenticatedControlBootstrapInputs inputs)
            => new P13AuthenticatedControlBootstrap(
                inputs ?? throw new ArgumentNullException(nameof(inputs)),
                _nativeTransports);

        internal void PrepareGeneration(
            P13CanonicalGenerationInputs inputs,
            IP13GenerationNativeStepPlanPort nativeStepPlans,
            P13AuthenticatedControlBootstrap bootstrap)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            if (nativeStepPlans == null)
                throw new ArgumentNullException(nameof(nativeStepPlans));
            (bootstrap ?? throw new ArgumentNullException(nameof(bootstrap)))
                .PrepareGeneration(inputs, nativeStepPlans);
        }

        internal ProductionP13SessionControl ActivateGeneration(
            P13CanonicalGenerationInputs inputs,
            IP13GenerationNativeStepPlanPort nativeStepPlans,
            P13AuthenticatedControlBootstrap bootstrap,
            P13GenerationCommandPlane commandPlane)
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
                var components = new P13GenerationControlComponents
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
                var control = new ProductionP13SessionControl(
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
