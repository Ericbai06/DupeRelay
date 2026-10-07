using System;
using System.Collections.Generic;
using System.Globalization;
using ONI_Together.Diagnostics;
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
    public interface IBootstrapActivationReservation : IDisposable
    {
        AuthenticatedControlBootstrap Bootstrap { get; }
        CanonicalEpochGeneration Generation { get; }
        MultiplayerRuntimeRole Role { get; }
        void CommitActive();
    }

    public interface IHostAuthoritySeedSource
    {
        bool TryReadPersistedSeed(
            out HostAuthoritySeed seed,
            out IArtifactCurrentness currentness);
    }

    public interface IClientSessionPreloadSource
    {
        bool TryReadAuthenticatedPreload(
            out AuthenticatedClientSessionPreload preload,
            out IArtifactCurrentness currentness);
    }

    public interface IAuthenticatedClientPreloadSource
        : IClientSessionPreloadSource
    {
        bool HasActiveSession { get; }
        MultiplayerRuntimeRole? ActiveRole { get; }
        AuthenticatedControlBootstrap PrepareBootstrap();
        IBootstrapActivationReservation PrepareActive(
            AuthenticatedControlBootstrap bootstrap,
            CanonicalEpochGeneration generation,
            MultiplayerRuntimeRole role);
        void ReleaseAttempt(AuthenticatedControlBootstrap bootstrap);
        void ReleaseActive(
            AuthenticatedControlBootstrap bootstrap,
            CanonicalEpochGeneration generation);
    }

    public interface IFreshHostGenesisActivationSource
        : IFreshHostGenesisOriginSource
    {
        FreshHostGenesisOrigin CreateWithNativeFacts(
            BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim,
            IHostWorldLoadCompletion hostCompletion,
            out FreshHostGenesisClaimLease genesisClaim);
    }

    public interface IClientControlInputsSource
    {
        CanonicalGenerationInputs Create(
            AuthenticatedClientSessionPreload preload);
    }

    public interface IClientHelloSource
    {
        ClientHello Create(LobbySessionPassword lobbyPassword);
    }

    public enum RuntimeSessionActivationResult
    {
        Applied = 1,
        AlreadyActive = 2,
        AwaitingClientMaterial = 3,
        Rejected = 4
    }

    public sealed class FreshHostSessionActivation
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public NativeWorldLoadCompletion NativeCompletion { get; }
        public IHostWorldLoadCompletion HostCompletion { get; }
        public TrustedProposalIdentity LocalAuthority { get; }

        public FreshHostSessionActivation(
            CanonicalEpochGeneration canonicalGeneration,
            NativeWorldLoadCompletion nativeCompletion,
            IHostWorldLoadCompletion hostCompletion,
            TrustedProposalIdentity localAuthority)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            CanonicalGeneration = canonicalGeneration;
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
        internal IFreshHostGenesisActivationSource Origins { get; }
        public IFreshHostWorldRandomFactSource RandomFacts { get; }
        internal HostAuthoritySessionSlot HostSession { get; }
        internal HostWorldReloadFence HostReloadFence { get; }

        public FreshHostActivationPorts(
            IFreshHostGenesisActivationSource origins,
            IFreshHostWorldRandomFactSource randomFacts,
            HostAuthoritySessionSlot hostSession,
            HostWorldReloadFence hostReloadFence)
        {
            Origins = origins ?? throw new ArgumentNullException(nameof(origins));
            RandomFacts = randomFacts
                ?? throw new ArgumentNullException(nameof(randomFacts));
            HostSession = hostSession
                ?? throw new ArgumentNullException(nameof(hostSession));
            HostReloadFence = hostReloadFence
                ?? throw new ArgumentNullException(nameof(hostReloadFence));
        }
    }

    public sealed class SessionActivationSources
    {
        internal IFreshHostControlInputsFactory HostControls { get; }
        internal IAuthenticatedClientPreloadSource ClientPreloads { get; }
        internal IClientControlInputsSource ClientControls { get; }
        internal IClientSnapshotActivationFactory ClientActivation { get; }
        internal IClientHelloSource ClientHello { get; }

        public SessionActivationSources(
            IFreshHostControlInputsFactory hostControls,
            IAuthenticatedClientPreloadSource clientPreloads,
            IClientControlInputsSource clientControls,
            IClientSnapshotActivationFactory clientActivation,
            IClientHelloSource clientHello)
        {
            HostControls = hostControls
                ?? throw new ArgumentNullException(nameof(hostControls));
            ClientPreloads = clientPreloads
                ?? throw new ArgumentNullException(nameof(clientPreloads));
            ClientControls = clientControls
                ?? throw new ArgumentNullException(nameof(clientControls));
            ClientActivation = clientActivation
                ?? throw new ArgumentNullException(nameof(clientActivation));
            ClientHello = clientHello
                ?? throw new ArgumentNullException(nameof(clientHello));
        }
    }

    public sealed class ProductionSessionLifecycleBridge
        : IPreGenerationNativeTickActivationPump
    {
        private readonly object _gate = new object();
        private readonly IFreshHostGenesisActivationSource _hostOrigins;
        private readonly IFreshHostWorldRandomFactSource _freshHostFacts;
        private readonly HostAuthoritySessionSlot _hostAuthority;
        private readonly HostWorldReloadFence _hostReloadFence;
        private readonly GenerationAssemblyCoordinator _coordinator;
        private readonly IFreshHostControlInputsFactory _hostControls;
        private readonly IAuthenticatedClientPreloadSource _clientPreloads;
        private readonly IClientControlInputsSource _clientControls;
        private readonly IClientSnapshotActivationFactory _clientActivation;
        private readonly IClientHelloSource _clientHello;
        private FreshHostSessionActivation _pendingFreshHost;
        private AuthenticatedControlBootstrap _pendingClientBootstrap;
        private string _lastAwaitingMaterial;
        private string _lastClientReadyOutcome;
        private TransportPumpOutcome _clientHandshakeFault;
        private GenerationRuntime _activeRuntime;
        private System.Action _hostActivationCommitted;
        private System.Action<TrustedProposalIdentity> _clientAdmissionInstalled;
        private System.Action<TransportPumpOutcome> _clientTransportFaulted;
        private bool _hostActivationAwaitingCanonicalLive;

        public ProductionSessionLifecycleBridge(
            FreshHostActivationPorts freshHost,
            GenerationAssemblyCoordinator coordinator,
            SessionActivationSources sources)
        {
            if (freshHost == null) throw new ArgumentNullException(nameof(freshHost));
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            _hostOrigins = freshHost.Origins;
            _freshHostFacts = freshHost.RandomFacts;
            _hostAuthority = freshHost.HostSession;
            _hostReloadFence = freshHost.HostReloadFence;
            _coordinator = coordinator
                ?? throw new ArgumentNullException(nameof(coordinator));
            _hostControls = sources.HostControls;
            _clientPreloads = sources.ClientPreloads;
            _clientControls = sources.ClientControls;
            _clientActivation = sources.ClientActivation;
            _clientHello = sources.ClientHello;
        }

        public RuntimeSessionActivationResult TryActivateFreshHost(
            FreshHostSessionActivation activation)
        {
            if (!IsHostActivation(activation))
                return RuntimeSessionActivationResult.Rejected;
            PrepareFreshHostLayout(activation.CanonicalGeneration);
            AuthenticatedControlBootstrap bootstrap =
                _clientPreloads.PrepareBootstrap();
            return TryActivateFreshHost(activation, bootstrap);
        }

        internal RuntimeSessionActivationResult TryActivateFreshHost(
            FreshHostSessionActivation activation,
            AuthenticatedControlBootstrap bootstrap)
        {
            if (!IsHostActivation(activation))
            {
                ProductionLog.LogError(
                    "Fresh-host activation was rejected before claim: "
                    + DescribeHostActivation(activation));
                return RuntimeSessionActivationResult.Rejected;
            }
            if (bootstrap == null)
                throw new ArgumentNullException(nameof(bootstrap));
            lock (_gate)
            {
                if (_clientPreloads.HasActiveSession)
                    return RuntimeSessionActivationResult.AlreadyActive;
                if (!_freshHostFacts.TryClaimExact(
                        activation.NativeCompletion,
                        out BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim))
                {
                    ProductionLog.LogError(
                        "Fresh-host activation was rejected: the exact random fact claim failed.");
                    _clientPreloads.ReleaseAttempt(bootstrap);
                    return RuntimeSessionActivationResult.Rejected;
                }
                using (claim)
                {
                    FreshHostGenesisClaimLease genesisClaim = null;
                    bool handedToCoordinator = false;
                    try
                    {
                        FreshHostGenesisOrigin origin =
                            _hostOrigins.CreateWithNativeFacts(
                                claim,
                                activation.HostCompletion,
                                out genesisClaim);
                        var request = new FreshHostAssemblyRequest(
                            origin,
                            genesisClaim,
                            activation.LocalAuthority,
                            _hostControls,
                            bootstrap);
                        handedToCoordinator = true;
                        _activeRuntime = _coordinator.AssembleFreshHost(request);
                        SnapshotGeneration snapshotGeneration =
                            _hostReloadFence.Capability?.SnapshotGeneration
                            ?? throw new InvalidOperationException(
                                "Fresh-host RESTORE has no exact snapshot generation.");
                        _hostAuthority.ScheduleRestoreAfterCompletedReload(
                            snapshotGeneration, _hostReloadFence);
                        _hostActivationAwaitingCanonicalLive = true;
                        claim.Commit();
                        ProductionLog.Debug(
                            "[host] fresh-host activation assembled and claimed.");
                        return RuntimeSessionActivationResult.Applied;
                    }
                    catch (ArgumentException error)
                    {
                        ProductionLog.LogError(
                            "Fresh-host activation was rejected during assembly: "
                            + error);
                        ReleaseUnhandedFreshAttempt(
                            bootstrap, genesisClaim, handedToCoordinator);
                        return RuntimeSessionActivationResult.Rejected;
                    }
                    catch (InvalidOperationException error)
                    {
                        ProductionLog.LogError(
                            "Fresh-host activation was rejected during assembly: "
                            + error);
                        ReleaseUnhandedFreshAttempt(
                            bootstrap, genesisClaim, handedToCoordinator);
                        return RuntimeSessionActivationResult.Rejected;
                    }
                }
            }
        }

        internal AuthenticatedControlBootstrap PrepareAuthenticatedBootstrap()
        {
            lock (_gate)
            {
                AuthenticatedControlBootstrap bootstrap =
                    _clientPreloads.PrepareBootstrap();
                _clientHandshakeFault = null;
                return bootstrap;
            }
        }

        /// <summary>
        /// Frees the pending-join slot after an attempt that never reached a
        /// runtime. Does not tear the bootstrap down -- its owner does that.
        /// </summary>
        /// <remarks>
        /// <see cref="TerminateSession"/> clears this slot, but it only runs
        /// once a runtime exists. A join that failed before that -- refused by
        /// the host, or timed out waiting for admission -- left the slot armed,
        /// so the next join threw "A client bootstrap attempt is already
        /// prepared" and the player had to restart the game to try again.
        /// </remarks>
        /// <summary>
        /// Hands a finished pre-generation attempt back to the preload source,
        /// so the next join builds a fresh bootstrap.
        /// </summary>
        /// <remarks>
        /// Terminate used to call <c>TerminateAttempt</c> on the bootstrap
        /// directly, which ends that incarnation but leaves the preload source
        /// still holding it -- and <c>PrepareBootstrap</c> hands back whatever
        /// it is holding. The next join therefore got a Terminal bootstrap and
        /// failed with "Bootstrap transport setup is closed after generation
        /// activation", so a joiner the host had refused could not try again
        /// with the right password without restarting the game.
        /// </remarks>
        internal void ReleaseClientAttempt(
            AuthenticatedControlBootstrap bootstrap)
        {
            if (bootstrap == null) return;
            lock (_gate)
            {
                _pendingClientBootstrap = null;
                // Latched against this incarnation, so it goes with it. Left
                // standing it would short-circuit the next join's handshake
                // pump before the new bootstrap sent anything.
                _clientHandshakeFault = null;
            }
            _clientPreloads.ReleaseAttempt(bootstrap);
        }

        internal void ClearPendingClientAttempt()
        {
            lock (_gate)
            {
                _pendingClientBootstrap = null;
                _clientHandshakeFault = null;
            }
        }

        internal AuthenticatedControlBootstrap PrepareClientBootstrap()
        {
            lock (_gate)
            {
                if (_pendingClientBootstrap != null)
                    throw new InvalidOperationException(
                        "A client bootstrap attempt is already prepared.");
                AuthenticatedControlBootstrap bootstrap =
                    _clientPreloads.PrepareBootstrap();
                _clientHandshakeFault = null;
                _pendingClientBootstrap = bootstrap;
                return bootstrap;
            }
        }

        internal ClientHello CreateClientHello(LobbySessionPassword lobbyPassword)
            => _clientHello.Create(lobbyPassword);

        internal void BindClientAdmissionInstalled(
            System.Action<TrustedProposalIdentity> callback)
        {
            if (callback == null) throw new ArgumentNullException(nameof(callback));
            lock (_gate)
            {
                if (_clientAdmissionInstalled != null)
                    throw new InvalidOperationException(
                        "Client admission callback is already bound.");
                _clientAdmissionInstalled = callback;
            }
        }

        internal void BindClientTransportFaulted(
            System.Action<TransportPumpOutcome> callback)
        {
            if (callback == null) throw new ArgumentNullException(nameof(callback));
            lock (_gate)
            {
                if (_clientTransportFaulted != null)
                    throw new InvalidOperationException(
                        "Client transport fault callback is already bound.");
                _clientTransportFaulted = callback;
            }
        }

        internal GenerationRuntime ActiveRuntime
        {
            get { lock (_gate) return _activeRuntime; }
        }

        internal TransportPumpOutcome ClientHandshakeFault
        {
            get { lock (_gate) return _clientHandshakeFault; }
        }

        internal IReadOnlyList<NativeTransportPlayerStatus> CapturePlayers()
        {
            SessionTransportLifecycle transport;
            lock (_gate)
            {
                transport = _activeRuntime?.Control.TransportLifecycle
                    ?? _pendingClientBootstrap?.TransportLifecycle;
            }
            return transport?.CapturePlayers()
                ?? Array.Empty<NativeTransportPlayerStatus>();
        }

        /// <summary>
        /// Closes the session's sockets on the way out of the process.
        /// </summary>
        /// <remarks>
        /// Nothing used to. A player who quits mid-session takes the process
        /// with them and LiteNetLib's NetManager is never stopped, so the peer
        /// it was talking to never receives a disconnect and waits out its full
        /// DisconnectTimeout -- thirty seconds of a host holding egress for a
        /// machine that has exited -- instead of the RemoteConnectionClose it
        /// would get from a deliberate leave. Stopping the manager also joins
        /// its receive thread, which is the thread that was still running
        /// through Mono's own teardown when an exit turned into a SIGBUS.
        ///
        /// Deliberately only the transport: a quitting process has no use for
        /// the session teardown that follows a player pressing Leave, and
        /// running world unloads and root resets from the quit handler would be
        /// a second teardown racing Unity's. TryStop is idempotent and swallows
        /// its own failures, so this is safe on a session that already ended.
        /// </remarks>
        internal void StopTransportForProcessExit()
        {
            SessionTransportLifecycle transport;
            lock (_gate)
            {
                transport = _activeRuntime?.Control.TransportLifecycle
                    ?? _pendingClientBootstrap?.TransportLifecycle;
            }
            if (transport == null) return;
            Diagnostics.ProductionLog.LogWarning(
                "[process-exit] closing the session transport: "
                + transport.TryStop() + ".");
        }

        internal void BindHostActivationCommitted(System.Action callback)
        {
            if (callback == null) throw new ArgumentNullException(nameof(callback));
            lock (_gate)
            {
                if (_hostActivationCommitted != null)
                    throw new InvalidOperationException(
                        "Host activation completion is already bound.");
                _hostActivationCommitted = callback;
            }
        }

        public RuntimeSessionActivationResult TryActivateClient(
            TrustedProposalIdentity localAuthority)
        {
            if (!IsClientIdentity(localAuthority))
            {
                Diagnostics.ProductionLog.LogWarning(
                    "[client-activation] rejected: the local authority is not a"
                    + " client identity: "
                    + (localAuthority == null
                        ? "<none>"
                        : "peer=" + localAuthority.SourcePeer.Value
                            + " binding=" + (localAuthority.Binding == null
                                ? "<none>"
                                : localAuthority.Binding.AuthenticatedSenderId
                                    + "/gen"
                                    + localAuthority.Binding.ConnectionGeneration
                                        .Value)));
                return RuntimeSessionActivationResult.Rejected;
            }
            lock (_gate)
            {
                if (_clientPreloads.HasActiveSession)
                {
                    Diagnostics.ProductionLog.Log(
                        "[client-activation] already active; nothing to assemble.");
                    return RuntimeSessionActivationResult.AlreadyActive;
                }
                AuthenticatedControlBootstrap bootstrap = _pendingClientBootstrap
                    ?? _clientPreloads.PrepareBootstrap();
                if (!_clientPreloads.TryReadAuthenticatedPreload(
                        out AuthenticatedClientSessionPreload preload,
                        out IArtifactCurrentness currentness)
                    || preload == null
                    || currentness?.IsCurrent != true)
                {
                    // This runs every frame the joiner waits for the transfer,
                    // which at 60fps buries every other line in the log. Once
                    // per state change is all the line is worth.
                    string waiting = "preload=" + (preload != null)
                        + " currentness=" + (currentness == null
                            ? "<none>"
                            : currentness.IsCurrent.ToString());
                    if (!string.Equals(waiting, _lastAwaitingMaterial,
                            StringComparison.Ordinal))
                    {
                        _lastAwaitingMaterial = waiting;
                        Diagnostics.ProductionLog.Log(
                            "[client-activation] awaiting material: " + waiting);
                    }
                    return RuntimeSessionActivationResult.AwaitingClientMaterial;
                }
                bool handedToCoordinator = false;
                try
                {
                    var material = new ClientSnapshotAssemblyMaterial(
                        preload);
                    CanonicalGenerationInputs controlInputs =
                        _clientControls.Create(preload);
                    var request = new ClientAssemblyRequest(
                        material, controlInputs, localAuthority, bootstrap);
                    handedToCoordinator = true;
                    _activeRuntime = _coordinator.AssembleClient(
                        request, _clientActivation);
                    _pendingClientBootstrap = null;
                    return RuntimeSessionActivationResult.Applied;
                }
                // Both catches used to discard the exception and answer with a
                // bare Rejected, which is the least useful thing a failed join
                // can say. The message is the diagnosis.
                catch (ArgumentException error)
                {
                    Diagnostics.ProductionLog.LogWarning(
                        "[client-activation] rejected while assembling"
                        + " (handedToCoordinator=" + handedToCoordinator + "): "
                        + error);
                    if (!handedToCoordinator)
                        _clientPreloads.ReleaseAttempt(bootstrap);
                    return RuntimeSessionActivationResult.Rejected;
                }
                catch (InvalidOperationException error)
                {
                    Diagnostics.ProductionLog.LogWarning(
                        "[client-activation] rejected while assembling"
                        + " (handedToCoordinator=" + handedToCoordinator + "): "
                        + error);
                    if (!handedToCoordinator)
                        _clientPreloads.ReleaseAttempt(bootstrap);
                    return RuntimeSessionActivationResult.Rejected;
                }
            }
        }

        internal void PrepareFreshHostLayout(
            CanonicalEpochGeneration generation)
            => _coordinator.PrepareFreshHostLayout(generation);

        internal void PromoteClientLoaded()
            => _coordinator.PromoteClientLoaded();

        internal void ReplaceFreshHostRandomForRecovery(
            NativeWorldLoadCompletion completion,
            Common.Protocol.ImmutablePayload restoredRandom)
        {
            if (_freshHostFacts is not BootstrapWorldLifecycleEventSink facts)
                throw new InvalidOperationException(
                    "Host recovery requires the production exact world random fact source.");
            facts.ReplaceUnclaimedRandomForRecovery(completion, restoredRandom);
        }

        public void TerminateSession()
        {
            lock (_gate)
            {
                try { _coordinator.TerminateSession(); }
                finally
                {
                    _activeRuntime = null;
                    _pendingClientBootstrap = null;
                }
            }
        }

        public void PrepareFreshHostActivation(
            FreshHostSessionActivation activation)
        {
            // Four independent facts in one sentence, thrown out of the world
            // spawn where it strands the host with no session: the values are
            // the only thing that says which of them disagreed.
            if (!IsHostActivation(activation))
                throw new ArgumentException(
                    "Pending fresh-host activation is not exact: "
                    + DescribeHostActivation(activation)
                    + ";generation="
                    + (activation == null
                        ? "null"
                        : activation.CanonicalGeneration.Value.ToString(
                            CultureInfo.InvariantCulture)),
                    nameof(activation));
            lock (_gate)
            {
                if (_clientPreloads.HasActiveSession || _pendingFreshHost != null)
                    throw new InvalidOperationException(
                        "A  session or pending fresh-host activation already exists.");
                _pendingFreshHost = activation;
            }
        }

        public bool PumpAfterNativeTickCapture()
        {
            FreshHostSessionActivation activation;
            AuthenticatedControlBootstrap clientBootstrap;
            lock (_gate)
            {
                activation = _pendingFreshHost;
                if (activation != null)
                {
                    _pendingFreshHost = null;
                    clientBootstrap = null;
                }
                else
                {
                    clientBootstrap = _pendingClientBootstrap;
                }
            }
            if (activation == null)
            {
                PumpClientHandshake(clientBootstrap);
                TryCommitHostActivationIfCanonicalLive();
                return false;
            }
            RuntimeSessionActivationResult result =
                TryActivateFreshHost(activation);
            if (result != RuntimeSessionActivationResult.Applied)
                throw new InvalidOperationException(
                    "The exact post-native-tick fresh-host activation failed closed.");
            TryCommitHostActivationIfCanonicalLive();
            return true;
        }

        private void TryCommitHostActivationIfCanonicalLive()
        {
            System.Action committed = null;
            lock (_gate)
            {
                if (!_hostActivationAwaitingCanonicalLive)
                    return;
                if (!_hostAuthority.IsCanonicalLive)
                    return;
                _hostActivationAwaitingCanonicalLive = false;
                committed = _hostActivationCommitted;
            }
            committed?.Invoke();
        }

        private void PumpClientHandshake(
            AuthenticatedControlBootstrap bootstrap)
        {
            if (bootstrap == null)
                return;
            lock (_gate)
            {
                if (_clientHandshakeFault != null)
                    return;
            }
            // Before the pump, so a refusal that landed on an earlier frame is
            // not overtaken by whatever the carrier does next: the host drops a
            // refused joiner, and a carrier-close fault latched first would
            // report the disconnect instead of the reason.
            if (TryLatchHostRefusal(bootstrap)) return;
            // The handshake is a pre-generation activity. Once the snapshot has
            // published and the generation activated there is nothing left to
            // advance, and pumping the handshake on regardless throws every
            // frame -- but the transport underneath still has to be polled. A
            // joiner's world is paused after its spawn, so the simulation tick
            // that would otherwise poll it never runs, and it stops hearing the
            // host at exactly the point ReadyCommitted is sent.
            if (!bootstrap.IsPreGenerationTransportPhase)
            {
                TransportPumpOutcome transportOnly =
                    bootstrap.TryPumpTransportOnly();
                if (transportOnly.Result == TransportPumpResult.Faulted)
                    LatchClientHandshakeFault(transportOnly);
                return;
            }
            TransportPumpOutcome outcome = bootstrap.TryPump();
            if (outcome.Result == TransportPumpResult.Faulted)
            {
                LatchClientHandshakeFault(outcome);
                throw CreateClientHandshakeFault(outcome);
            }
            // And again after it, for a refusal that arrived during this pump.
            if (TryLatchHostRefusal(bootstrap)) return;
            if (bootstrap.ClientHandshake.State
                != ClientHandshakeState.AdmissionInstalled)
            {
                return;
            }
            if (!bootstrap.ClientHandshake.TryCaptureAcceptedAuthority(
                    out TrustedProposalIdentity authority))
            {
                throw new InvalidOperationException(
                    "Client admission installed without an accepted authority identity.");
            }
            System.Action<TrustedProposalIdentity> committed;
            lock (_gate) committed = _clientAdmissionInstalled;
            committed?.Invoke(authority);
        }

        public void PumpClientHandshakeBeforeNativeTickCapture()
        {
            AuthenticatedControlBootstrap clientBootstrap;
            lock (_gate)
            {
                if (_clientHandshakeFault != null)
                    return;
                if (_pendingFreshHost != null)
                    return;
                clientBootstrap = _pendingClientBootstrap;
            }
            PumpClientHandshake(clientBootstrap);
            PumpClientReadyPreparation();
        }

        /// <summary>
        /// Drives a joiner from ReplayingTail to Prepared once its tail replay
        /// has reached its immutable target.
        ///
        /// Nothing did. MultiplayerRuntimeBootstrap.TryPrepareClientReady had
        /// no callers at all -- the same orphan as TryBindClientSession before
        /// it -- so a joiner that had finished replaying simply stayed in
        /// ReplayingTail, and the host was never told it was caught up.
        ///
        /// PrepareReady is safe to call before the target is reached:
        /// TryCaptureFinalCheckpoint fails and nothing transitions. Only the
        /// first outcome per attempt state is logged, so a joiner waiting for
        /// frames does not fill the log at frame rate.
        /// </summary>
        private void PumpClientReadyPreparation()
        {
            if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
                    out RuntimeSessionStatus status)
                || status == null
                || status.Role != MultiplayerRuntimeRole.Client)
                return;
            // A joiner whose epoch has gone terminal is not going to prepare
            // anything, and until this reported it the session sat in
            // ClientLoading forever -- the epoch was dead and the player was
            // still watching a loading screen with no failure to show. Say it
            // once, so the state that matters is visible.
            if (status.IsClientTerminal)
            {
                const string terminal = "epoch is terminal";
                if (!string.Equals(terminal, _lastClientReadyOutcome,
                        StringComparison.Ordinal))
                {
                    _lastClientReadyOutcome = terminal;
                    Diagnostics.ProductionLog.LogWarning(
                        "[client-ready] the client epoch is terminal; this join"
                        + " will not complete.");
                }
                return;
            }
            // No speculative PrepareReady from here. Two hardware runs showed
            // why: being in ReplayingTail is not the same as having reached the
            // tail target, TryCaptureFinalCheckpoint answers Terminal rather
            // than Ignored when it has not, and the call also raised "Typed
            // client tail/Ready flow requires a loading client root". A frame
            // ticker is the wrong place to decide a joiner is caught up.
            //
            // It is also not the blocker. The live client sits at
            // commitment=gen1/frame1/seq1 against target=gen1/frame305/seq2 --
            // it is waiting on 304 frames of authority journal that are not
            // arriving. The trigger belongs where TargetReached actually
            // becomes true, on the frame that reaches it.
        }

        /// <summary>
        /// Ends a join the host answered with a refusal, keeping its reason.
        /// </summary>
        /// <remarks>
        /// A refusal is not a transport failure: the carrier is healthy and the
        /// pump reports Pumped, so before this nothing looked at it and the join
        /// sat in ClientJoining until its admission deadline expired naming no
        /// cause.
        ///
        /// It latches and reports false-to-continue rather than throwing,
        /// unlike the pump fault beside it. A refused join is an answer the host
        /// gave and is fully handled here; this also runs from
        /// SteamManager.Update, whose patch carries no finalizer, so a throw
        /// would leave the mod uncontained and report someone typing the wrong
        /// password as a mod crash.
        /// </remarks>
        private bool TryLatchHostRefusal(AuthenticatedControlBootstrap bootstrap)
        {
            string refusal = bootstrap.ClientHandshake.RefusalReason;
            if (refusal == null) return false;
            ProductionLog.LogError(
                "[client-join] the host refused this join: " + refusal);
            LatchClientHandshakeFault(TransportPumpOutcome.Faulted(
                ClientAdmissionRefusal.IsTransientReason(refusal)
                    ? TransportFaultCause.HostTemporarilyUnavailable
                    : TransportFaultCause.HostRefusedAdmission,
                new InvalidOperationException(refusal)));
            return true;
        }

        private void LatchClientHandshakeFault(TransportPumpOutcome outcome)
        {
            System.Action<TransportPumpOutcome> callback;
            lock (_gate)
            {
                if (_clientHandshakeFault != null)
                    return;
                _clientHandshakeFault = outcome
                    ?? throw new ArgumentNullException(nameof(outcome));
                _pendingClientBootstrap = null;
                callback = _clientTransportFaulted;
            }
            callback?.Invoke(outcome);
        }

        private static InvalidOperationException CreateClientHandshakeFault(
            TransportPumpOutcome outcome)
        {
            string detail =
                "The client handshake transport pump failed closed: "
                + outcome.FaultCause;
            if (outcome.Inner != null)
                detail += ": " + outcome.Inner.Message;
            return new InvalidOperationException(detail, outcome.Inner);
        }

        private void ReleaseUnhandedFreshAttempt(
            AuthenticatedControlBootstrap bootstrap,
            FreshHostGenesisClaimLease genesisClaim,
            bool handedToCoordinator)
        {
            if (handedToCoordinator)
                return;
            try
            {
                if (genesisClaim?.State == FreshHostGenesisClaimState.Pending)
                    genesisClaim.ReleaseUnpublished();
            }
            finally
            {
                _clientPreloads.ReleaseAttempt(bootstrap);
            }
        }

        private static bool IsHostActivation(FreshHostSessionActivation activation)
            => activation != null
                && activation.CanonicalGeneration.Value > 0
                && IsHostIdentity(activation.LocalAuthority)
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

        private static bool IsHostIdentity(TrustedProposalIdentity identity)
            => identity?.SourcePeer != null
                && identity.SourcePeer.Equals(LogicalPeerId.HostSystem)
                && identity.Binding != null
                && !string.IsNullOrWhiteSpace(
                    identity.Binding.AuthenticatedSenderId)
               && identity.Binding.ConnectionGeneration.Value > 0;

        private static string DescribeHostActivation(
            FreshHostSessionActivation activation)
        {
            if (activation == null)
                return "activation=null";
            return string.Concat(
                "native=", DescribeCompletion(activation.NativeCompletion),
                ";host=", DescribeHostCompletion(activation.HostCompletion),
                ";authority=", DescribeHostIdentity(activation.LocalAuthority));
        }

        private static string DescribeCompletion(
            NativeWorldLoadCompletion completion)
            => completion == null
                ? "null"
                : string.Concat(
                    completion.OperationGeneration.Value,
                    "/", completion.Capability.Role,
                    "/", completion.Request.Kind);

        private static string DescribeHostCompletion(
            IHostWorldLoadCompletion completion)
            => completion == null
                ? "null"
                : string.Concat(
                    completion.OperationGeneration.Value,
                    "/", completion.Role);

        private static string DescribeHostIdentity(
            TrustedProposalIdentity identity)
            => identity == null
                ? "null"
                : string.Concat(
                    identity.SourcePeer?.Value ?? "<null>",
                    "/sender=", identity.Binding?.AuthenticatedSenderId ?? "<null>",
                    "/connection=", identity.Binding?.ConnectionGeneration.Value.ToString()
                        ?? "<null>");
    }
}
