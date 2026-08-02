using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public interface IP13BootstrapActivationReservation : IDisposable
    {
        P13AuthenticatedControlBootstrap Bootstrap { get; }
        CanonicalEpochGeneration Generation { get; }
        MultiplayerRuntimeRole Role { get; }
        void CommitActive();
    }

    public interface IHostAuthoritySeedSource
    {
        bool TryReadPersistedSeed(
            out HostAuthoritySeed seed,
            out IP13ArtifactCurrentness currentness);
    }

    public interface IClientSessionPreloadSource
    {
        bool TryReadAuthenticatedPreload(
            out AuthenticatedClientSessionPreload preload,
            out IP13ArtifactCurrentness currentness);
    }

    public interface IP13AuthenticatedClientPreloadSource
        : IClientSessionPreloadSource
    {
        bool HasActiveSession { get; }
        MultiplayerRuntimeRole? ActiveRole { get; }
        P13AuthenticatedControlBootstrap PrepareBootstrap();
        IP13BootstrapActivationReservation PrepareActive(
            P13AuthenticatedControlBootstrap bootstrap,
            CanonicalEpochGeneration generation,
            MultiplayerRuntimeRole role);
        void ReleaseAttempt(P13AuthenticatedControlBootstrap bootstrap);
        void ReleaseActive(
            P13AuthenticatedControlBootstrap bootstrap,
            CanonicalEpochGeneration generation);
    }

    public interface IP13FreshHostGenesisActivationSource
        : IFreshHostGenesisOriginSource
    {
        FreshHostGenesisOrigin CreateWithNativeFacts(
            BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim,
            HostBootstrapWorldLoadCompletion hostCompletion,
            out P13FreshHostGenesisClaimLease genesisClaim);
    }

    public interface IP13ClientControlInputsSource
    {
        P13CanonicalGenerationInputs Create(
            AuthenticatedClientSessionPreload preload);
    }

    public enum P13RuntimeSessionActivationResult
    {
        Applied = 1,
        AlreadyActive = 2,
        AwaitingClientMaterial = 3,
        Rejected = 4
    }

    public sealed class P13FreshHostSessionActivation
    {
        public NativeWorldLoadCompletion NativeCompletion { get; }
        public HostBootstrapWorldLoadCompletion HostCompletion { get; }
        public TrustedProposalIdentity LocalAuthority { get; }

        public P13FreshHostSessionActivation(
            NativeWorldLoadCompletion nativeCompletion,
            HostBootstrapWorldLoadCompletion hostCompletion,
            TrustedProposalIdentity localAuthority)
        {
            NativeCompletion = nativeCompletion
                ?? throw new ArgumentNullException(nameof(nativeCompletion));
            HostCompletion = hostCompletion
                ?? throw new ArgumentNullException(nameof(hostCompletion));
            LocalAuthority = localAuthority
                ?? throw new ArgumentNullException(nameof(localAuthority));
        }
    }

    public sealed class FreshHostActivationPorts
    {
        internal IP13FreshHostGenesisActivationSource Origins { get; }
        public IFreshHostWorldRandomFactSource RandomFacts { get; }

        public FreshHostActivationPorts(
            IP13FreshHostGenesisActivationSource origins,
            IFreshHostWorldRandomFactSource randomFacts)
        {
            Origins = origins ?? throw new ArgumentNullException(nameof(origins));
            RandomFacts = randomFacts
                ?? throw new ArgumentNullException(nameof(randomFacts));
        }
    }

    public sealed class P13SessionActivationSources
    {
        internal IP13FreshHostControlInputsFactory HostControls { get; }
        internal IP13AuthenticatedClientPreloadSource ClientPreloads { get; }
        internal IP13ClientControlInputsSource ClientControls { get; }
        internal IP13ClientSnapshotActivationFactory ClientActivation { get; }

        public P13SessionActivationSources(
            IP13FreshHostControlInputsFactory hostControls,
            IP13AuthenticatedClientPreloadSource clientPreloads,
            IP13ClientControlInputsSource clientControls,
            IP13ClientSnapshotActivationFactory clientActivation)
        {
            HostControls = hostControls
                ?? throw new ArgumentNullException(nameof(hostControls));
            ClientPreloads = clientPreloads
                ?? throw new ArgumentNullException(nameof(clientPreloads));
            ClientControls = clientControls
                ?? throw new ArgumentNullException(nameof(clientControls));
            ClientActivation = clientActivation
                ?? throw new ArgumentNullException(nameof(clientActivation));
        }
    }

    public sealed class ProductionSessionLifecycleBridge
        : IPreGenerationNativeTickActivationPump
    {
        private readonly object _gate = new object();
        private readonly IP13FreshHostGenesisActivationSource _hostOrigins;
        private readonly IFreshHostWorldRandomFactSource _freshHostFacts;
        private readonly P13GenerationAssemblyCoordinator _coordinator;
        private readonly IP13FreshHostControlInputsFactory _hostControls;
        private readonly IP13AuthenticatedClientPreloadSource _clientPreloads;
        private readonly IP13ClientControlInputsSource _clientControls;
        private readonly IP13ClientSnapshotActivationFactory _clientActivation;
        private P13FreshHostSessionActivation _pendingFreshHost;

        public ProductionSessionLifecycleBridge(
            FreshHostActivationPorts freshHost,
            P13GenerationAssemblyCoordinator coordinator,
            P13SessionActivationSources sources)
        {
            if (freshHost == null) throw new ArgumentNullException(nameof(freshHost));
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            _hostOrigins = freshHost.Origins;
            _freshHostFacts = freshHost.RandomFacts;
            _coordinator = coordinator
                ?? throw new ArgumentNullException(nameof(coordinator));
            _hostControls = sources.HostControls;
            _clientPreloads = sources.ClientPreloads;
            _clientControls = sources.ClientControls;
            _clientActivation = sources.ClientActivation;
        }

        public P13RuntimeSessionActivationResult TryActivateFreshHost(
            P13FreshHostSessionActivation activation)
        {
            if (!IsHostActivation(activation))
                return P13RuntimeSessionActivationResult.Rejected;
            lock (_gate)
            {
                if (_clientPreloads.HasActiveSession)
                    return P13RuntimeSessionActivationResult.AlreadyActive;
                P13AuthenticatedControlBootstrap bootstrap =
                    _clientPreloads.PrepareBootstrap();
                if (!_freshHostFacts.TryClaimExact(
                        activation.NativeCompletion,
                        out BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim))
                {
                    _clientPreloads.ReleaseAttempt(bootstrap);
                    return P13RuntimeSessionActivationResult.Rejected;
                }
                using (claim)
                {
                    P13FreshHostGenesisClaimLease genesisClaim = null;
                    bool handedToCoordinator = false;
                    try
                    {
                        FreshHostGenesisOrigin origin =
                            _hostOrigins.CreateWithNativeFacts(
                                claim,
                                activation.HostCompletion,
                                out genesisClaim);
                        var request = new P13FreshHostAssemblyRequest(
                            origin,
                            genesisClaim,
                            activation.LocalAuthority,
                            _hostControls,
                            bootstrap);
                        handedToCoordinator = true;
                        _coordinator.AssembleFreshHost(request);
                        claim.Commit();
                        return P13RuntimeSessionActivationResult.Applied;
                    }
                    catch (ArgumentException)
                    {
                        ReleaseUnhandedFreshAttempt(
                            bootstrap, genesisClaim, handedToCoordinator);
                        return P13RuntimeSessionActivationResult.Rejected;
                    }
                    catch (InvalidOperationException)
                    {
                        ReleaseUnhandedFreshAttempt(
                            bootstrap, genesisClaim, handedToCoordinator);
                        return P13RuntimeSessionActivationResult.Rejected;
                    }
                }
            }
        }

        internal P13AuthenticatedControlBootstrap PrepareAuthenticatedBootstrap()
            => _clientPreloads.PrepareBootstrap();

        public P13RuntimeSessionActivationResult TryActivateClient(
            TrustedProposalIdentity localAuthority)
        {
            if (!IsClientIdentity(localAuthority))
                return P13RuntimeSessionActivationResult.Rejected;
            lock (_gate)
            {
                if (_clientPreloads.HasActiveSession)
                    return P13RuntimeSessionActivationResult.AlreadyActive;
                P13AuthenticatedControlBootstrap bootstrap =
                    _clientPreloads.PrepareBootstrap();
                if (!_clientPreloads.TryReadAuthenticatedPreload(
                        out AuthenticatedClientSessionPreload preload,
                        out IP13ArtifactCurrentness currentness)
                    || preload == null
                    || currentness?.IsCurrent != true)
                    return P13RuntimeSessionActivationResult.AwaitingClientMaterial;
                bool handedToCoordinator = false;
                try
                {
                    var material = new P13ClientSnapshotAssemblyMaterial(
                        preload);
                    P13CanonicalGenerationInputs controlInputs =
                        _clientControls.Create(preload);
                    var request = new P13ClientAssemblyRequest(
                        material, controlInputs, localAuthority, bootstrap);
                    handedToCoordinator = true;
                    _coordinator.AssembleClient(request, _clientActivation);
                    return P13RuntimeSessionActivationResult.Applied;
                }
                catch (ArgumentException)
                {
                    if (!handedToCoordinator)
                        _clientPreloads.ReleaseAttempt(bootstrap);
                    return P13RuntimeSessionActivationResult.Rejected;
                }
                catch (InvalidOperationException)
                {
                    if (!handedToCoordinator)
                        _clientPreloads.ReleaseAttempt(bootstrap);
                    return P13RuntimeSessionActivationResult.Rejected;
                }
            }
        }

        public void TerminateP13Session()
        {
            lock (_gate)
            {
                _coordinator.TerminateP13Session();
            }
        }

        public void PrepareFreshHostActivation(
            P13FreshHostSessionActivation activation)
        {
            if (!IsHostActivation(activation))
                throw new ArgumentException(
                    "Pending fresh-host activation is not exact.",
                    nameof(activation));
            lock (_gate)
            {
                if (_clientPreloads.HasActiveSession || _pendingFreshHost != null)
                    throw new InvalidOperationException(
                        "A P13 session or pending fresh-host activation already exists.");
                _pendingFreshHost = activation;
            }
        }

        public void PumpAfterNativeTickCapture()
        {
            P13FreshHostSessionActivation activation;
            lock (_gate)
            {
                activation = _pendingFreshHost
                    ?? throw new InvalidOperationException(
                        "The native-tick pump has no exact pending activation.");
                _pendingFreshHost = null;
            }
            P13RuntimeSessionActivationResult result =
                TryActivateFreshHost(activation);
            if (result != P13RuntimeSessionActivationResult.Applied)
                throw new InvalidOperationException(
                    "The exact post-native-tick fresh-host activation failed closed.");
        }

        private void ReleaseUnhandedFreshAttempt(
            P13AuthenticatedControlBootstrap bootstrap,
            P13FreshHostGenesisClaimLease genesisClaim,
            bool handedToCoordinator)
        {
            if (handedToCoordinator)
                return;
            try
            {
                if (genesisClaim?.State == P13FreshHostGenesisClaimState.Pending)
                    genesisClaim.ReleaseUnpublished();
            }
            finally
            {
                _clientPreloads.ReleaseAttempt(bootstrap);
            }
        }

        private static bool IsHostActivation(P13FreshHostSessionActivation activation)
            => activation != null
                && IsIdentity(activation.LocalAuthority)
                && activation.LocalAuthority.SourcePeer.Equals(LogicalPeerId.HostSystem)
                && activation.NativeCompletion.OperationGeneration
                    == activation.HostCompletion.OperationGeneration;

        private static bool IsClientIdentity(TrustedProposalIdentity identity)
            => IsIdentity(identity)
                && !identity.SourcePeer.Equals(LogicalPeerId.HostSystem);

        private static bool IsIdentity(TrustedProposalIdentity identity)
            => identity?.SourcePeer != null
                && identity.Binding != null
                && string.Equals(
                    identity.SourcePeer.Value,
                    identity.Binding.AuthenticatedSenderId,
                    StringComparison.Ordinal)
                && identity.Binding.ConnectionGeneration.Value > 0;
    }
}
