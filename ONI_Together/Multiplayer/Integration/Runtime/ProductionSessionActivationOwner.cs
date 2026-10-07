using System;
using System.Collections;
using System.IO;
using Klei;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Integration.Transport.Native.Lan;
using ONI_Together.Multiplayer.Integration.Transport.Steamworks;
using UnityEngine;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal enum SessionAction
    {
        Invalid = 0,
        Host = 1,
        Join = 2,
        Terminate = 3
    }

    internal sealed partial class ProductionSessionActivationOwner
        : ISessionActivationPort,
          IClientSessionActivationObserver,
          IHostWorldLoadCompletionObserver,
          IUnclaimedWorldLoadCompletionObserver,
          IHostSaveLoadPort,
          IHostJoinPointReloadOwner,
          IWorldUnloadSessionResetObserver
    {
        private static readonly int SessionStateCount =
            Enum.GetValues(typeof(SessionState)).Length;
        private static readonly int SessionActionCount =
            Enum.GetValues(typeof(SessionAction)).Length;
        private readonly object _gate = new object();
        private readonly MultiplayerPersistentRoot _root;
        private readonly ProductionSessionLifecycleBridge _sessions;
        private readonly IProductionNativeRuntime _nativeRuntime;
        private readonly WorldLoadLifecycleStateMachine _worldLoadLifecycle;
        private readonly HostWorldReloadFence _hostReloadFence;
        private readonly FreshHostGenesisIdentityAllocator
            _canonicalGenerationAllocator;
        private readonly SnapshotGenerationAllocator _snapshotGenerations;
        private readonly ISnapshotArtifactPort _snapshotArtifacts;
        private readonly INativeWorldLoadPort _worldLoads;
        private readonly SessionStateHandler[,] _handlers;
        private SessionState _state;
        private string _detail;
        private AuthenticatedControlBootstrap _bootstrap;
        private TrustedProposalIdentity _localAuthority;
        private SnapshotArtifact _hostArtifact;
        private GenerationRuntime _runtime;
        private CanonicalEpochGeneration? _hostCanonicalGeneration;
        private HostActivationRequest _pendingHostSaveLoad;
        private SaveArtifactIdentity _selectedHostArtifact;
        private SessionTransportKind? _transport;
        /// <summary>
        /// Whether the running session's lobby password is non-empty. Written
        /// by both session entry points before anything can be admitted, so it
        /// always describes the session that is running rather than one that
        /// has ended.
        /// </summary>
        private bool? _lobbyPasswordRequired;

        /// <summary>
        /// Why the most recent attempt ended unsuccessfully, kept until the
        /// next attempt begins or the session is deliberately stopped.
        /// </summary>
        private string _lastAttemptFailure;
        private bool _terminating;
        private Exception _lastTeardownFailure;
        private long _admissionDeadlineStamp;
        private TimeSpan _joinDeadlineBudget = AdmissionDeadline;
        private string _joinDeadlineLeg = AdmissionLeg;

        /// <summary>
        /// A root session reset an unsuccessful attempt owes, to be run once
        /// this owner's lock is released.
        /// </summary>
        /// <remarks>
        /// The root takes its session gate first and this owner's second, so
        /// resetting it from inside the owner's lock would invert that order.
        /// <see cref="TryTerminate"/> states the same rule for the path where a
        /// player ends a session deliberately; this is the same debt owed by
        /// the path where the host refuses one.
        /// </remarks>
        private bool _owedRootSessionReset;

        /// <summary>
        /// The host's half of what the joiner already had.
        /// </summary>
        /// <remarks>
        /// Built here rather than injected: it is a stateless adapter over the
        /// speed-control singleton, and the owner already reaches for Klei's
        /// statics directly on this path.
        /// </remarks>
        private readonly ILocalWorldResumePort _localWorldResume =
            new ProductionLocalWorldResumePort();

        /// <summary>
        /// Built here for the same reason as the resume port: it is stateless
        /// and only reaches for the prefab catalogue.
        /// </summary>
        private readonly INativeRestoreIdentityPrefabPort _restoreIdentities =
            new NativeRestoreIdentityPrefabPort();

        /// <summary>
        /// Injected, unlike the two above, because it owns process state: the
        /// entity lifecycle registry a host must not inherit.
        /// </summary>
        private readonly IHostLifecycleRegistryOriginPort _lifecycleOrigin;

        /// <summary>
        /// The host's own half of a canonical join point.
        /// </summary>
        private readonly ProductionHostJoinPointReload _joinPointReload;

        /// <summary>
        /// How long a joiner waits for the host's admission before giving up.
        /// </summary>
        /// <remarks>
        /// The admission leg -- hello sent to admission installed -- which is
        /// sub-second on a healthy LAN. A host that refuses a hello only writes
        /// its reason to its own log and sends the joiner nothing, so without
        /// this the joiner sits in ClientJoining forever with no error to show
        /// the player.
        /// </remarks>
        private static readonly TimeSpan AdmissionDeadline =
            TimeSpan.FromSeconds(30);

        /// <summary>
        /// How long an admitted joiner waits for the world it was promised.
        /// </summary>
        /// <remarks>
        /// This leg used to have no deadline at all, and that is the whole of
        /// the second defect a two-machine Steam run produced. The joiner was
        /// admitted, the admission installed, the stamp was cleared -- and the
        /// snapshot never arrived. The host, meanwhile, holds every tick for an
        /// admitted peer that is not yet live, so a joiner with no clock froze
        /// the host's world for as long as anyone was willing to watch: four
        /// minutes of zero ticks per second, ended only by a person killing the
        /// client. Nothing in either process was going to notice.
        ///
        /// This is the same stamp and the same poll, on a second leg, rather
        /// than a second timeout beside the first: one clock, re-armed when the
        /// thing it is measuring changes.
        ///
        /// Steam snapshot delivery can make progress yet take longer than the
        /// former ninety-second limit: a live join received 8 of 22 fragments
        /// before that limit ended it. Give the transfer eight minutes, below
        /// the host's twelve-minute joining-peer hold budget, so a slow relay
        /// can complete while a genuinely stalled join still ends on its own.
        /// </remarks>
        private static readonly TimeSpan ClientMaterialDeadline =
            TimeSpan.FromMinutes(8);

        private const string AdmissionLeg = "admission";
        private const string ClientMaterialLeg = "material";

        public ProductionSessionActivationOwner(
            MultiplayerPersistentRoot root,
            ProductionSessionLifecycleBridge sessions,
            IProductionNativeRuntime nativeRuntime,
            WorldLoadLifecycleStateMachine worldLoadLifecycle,
            HostWorldReloadFence hostReloadFence,
            FreshHostGenesisIdentityAllocator canonicalGenerationAllocator,
            SnapshotGenerationAllocator snapshotGenerations,
            ProductionWorldLoadCompletionRouter worldLoads,
            ISnapshotArtifactPort snapshotArtifacts,
            INativeWorldLoadPort nativeWorldLoads,
            IHostLifecycleRegistryOriginPort lifecycleOrigin,
            LifecycleRegistry lifecycles)
        {
            _recoveryLifecycles = lifecycles
                ?? throw new ArgumentNullException(nameof(lifecycles));
            _lifecycleOrigin = lifecycleOrigin
                ?? throw new ArgumentNullException(nameof(lifecycleOrigin));
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
            _nativeRuntime = nativeRuntime
                ?? throw new ArgumentNullException(nameof(nativeRuntime));
            _worldLoadLifecycle = worldLoadLifecycle
                ?? throw new ArgumentNullException(nameof(worldLoadLifecycle));
            _hostReloadFence = hostReloadFence
                ?? throw new ArgumentNullException(nameof(hostReloadFence));
            _canonicalGenerationAllocator = canonicalGenerationAllocator
                ?? throw new ArgumentNullException(nameof(canonicalGenerationAllocator));
            _snapshotGenerations = snapshotGenerations
                ?? throw new ArgumentNullException(nameof(snapshotGenerations));
            if (worldLoads == null) throw new ArgumentNullException(nameof(worldLoads));
            _snapshotArtifacts = snapshotArtifacts
                ?? throw new ArgumentNullException(nameof(snapshotArtifacts));
            _worldLoads = nativeWorldLoads
                ?? throw new ArgumentNullException(nameof(nativeWorldLoads));
            _joinPointReload = new ProductionHostJoinPointReload(
                lifecycles ?? throw new ArgumentNullException(nameof(lifecycles)),
                lifecycleOrigin,
                _worldLoads,
                _hostReloadFence,
                _localWorldResume,
                _nativeRuntime.NativeSimulationState);
            SessionRecovery.BindActions(RetryRecovery, ExitRecoveryRoom);
            _handlers = CreateStateHandlerTable(this);
            _state = SessionState.Idle;
            worldLoads.BindHostObserver(this);
            worldLoads.BindUnclaimedWorldObserver(this);
            _sessions.BindHostActivationCommitted(new System.Action(CommitHostActivation));
            _sessions.BindClientAdmissionInstalled(HandleClientAdmissionInstalled);
            _sessions.BindClientTransportFaulted(
                outcome => ((IClientSessionActivationObserver)this)
                    .OnClientTransportFault(outcome));
        }

        bool IHostSaveLoadPort.IsHostSaveLoadPending
        {
            get { lock (_gate) return _pendingHostSaveLoad != null; }
        }

        SessionActivationOutcome IHostSaveLoadPort.TryLoadHostSave(
            string artifactId,
            HostActivationRequest request)
        {
            SessionActivationOutcome outcome =
                TryLoadHostSave(artifactId, request);
            DrainOwedRootSessionReset();
            return outcome;
        }

        public SessionActivationOutcome TryBeginHost(
            HostActivationRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            SessionActivationOutcome outcome;
            lock (_gate)
            {
                outcome = _state == SessionState.Idle
                    && !TryReadHostPrecondition(out string detail)
                        ? Rejected(detail)
                        : DispatchHost(request);
            }
            DrainOwedRootSessionReset();
            return outcome;
        }

        public SessionActivationOutcome TryBeginClient(
            ClientActivationRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            SessionActivationOutcome outcome;
            lock (_gate)
            {
                if (_state == SessionState.Idle)
                {
                    SessionRecovery.Clear();
                    _recoveryClientRequest = request;
                }
                outcome = DispatchClient(request);
            }
            DrainOwedRootSessionReset();
            return outcome;
        }

        private SessionActivationOutcome TryLoadHostSave(
            string artifactId,
            HostActivationRequest request)
        {
            if (string.IsNullOrWhiteSpace(artifactId))
                throw new ArgumentException(
                    "Save artifact id is required.", nameof(artifactId));
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            lock (_gate)
            {
                if (_state != SessionState.Idle)
                    return Rejected("host save loading is not accepted in this state");
                if (_pendingHostSaveLoad != null)
                    return Rejected("another host save is already loading");
                if (!_nativeRuntime.SaveArtifactCatalog.TryResolve(
                        artifactId, out SaveArtifactIdentity artifact))
                    return Rejected("save artifact is unavailable");

                _selectedHostArtifact = artifact;
                SessionActivationOutcome outcome = DispatchHost(request);
                if (outcome.Code == SessionActivationOutcomeCode.Rejected)
                    _selectedHostArtifact = null;
                return outcome;
            }
            // No DrainOwedRootSessionReset here: this method holds the gate
            // across its whole body, and every caller reaches it through
            // IHostSaveLoadPort.TryLoadHostSave, which drains outside it.
        }

        public SessionActivationOutcome TryTerminate()
        {
            if (SessionRecovery.IsHoldingWorld)
                GameBridge.Native.Harmony.NativeHarmonyBootstrap.StopLoadedWorldAfterTerminalFailure(
                    new InvalidOperationException("Recovery was stopped before world validation completed."));
            SessionRecovery.Clear();
            _recoveryClientRequest = null;
            _recoveryCheckpoint = null;
            _recoveryCheckpoints = Array.Empty<ONI_Together.Multiplayer.Common.Persistence.CanonicalSnapshot>();
            _hostRecoveryDeterministic = null;
            SessionActivationOutcome outcome;
            lock (_gate)
                outcome = DispatchTerminate();
            // Stopping a session does not unload its world, so nothing else
            // hands the root's session-scoped state back: the world-load gate
            // still held the finished load, and the next host was refused with
            // "a world-load operation must be reset to Idle before another can
            // begin". Reset it here, outside the owner's lock -- the root
            // takes its session gate first and the owner's second, and taking
            // them the other way round would invert that order.
            if (outcome?.Code == SessionActivationOutcomeCode.Terminated)
                _root.ResetSession();
            return outcome;
        }

        /// <inheritdoc />
        public void NoteAttemptStarting()
        {
            _root.ClearTransportFault();
            lock (_gate)
                _lastAttemptFailure = null;
        }

        public SessionActivationStatus Read()
        {
            lock (_gate)
                return new SessionActivationStatus(
                    _state,
                    _transport,
                    _detail,
                    _lobbyPasswordRequired,
                    _lastAttemptFailure);
        }

        void IHostWorldLoadCompletionObserver.OnHostWorldSpawned(
            NativeWorldLoadCompletion completion)
            => OnHostWorldSpawned(completion);

        void IUnclaimedWorldLoadCompletionObserver.OnUnclaimedWorldSpawned()
            => OnUnclaimedWorldSpawned();

        void IWorldUnloadSessionResetObserver.ResetAfterWorldUnload()
        {
            lock (_gate)
                Handler(SessionAction.Invalid).HandleReset();
        }

        private void ResetAfterWorldUnloadCore()
        {
            if (_state == SessionState.Idle)
                return;
            // A termination already in flight unloads the world itself and
            // finishes this reset on its way out. Reentering here would tear
            // down a teardown: the transport is still being unbound, so the
            // check below would throw, and that throw became the teardown's
            // primary failure -- which is how a stopped session used to end up
            // still bound, with the panel reading it back as "Connecting".
            if (_terminating)
                return;
            // Leaving the colony ends the session that was running inside it.
            // This used to throw instead, which left a live session with no
            // world under it and no accepted action that could clear it.
            if (_state != SessionState.Terminated)
            {
                DispatchTerminate();
                return;
            }
            if (_bootstrap?.TransportLifecycle.IsBound == true)
                throw new InvalidOperationException(
                    "World unload found a live session transport.");
            ClearSessionBindings("world unloaded; session activation reset");
        }

        /// <summary>
        /// Hands back everything one session owned and returns the owner to
        /// Idle, which is the only state that accepts a new host or join.
        /// </summary>
        private void ClearSessionBindings(string detail)
        {
            ClearSharedClientReloadView();
            _bootstrap = null;
            _localAuthority = null;
            _hostArtifact = null;
            _runtime = null;
            _pendingHostSaveLoad = null;
            _selectedHostArtifact = null;
            _transport = null;
            _lobbyPasswordRequired = null;
            _admissionDeadlineStamp = 0;
            _joinDeadlineLeg = AdmissionLeg;
            _joinDeadlineBudget = AdmissionDeadline;
            ReleaseUnallocatedHostGeneration();
            string reloadFailure = _hostReloadFence.ResetAfterTeardown();
            if (reloadFailure.Length != 0)
                ProductionLog.LogWarning(
                    "The host world-load fence did not return to Idle: "
                    + reloadFailure);
            SetState(SessionState.Idle, detail);
        }

        private SessionActivationOutcome DispatchHost(
            HostActivationRequest request)
        {
            SessionStateHandler handler = Handler(SessionAction.Host);
            return handler == null
                ? Rejected("host is not accepted in the current session state")
                : handler.HandleHost(request);
        }

        private SessionActivationOutcome DispatchClient(
            ClientActivationRequest request)
        {
            SessionStateHandler handler = Handler(SessionAction.Join);
            return handler == null
                ? Rejected("join is not accepted in the current session state")
                : handler.HandleClient(request);
        }

        private SessionActivationOutcome DispatchTerminate()
        {
            SessionStateHandler handler = Handler(SessionAction.Terminate);
            return handler == null
                ? Rejected("terminate is not accepted in the current session state")
                : handler.HandleTerminate();
        }

        private SessionStateHandler Handler(SessionAction action)
        {
            int state = (int)_state;
            int actionIndex = (int)action;
            return state >= _handlers.GetLowerBound(0)
                && state < _handlers.GetLength(0)
                && actionIndex >= _handlers.GetLowerBound(1)
                && actionIndex < _handlers.GetLength(1)
                ? _handlers[state, actionIndex]
                : null;
        }

        private SessionActivationOutcome HandleHost(
            HostActivationRequest request)
        {
            _lastHostRecoveryRequest = request;
            _hostRecoveryRestore = null;
            _hostRecoverySnapshot = null;
            _root.ClearTransportFault();
            // A new attempt supersedes the last one's verdict.
            _lastAttemptFailure = null;
            _transport = request.Transport;
            _lobbyPasswordRequired = request.LobbyPassword.IsRequired;
            SetState(SessionState.HostArming, "host transport and reload are arming");
            try
            {
                CanonicalEpochGeneration canonicalGeneration =
                    _canonicalGenerationAllocator.ReserveCanonicalGeneration();
                _hostCanonicalGeneration = canonicalGeneration;
                _bootstrap = _sessions.PrepareAuthenticatedBootstrap();
                // Before the transport starts, so no hello can arrive at a
                // generation whose admission has nothing to compare against.
                _bootstrap.ArmLobbyPassword(request.LobbyPassword);
                NativeTransportActivationResult transport =
                    _bootstrap.TryActivateHost(
                        CreateHostTransportConfiguration(
                            request, canonicalGeneration));
                if (transport != NativeTransportActivationResult.Started)
                    return FailHost("host transport did not start: " + transport);
                _localAuthority = CaptureLocalHostAuthority(_bootstrap);
                if (_selectedHostArtifact != null)
                {
                    SaveLoader.SetActiveSaveFilePath(
                        _selectedHostArtifact.SourcePath);
                    _hostArtifact = CreateHostSourceArtifact(
                        _selectedHostArtifact, canonicalGeneration);
                    _selectedHostArtifact = null;
                }
                else
                {
                    ProductionLog.Debug("[host] snapshot capture starting.");
                    _hostArtifact = _snapshotArtifacts.Capture(
                        new SnapshotCaptureRequest(
                            BuildArtifactId(request), canonicalGeneration));
                    ProductionLog.Debug("[host] snapshot capture completed length="
                        + _hostArtifact.Length);
                }
                SnapshotGeneration snapshotGeneration = _snapshotGenerations.Next();
                WorldLoadTransitionResult begun = _hostReloadFence.Begin(snapshotGeneration);
                if (!begun.Succeeded)
                    return FailHost(begun.Failure);
                var nativeRequest = new NativeWorldLoadRequest(
                    _hostReloadFence.Capability,
                    NativeWorldLoadKind.SnapshotArtifact,
                    _hostArtifact.Identity);
                SetState(SessionState.HostLoading,
                    "host snapshot artifact is loading");
                // Before the load, because the load is what would otherwise
                // throw the ids away: the base game only fills components the
                // prefab already has, and a host has no snapshot telling it
                // which prefabs those are. Without this, every entity a past
                // session created comes back anonymous and the allocator hands
                // its number out again.
                // Together these two make the registry a description of the
                // world this host is about to open, and only of that world: the
                // release drops whatever a previous session in this process
                // left behind, and the carry is what lets the load hand the
                // colony's own ids back into the empty registry.
                _lifecycleOrigin.ResetBeforeHostWorldLoad();
                _restoreIdentities.CarryEveryIdentityThroughNativeLoad();
                ProductionLog.Debug("[host] native snapshot load starting.");
                NativeWorldLoadResult loaded = _worldLoads.Load(
                    nativeRequest,
                    new ExactSnapshotArtifactReader(_hostArtifact));
                ProductionLog.Debug("[host] native snapshot load returned success="
                    + loaded.Succeeded);
                return loaded.Succeeded
                    ? Awaiting(SessionActivationOutcomeCode.AwaitingNativeSpawn,
                        "host snapshot load is awaiting Game.OnSpawn")
                    : FailHost(loaded.FailureDetail);
            }
            catch (Exception error)
            {
                ProductionLog.LogError("Host activation failed: " + error);
                return FailHost(error.Message);
            }
        }

        private SessionActivationOutcome HandleClient(
            ClientActivationRequest request)
        {
            _root.ClearTransportFault();
            _lastAttemptFailure = null;
            _transport = request.Transport;
            _lobbyPasswordRequired = request.LobbyPassword.IsRequired;
            SetState(SessionState.ClientJoining,
                "client transport is connecting and awaiting host admission");
            ArmAdmissionDeadline();
            try
            {
                _bootstrap = _sessions.PrepareClientBootstrap();
                // A joiner never admits anyone, but its generation is assembled
                // from the same ports the host's is, so it states its own
                // password here for the same reason the host does.
                _bootstrap.ArmLobbyPassword(request.LobbyPassword);
                NativeTransportActivationResult transport =
                    _bootstrap.TryActivateClient(
                        new ClientSessionActivationRequest(
                            CreateClientTransportConfiguration(request),
                            _sessions.CreateClientHello(request.LobbyPassword)));
                if (transport != NativeTransportActivationResult.Started)
                    return FailSession("client transport did not start: " + transport);
                return Awaiting(
                    SessionActivationOutcomeCode.AwaitingClientMaterial,
                    "client hello is awaiting authenticated host admission");
            }
            catch (Exception error)
            {
                return FailSession(error.Message);
            }
        }

        private void HandleClientAdmissionInstalled(
            TrustedProposalIdentity authority)
        {
            string failure = null;
            lock (_gate)
            {
                if (_state != SessionState.ClientJoining)
                    return;
                // The admission landed. The transfer that follows gets the next
                // leg of the same deadline; clearing the stamp here is what left
                // the host holding its ticks for a joiner that would never arm.
                ArmClientMaterialDeadline();
                _localAuthority = authority
                    ?? throw new InvalidOperationException(
                        "Client admission callback returned no authority identity.");
                RuntimeSessionActivationResult result;
                try
                {
                    result = _sessions.TryActivateClient(_localAuthority);
                }
                catch (InvalidDataException error)
                {
                    // The authenticated snapshot may still have an unsupported
                    // or malformed native layout. Retrying those same bytes
                    // every frame cannot repair them; end this attempt through
                    // the existing refusal/cleanup path and retain the cause.
                    failure = "client snapshot is invalid: " + error.Message;
                    result = RuntimeSessionActivationResult.Rejected;
                }
                if (result == RuntimeSessionActivationResult.AwaitingClientMaterial)
                {
                    _detail = "host admission installed; client snapshot material is pending";
                    return;
                }
                if (result != RuntimeSessionActivationResult.Applied)
                {
                    failure = failure ?? "client activation rejected: " + result;
                }
                else
                {
                    _runtime = _sessions.ActiveRuntime;
                    SetState(SessionState.ClientLoading,
                        "client snapshot load is awaiting ReadyCommitted");
                }
            }
            // Resetting the root may enter this owner again. Both teardown and
            // its owed root reset must run after releasing the owner gate.
            if (failure != null)
            {
                ProductionLog.LogWarning("[client-activation] " + failure);
                FailSession(failure);
            }
            DrainOwedRootSessionReset();
            if (failure != null)
                SessionLoadingProgress.SetStage(SessionLoadingStage.Failed);
        }

        void IClientSessionActivationObserver.OnClientReadyCommitted()
        {
            lock (_gate)
            {
                if (_state != SessionState.ClientLoading)
                    throw new InvalidOperationException(
                        "Client ReadyCommitted arrived outside ClientLoading.");
                // The world is up, so the loop slot may finally leave Loading
                // and let the driver take canonical plans from the host.
                _sessions.PromoteClientLoaded();
                ProductionLog.Log(
                    "[client-activation] world load committed; the generation"
                    + " loop slot is promoted and the session is live.");
                SetState(SessionState.ClientLive, "client session is live");
            }
        }

        void IClientSessionActivationObserver.OnClientTransportFault(
            TransportPumpOutcome outcome)
        {
            if (outcome == null)
                throw new ArgumentNullException(nameof(outcome));
            if (RequestTransportRecovery(outcome)) return;
            lock (_gate)
            {
                // The transport pump is shared by both roles, so a fault has to
                // terminate whichever session is live. Leaving a host activation
                // running here used to make the follow-up world-unload reset throw
                // out of Game.SimEveryTick and strand the generation slot.
                if (_state == SessionState.Idle || _state == SessionState.Terminated)
                    return;
                SessionState failedFrom = _state;
                string detail = "transport fault: " + outcome.FaultCause;
                if (outcome.Inner != null)
                    detail += ": " + outcome.Inner.Message;
                TerminateFailedAttempt(ref detail);
                SetState(SessionState.Terminated, detail);
                _lastAttemptFailure = detail;
                SettleUnsuccessfulAttempt(failedFrom, detail);
            }
            DrainOwedRootSessionReset();
        }

        /// <summary>
        /// Stops the session and hands the owner back to Idle, whether or not
        /// the teardown itself was clean.
        /// </summary>
        /// <remarks>
        /// Tearing a session down unloads its world, and the unload calls
        /// straight back into <see cref="ResetAfterWorldUnloadCore"/>. That
        /// reentry is why terminate owns the reset now rather than leaving it
        /// to the unload: the two used to race, the reset threw on a session
        /// that terminate had not finished stopping, and the throw aborted the
        /// teardown step that unbinds the authority generation. What was left
        /// was a session with no world, a published generation that could not
        /// be released, and a Terminated state that accepts neither host nor
        /// join -- the multiplayer entry was dead until the game restarted.
        /// </remarks>
        private SessionActivationOutcome HandleTerminate()
        {
            // Stopping deliberately is not a failure, whatever preceded it.
            _lastAttemptFailure = null;
            _lastTeardownFailure = null;
            _terminating = true;
            try
            {
                AbandonHostRecoveryLoad();
            _sharedHostReloadIdentity = null;
                if (_runtime != null || _sessions.ActiveRuntime != null)
                    _sessions.TerminateSession();
                else if (_bootstrap != null)
                {
                    // Through the preload source, not straight at the
                    // bootstrap: the source caches the incarnation it built and
                    // hands the same one to the next join, so ending it without
                    // giving it back leaves that join holding a Terminal
                    // bootstrap it cannot start a handshake on.
                    _sessions.ReleaseClientAttempt(_bootstrap);
                }
                SetState(SessionState.Terminated, "session terminated");
            }
            catch (Exception error)
            {
                _lastTeardownFailure = error;
                SetState(SessionState.Terminated,
                    "session termination failed closed: " + error.Message);
            }
            finally
            {
                _terminating = false;
            }
            string detail = _detail;
            ClearSessionBindings(detail);
            return new SessionActivationOutcome(
                SessionActivationOutcomeCode.Terminated,
                SessionState.Terminated, detail);
        }

        private void OnHostWorldSpawned(NativeWorldLoadCompletion completion)
        {
            // Discriminated on the session's own state, deliberately not on the
            // lifecycle role. HostCanonicalReload is the genesis role -- it is
            // what arms the genesis pump five lines down -- so a completion
            // diverted away from this method on the strength of its role would
            // leave nothing armed and the host in HostLoading for good, which
            // is the exact stall this project has already paid for twice. What
            // actually differs mid-session is that the session is already live,
            // and that is what the guard below has always tested.
            if (completion != null
                && completion.Request.Purpose == NativeWorldLoadPurpose.JoinPoint)
            {
                OnHostWorldReloadedAtJoinPoint(completion);
                return;
            }
            lock (_gate)
            {
                if (_state != SessionState.HostLoading)
                    throw new InvalidOperationException(
                        "Host world spawn arrived outside HostLoading, in "
                        + _state + ".");
                if (completion == null
                    || completion.Capability.Role
                        != WorldLoadLifecycleRole.HostCanonicalReload
                    || !_hostReloadFence.Capability.Equals(completion.Capability))
                {
                    SetState(SessionState.Terminated,
                        "host spawn completion did not match the exact reload fence");
                    throw new InvalidOperationException(_detail);
                }
                RequireApplied(_hostReloadFence.MarkWorldLoaded(), "mark world loaded");
                RequireApplied(_hostReloadFence.BeginContinuation(),
                    "begin host continuation");
                RequireApplied(_hostReloadFence.AdvanceToReloadQuorum(),
                    "advance host reload quorum");
                RequireApplied(_hostReloadFence.AdvanceToTailReplay(),
                    "advance host tail replay");
                IHostWorldLoadCompletion hostCompletion =
                    _hostReloadFence.CompleteCanonicalReload();
                CanonicalEpochGeneration generation = _hostCanonicalGeneration
                    ?? throw new InvalidOperationException(
                        "Host spawn has no reserved canonical generation.");
                RestoreHostCheckpointAfterSpawn(completion);
                // Seal the canonical layout here, from the settled just-loaded
                // graph, rather than letting the genesis pump seal it later.
                // A joiner compares its own just-loaded graph against this one,
                // and by the genesis tick the host's world has already run --
                // creatures have entered and left states and taken their
                // transient state machines with them. SealFresh caches, so the
                // genesis pump's call returns this same manifest.
                _sessions.PrepareFreshHostLayout(generation);
                _sessions.PrepareFreshHostActivation(
                    new FreshHostSessionActivation(
                        generation,
                        completion, hostCompletion, _localAuthority));
                _detail = "host spawn is armed for the post-native-tick genesis pump";
            }
            // Outside the gate, and after the arming it feeds: the genesis pump
            // only seals on a SimEveryTick that carries a real delta, and ONI
            // ends every world spawn paused. A host that loads its world from
            // the session -- which is every host after the first one in a
            // process -- otherwise stays armed at "still paused" for good, with
            // nobody to press play. The joiner already resumes itself this way.
            _localWorldResume.ResumeAfterWorldLoad();
        }

        /// <summary>
        /// Reloads the host's own world at a join point the control plane has
        /// already armed.
        /// </summary>
        /// <remarks>
        /// The generation's deterministic state port is read here rather than
        /// injected because it belongs to the running generation and there is
        /// no running generation until a session is live -- which is exactly
        /// the precondition a join point has.
        /// </remarks>
        public string BeginHostJoinPointReload(SealedCanonicalArtifact artifact)
        {
            if (artifact == null) throw new ArgumentNullException(nameof(artifact));
            GenerationRuntime runtime;
            lock (_gate)
            {
                if (_state != SessionState.HostLive)
                    return "the session is " + _state + " rather than HostLive";
                runtime = _runtime;
            }
            if (runtime == null)
                return "the live host session holds no generation runtime";
            if (runtime.Simulation.CanonicalGeneration
                != artifact.PrefixAnchor.CanonicalGeneration)
                return "the artifact belongs to canonical generation "
                    + artifact.PrefixAnchor.CanonicalGeneration
                    + " and this host is running "
                    + runtime.Simulation.CanonicalGeneration;
            return _joinPointReload.TryBegin(
                artifact.Snapshot,
                artifact.SnapshotGeneration,
                runtime.Simulation.DeterministicState);
        }

        /// <summary>
        /// The host's world came back from a mid-session join-point reload.
        /// </summary>
        /// <remarks>
        /// Everything the genesis path does after a spawn is wrong here and is
        /// deliberately not done: no canonical generation is minted, no layout
        /// is sealed, no fresh-host activation is prepared and nothing is armed
        /// for the genesis pump. A completion that reached TryActivateFreshHost
        /// mid-session would silently restart the session as generation N+1
        /// with a new journal and new leases, which is why the purpose is read
        /// before the lock rather than inside the genesis branch.
        ///
        /// The assertion is on the way in: the session must already be live and
        /// on a canonical generation. A join point taken by a session that is
        /// not running is not a recoverable state, and a terminated session
        /// that names the mismatch beats a silent generation bump.
        /// </remarks>
        private void OnHostWorldReloadedAtJoinPoint(
            NativeWorldLoadCompletion completion)
        {
            lock (_gate)
            {
                if (_state != SessionState.HostLive
                    || !_hostCanonicalGeneration.HasValue)
                {
                    string detail =
                        "a join-point world reload completed in session state "
                        + _state + " with canonical generation "
                        + (_hostCanonicalGeneration.HasValue
                            ? _hostCanonicalGeneration.Value.ToString()
                            : "none")
                        + ", which is not a live host session";
                    ProductionLog.LogError("[join-point] " + detail);
                    _joinPointReload.AbandonInFlight(detail);
                    SetState(SessionState.Terminated, detail);
                    return;
                }
            }
            // Outside the gate, for the same reason ResumeAfterWorldLoad is:
            // the reload's completion path ends by pressing play, and the root
            // takes its session gate before this owner's.
            RoomReloadIdentity sharedOperation = _sharedHostReloadIdentity;
            string failure = _joinPointReload.CompleteAfterWorldSpawned(completion);
            if (ReferenceEquals(_sharedHostReloadIdentity, sharedOperation)) _sharedHostReloadIdentity = null;
            if (_root.NoteSharedHostReloadCompleted(sharedOperation, failure)) return;
            if (failure.Length == 0)
            {
                _root.CloseHostJoinPointReloadQuorum();
                return;
            }
            // Deliberately SetState and not TryTerminate. Terminated is a
            // world-scoped absorbing state here: RecoverToIdleAfterFailedAttempt
            // refuses to owe a root reset from any state that HoldsTheWorld, and
            // HostLive is one, so the reset that returns this owner to Idle is
            // the world unload. Tearing the session down from inside a world the
            // player is still standing in would be a different decision than the
            // one this path is making.
            //
            // The cost is stated rather than hidden: the host's transport stays
            // open, so every connected peer keeps a live socket and simply stops
            // receiving frames. There is no wire message for "the host is going
            // and here is why" -- SessionControlDiscriminant has no such value --
            // and no client-side liveness deadline either:
            // ReadMillisecondsSinceAuthorityFrame is advisory, feeding the status
            // read and the on-screen lag indicator and nothing that ends a
            // session. A peer therefore stays ClientLive until its player quits.
            // Adding the message would mean a new discriminant and a protocol
            // schema bump, sent from a path that has just proven this process's
            // own deterministic state inconsistent, immediately after a scene
            // swap where only the bare transport pump runs. That is not a cheap
            // notice; it is a new egress path on the least trustworthy frame of
            // the session. So the peers are named in the log instead, and
            // whoever reads two logs after a rig run is told to expect the other
            // one to end in silence rather than in a reason.
            ProductionLog.LogError(
                "[join-point] the host's join-point reload did not complete: "
                + failure
                + ". This session is terminated but its transport stays open,"
                + " so every connected peer keeps a live socket, stops"
                + " receiving frames and is never told why -- there is no"
                + " control message for it. Expect the peer's log to end in"
                + " silence at this tick, not in a failure of its own.");
            lock (_gate)
                SetState(
                    SessionState.Terminated,
                    "the host's join-point reload did not complete: " + failure);
        }

        private void OnUnclaimedWorldSpawned()
        {
            ProductionLog.Debug("[host] unclaimed world spawn entered.");
            HostActivationRequest request;
            lock (_gate)
            {
                _root.WorldLoadDispatchGate.MarkWorldAvailable();
                request = _pendingHostSaveLoad;
                _pendingHostSaveLoad = null;
                if (request == null || _state != SessionState.Idle)
                    return;
            }
            Game game = Game.Instance;
            if (game == null)
            {
                ProductionLog.LogError(
                    "Host activation scheduler is unavailable: no Game instance.");
                lock (_gate)
                    SetState(SessionState.Terminated,
                        "host activation scheduler is unavailable");
                return;
            }
            game.StartCoroutine(BeginPendingHostAfterUnclaimedLoadNextFrame(request));
            ProductionLog.Debug("[host] unclaimed world spawn scheduled next frame.");
        }

        private IEnumerator BeginPendingHostAfterUnclaimedLoadNextFrame(
            HostActivationRequest request)
        {
            ProductionLog.Debug("[host] deferred host activation entered.");
            yield return null;
            ProductionLog.Debug("[host] deferred host activation resumed.");
            BeginPendingHostAfterUnclaimedLoad(request);
        }

        private void BeginPendingHostAfterUnclaimedLoad(
            HostActivationRequest request)
        {
            // The gate is taken to read the state and released before
            // TryBeginHost, which takes it again itself. Holding it across the
            // call made the owner's lock reentrant over a path that may end by
            // resetting the root, which is the lock order TryTerminate forbids.
            lock (_gate)
            {
                if (_state != SessionState.Idle)
                {
                    ProductionLog.Debug(
                        "[host] deferred host activation skipped non-Idle state="
                        + _state);
                    return;
                }
            }
            ProductionLog.Debug("[host] deferred host activation beginning.");
            SessionActivationOutcome outcome = TryBeginHost(request);
            if (outcome.Code != SessionActivationOutcomeCode.Rejected) return;
            ProductionLog.LogWarning(
                "Deferred host activation was rejected: " + outcome.Detail);
            lock (_gate) _detail = outcome.Detail;
        }

        private void CommitHostActivation()
        {
            lock (_gate)
            {
                if (_state != SessionState.HostLoading)
                    throw new InvalidOperationException(
                        "Host activation completed outside HostLoading.");
                _runtime = _sessions.ActiveRuntime
                    ?? throw new InvalidOperationException(
                        "Host activation produced no generation runtime.");
                if (!_root.TryCommitHostWorldActivation())
                    throw new InvalidOperationException(
                        "Host world activation did not commit the exact root generation.");
                SetState(SessionState.HostLive, "host session is live");
                if (_transport == SessionTransportKind.Steam)
                    SteamLobby.MarkHostWorldReady();
            }
        }

        private SessionActivationOutcome FailHost(string detail)
        {
            SessionState failedFrom = _state;
            TerminateFailedAttempt(ref detail);
            SetState(SessionState.Terminated, "host activation rejected: " + detail);
            _lastAttemptFailure = _detail;
            string reported = _detail;
            SettleUnsuccessfulAttempt(failedFrom, reported);
            return Terminal(reported);
        }

        private SessionActivationOutcome FailSession(string detail)
        {
            if (SessionRecovery.IsHoldingWorld)
            {
                _root.WorldLoadDispatchGate.FailClosed();
                SessionRecovery.Pause(detail);
                _lastAttemptFailure = detail;
                return Terminal(detail);
            }
            SessionState failedFrom = _state;
            TerminateFailedAttempt(ref detail);
            SetState(SessionState.Terminated, detail);
            _lastAttemptFailure = detail;
            SettleUnsuccessfulAttempt(failedFrom, detail);
            return Terminal(detail);
        }

        /// <summary>
        /// Whether a session in this state has already asked the game to
        /// replace the world, and so owns a world unload that will drive its
        /// reset.
        /// </summary>
        private static bool HoldsTheWorld(SessionState state)
            => state is SessionState.HostLoading
                or SessionState.HostLive
                or SessionState.ClientLoading
                or SessionState.ClientLive;

        /// <summary>
        /// Hands the owner back to Idle after an attempt that failed before it
        /// took the world, keeping the failure as the state's detail.
        /// </summary>
        /// <remarks>
        /// Terminated is a world-scoped absorbing state, not a process-scoped
        /// one: the reset that returns it to Idle is driven by the world
        /// unload. A join the host refuses during its handshake -- a wrong
        /// lobby password is the ordinary case -- never loads a world, so that
        /// trigger can never fire for it. The owner therefore parked in
        /// Terminated, where the table rejects host and join alike and only a
        /// redundant terminate clears it, and the session query kept reporting
        /// the joiner's own attempted password through lobbyPasswordRequired as
        /// though a session were running.
        ///
        /// This is not "give the Terminated row a Join handler". A failure that
        /// did take the world still stays Terminated until that world unloads,
        /// so a session that died under a live colony remains fail-closed and
        /// still distinguishable from an attempt that never started one. What
        /// this supplies is the missing trigger for the single case the chosen
        /// trigger cannot reach.
        /// </remarks>
        private void SettleUnsuccessfulAttempt(
            SessionState failedFrom, string detail)
        {
            // A termination already in flight owns the reset and runs it on the
            // way out; reentering here would tear down a teardown.
            if (_terminating || HoldsTheWorld(failedFrom)) return;
            ClearSessionBindings(detail);
            _owedRootSessionReset = true;
        }

        /// <summary>
        /// Runs the root session reset an unsuccessful attempt owes, outside
        /// this owner's lock.
        /// </summary>
        private void DrainOwedRootSessionReset()
        {
            lock (_gate)
            {
                if (!_owedRootSessionReset) return;
                _owedRootSessionReset = false;
            }
            _root.ResetSession();
        }

        private void ArmAdmissionDeadline()
        {
            _joinDeadlineLeg = AdmissionLeg;
            _joinDeadlineBudget = AdmissionDeadline;
            _admissionDeadlineStamp = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        /// <summary>
        /// Moves the one join deadline onto the leg that follows admission.
        /// </summary>
        /// <remarks>
        /// The caller re-enters every frame the material is pending -- the
        /// handshake pump republishes an installed admission until the state
        /// moves -- so only the first crossing may stamp the clock. Re-stamping
        /// it here would be the same defect this replaces, wearing a deadline.
        /// </remarks>
        private void ArmClientMaterialDeadline()
        {
            if (string.Equals(
                    _joinDeadlineLeg, ClientMaterialLeg, StringComparison.Ordinal))
                return;
            _joinDeadlineLeg = ClientMaterialLeg;
            _joinDeadlineBudget = ClientMaterialDeadline;
            _admissionDeadlineStamp = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        /// <summary>
        /// Fails a join that stops making progress, from Game.Update.
        /// </summary>
        internal void PollAdmissionDeadline()
        {
            // Claimed under the gate, failed outside it: every other FailSession
            // caller runs ungated, and SetState takes this same gate on the way
            // down. This was left flagged as a latent race; it is not one, and
            // the reason is worth writing down rather than re-deriving. There
            // is one thread. Transport events reach this owner only through
            // explicit polls -- LiteNetLib runs with UnsyncedEvents off and
            // Steam delivers on RunCallbacks -- UI actions arrive on Update,
            // and this poll is itself an Update; the mod starts no thread of
            // its own anywhere, which WiredSeamContractTests now checks rather
            // than assumes. Within that one thread the stamp is cleared under
            // the gate before the failure runs, so the deadline cannot fire
            // twice. Taking the gate across FailSession would be the actively
            // wrong fix: it ends in SettleUnsuccessfulAttempt and, through the
            // owed reset, in _root.ResetSession(), which is exactly the lock
            // order BeginPendingHostAfterUnclaimedLoad documents as forbidden.
            string expiredLeg;
            double budgetSeconds;
            lock (_gate)
            {
                if (_state != SessionState.ClientJoining
                    || _admissionDeadlineStamp == 0
                    || _terminating)
                    return;
                double elapsedSeconds =
                    (System.Diagnostics.Stopwatch.GetTimestamp()
                        - _admissionDeadlineStamp)
                    / (double)System.Diagnostics.Stopwatch.Frequency;
                if (elapsedSeconds < _joinDeadlineBudget.TotalSeconds)
                    return;
                _admissionDeadlineStamp = 0;
                expiredLeg = _joinDeadlineLeg;
                budgetSeconds = _joinDeadlineBudget.TotalSeconds;
            }
            string detail = string.Equals(
                    expiredLeg, ClientMaterialLeg, StringComparison.Ordinal)
                ? "the host admitted this join but its world snapshot did not"
                    + " arrive within " + budgetSeconds.ToString("F0")
                    + "s; the host's log names the transfer it sent."
                : "the host did not admit this join within "
                    + budgetSeconds.ToString("F0")
                    + "s; the host's log names the refusal reason.";
            ProductionLog.LogWarning("[client-activation] " + detail);
            if (SessionRecovery.Read().IsActive)
            {
                _root.WorldLoadDispatchGate.FailClosed();
                _recoveryQueuedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                _recoveryDelaySeconds = 3;
                SessionRecovery.FailAttempt(detail,
                    string.Equals(expiredLeg, AdmissionLeg, StringComparison.Ordinal));
                return;
            }
            FailSession(detail);
            DrainOwedRootSessionReset();
        }

        private static SessionStateHandler[,] CreateStateHandlerTable(
            ProductionSessionActivationOwner owner)
        {
            var handlers = new SessionStateHandler[
                SessionStateCount, SessionActionCount];
            handlers[(int)SessionState.Idle, (int)SessionAction.Invalid] = Reset(SessionState.Idle, SessionAction.Invalid, owner);
            handlers[(int)SessionState.Idle, (int)SessionAction.Host] = Accept(SessionState.Idle, SessionAction.Host, owner);
            handlers[(int)SessionState.Idle, (int)SessionAction.Join] = Accept(SessionState.Idle, SessionAction.Join, owner);
            handlers[(int)SessionState.Idle, (int)SessionAction.Terminate] = Accept(SessionState.Idle, SessionAction.Terminate, owner);
            handlers[(int)SessionState.HostArming, (int)SessionAction.Invalid] = Reset(SessionState.HostArming, SessionAction.Invalid, owner);
            handlers[(int)SessionState.HostArming, (int)SessionAction.Host] = Reject(SessionState.HostArming, SessionAction.Host, owner, "host is not accepted in this state");
            handlers[(int)SessionState.HostArming, (int)SessionAction.Join] = Reject(SessionState.HostArming, SessionAction.Join, owner, "join is not accepted in this state");
            handlers[(int)SessionState.HostArming, (int)SessionAction.Terminate] = Accept(SessionState.HostArming, SessionAction.Terminate, owner);
            handlers[(int)SessionState.HostLoading, (int)SessionAction.Invalid] = Reset(SessionState.HostLoading, SessionAction.Invalid, owner);
            handlers[(int)SessionState.HostLoading, (int)SessionAction.Host] = Reject(SessionState.HostLoading, SessionAction.Host, owner, "host is not accepted in this state");
            handlers[(int)SessionState.HostLoading, (int)SessionAction.Join] = Reject(SessionState.HostLoading, SessionAction.Join, owner, "join is not accepted in this state");
            handlers[(int)SessionState.HostLoading, (int)SessionAction.Terminate] = Accept(SessionState.HostLoading, SessionAction.Terminate, owner);
            handlers[(int)SessionState.HostLive, (int)SessionAction.Invalid] = Reset(SessionState.HostLive, SessionAction.Invalid, owner);
            handlers[(int)SessionState.HostLive, (int)SessionAction.Host] = Reject(SessionState.HostLive, SessionAction.Host, owner, "host is not accepted in this state");
            handlers[(int)SessionState.HostLive, (int)SessionAction.Join] = Reject(SessionState.HostLive, SessionAction.Join, owner, "join is not accepted in this state");
            handlers[(int)SessionState.HostLive, (int)SessionAction.Terminate] = Accept(SessionState.HostLive, SessionAction.Terminate, owner);
            handlers[(int)SessionState.ClientJoining, (int)SessionAction.Invalid] = Reset(SessionState.ClientJoining, SessionAction.Invalid, owner);
            handlers[(int)SessionState.ClientJoining, (int)SessionAction.Host] = Reject(SessionState.ClientJoining, SessionAction.Host, owner, "host is not accepted in this state");
            handlers[(int)SessionState.ClientJoining, (int)SessionAction.Join] = Reject(SessionState.ClientJoining, SessionAction.Join, owner, "join is not accepted in this state");
            handlers[(int)SessionState.ClientJoining, (int)SessionAction.Terminate] = Accept(SessionState.ClientJoining, SessionAction.Terminate, owner);
            handlers[(int)SessionState.ClientLoading, (int)SessionAction.Invalid] = Reset(SessionState.ClientLoading, SessionAction.Invalid, owner);
            handlers[(int)SessionState.ClientLoading, (int)SessionAction.Host] = Reject(SessionState.ClientLoading, SessionAction.Host, owner, "host is not accepted in this state");
            handlers[(int)SessionState.ClientLoading, (int)SessionAction.Join] = Reject(SessionState.ClientLoading, SessionAction.Join, owner, "join is not accepted in this state");
            handlers[(int)SessionState.ClientLoading, (int)SessionAction.Terminate] = Accept(SessionState.ClientLoading, SessionAction.Terminate, owner);
            handlers[(int)SessionState.ClientLive, (int)SessionAction.Invalid] = Reset(SessionState.ClientLive, SessionAction.Invalid, owner);
            handlers[(int)SessionState.ClientLive, (int)SessionAction.Host] = Reject(SessionState.ClientLive, SessionAction.Host, owner, "host is not accepted in this state");
            handlers[(int)SessionState.ClientLive, (int)SessionAction.Join] = Reject(SessionState.ClientLive, SessionAction.Join, owner, "join is not accepted in this state");
            handlers[(int)SessionState.ClientLive, (int)SessionAction.Terminate] = Accept(SessionState.ClientLive, SessionAction.Terminate, owner);
            handlers[(int)SessionState.Terminated, (int)SessionAction.Invalid] = Reset(SessionState.Terminated, SessionAction.Invalid, owner);
            handlers[(int)SessionState.Terminated, (int)SessionAction.Host] = Reject(SessionState.Terminated, SessionAction.Host, owner, "host is not accepted in this state");
            handlers[(int)SessionState.Terminated, (int)SessionAction.Join] = Reject(SessionState.Terminated, SessionAction.Join, owner, "join is not accepted in this state");
            // Accepted, not rejected. Terminate is idempotent, and this is the
            // only way out of Terminated for a session that never loaded a
            // world: the reset that returns a host to Idle is driven by the
            // world unload, and a join refused during its handshake -- a wrong
            // lobby password, most commonly -- has no world to unload. It left
            // the client rejecting host, join and terminate alike for the rest
            // of the process, so one mistyped password cost a game restart.
            handlers[(int)SessionState.Terminated, (int)SessionAction.Terminate] = Accept(SessionState.Terminated, SessionAction.Terminate, owner);
            ValidateStateHandlerTable(handlers);
            return handlers;
        }

        private static SessionStateHandler Accept(
            SessionState state,
            SessionAction action,
            ProductionSessionActivationOwner owner)
            => new ConfiguredSessionStateHandler(state, action, owner,
                SessionCellKind.Accept, null);
        private static SessionStateHandler Reject(
            SessionState state,
            SessionAction action,
            ProductionSessionActivationOwner owner,
            string reason)
            => new ConfiguredSessionStateHandler(
                state, action, owner, SessionCellKind.Reject, reason);
        private static SessionStateHandler Reset(
            SessionState state,
            SessionAction action,
            ProductionSessionActivationOwner owner)
            => new ConfiguredSessionStateHandler(
                state, action, owner, SessionCellKind.Reset, null);
        private static void ValidateStateHandlerTable(
            SessionStateHandler[,] handlers)
        {
            for (int state = 0; state < SessionStateCount; state++)
                for (int action = 0; action < SessionActionCount; action++)
                {
                    SessionStateHandler handler = handlers[state, action];
                    if (handler == null || (int)handler.State != state
                        || (int)handler.Action != action
                        || !Enum.IsDefined(typeof(SessionCellKind), handler.Kind)
                        || (handler.Kind == SessionCellKind.Reject
                            && string.IsNullOrWhiteSpace(handler.Reason))
                        || (handler.Kind != SessionCellKind.Reject
                            && !string.IsNullOrEmpty(handler.Reason)))
                        throw new InvalidOperationException(
                            "Session activation table contains an invalid cell.");
            }
        }
        private abstract class SessionStateHandler
        {
            protected ProductionSessionActivationOwner Owner { get; }
            public SessionState State { get; }
            public SessionAction Action { get; }
            public SessionCellKind Kind { get; }
            public string Reason { get; }

            protected SessionStateHandler(
                SessionState state,
                SessionAction action,
                ProductionSessionActivationOwner owner,
                SessionCellKind kind,
                string reason)
            {
                State = state;
                Action = action;
                Owner = owner;
                Kind = kind;
                Reason = reason;
            }

            public virtual SessionActivationOutcome HandleHost(
                HostActivationRequest request)
                => Owner?.Rejected("host is not accepted in this state")
                    ?? throw new InvalidOperationException();

            public virtual SessionActivationOutcome HandleClient(
                ClientActivationRequest request)
                => Owner?.Rejected("join is not accepted in this state")
                    ?? throw new InvalidOperationException();

            public virtual SessionActivationOutcome HandleTerminate()
                => Owner?.Rejected("terminate is not accepted in this state")
                    ?? throw new InvalidOperationException();

            public virtual void HandleReset()
                => throw new InvalidOperationException(
                    "Session activation reset cell is not configured.");
        }

        private sealed class ConfiguredSessionStateHandler : SessionStateHandler
        {
            internal ConfiguredSessionStateHandler(
                SessionState state,
                SessionAction action,
                ProductionSessionActivationOwner owner,
                SessionCellKind kind,
                string reason)
                : base(state, action, owner, kind, reason) { }

            public override SessionActivationOutcome HandleHost(
                HostActivationRequest request)
                => Action == SessionAction.Host
                    && Kind == SessionCellKind.Accept
                    ? Owner.HandleHost(request)
                    : Owner?.Rejected(Reason
                        ?? "host is not accepted in this state")
                        ?? throw new InvalidOperationException();

            public override SessionActivationOutcome HandleClient(
                ClientActivationRequest request)
                => Action == SessionAction.Join
                    && Kind == SessionCellKind.Accept
                    ? Owner.HandleClient(request)
                    : Owner?.Rejected(Reason
                        ?? "join is not accepted in this state")
                        ?? throw new InvalidOperationException();

            public override SessionActivationOutcome HandleTerminate()
                => Action == SessionAction.Terminate
                    && Kind == SessionCellKind.Accept
                    ? Owner?.HandleTerminate()
                        ?? throw new InvalidOperationException()
                    : Owner?.Rejected(Reason
                        ?? "terminate is not accepted in this state")
                        ?? throw new InvalidOperationException();
            public override void HandleReset()
            {
                if (Action != SessionAction.Invalid
                    || Kind != SessionCellKind.Reset)
                    throw new InvalidOperationException(
                        "Session activation reset cell is not explicit.");
                Owner.ResetAfterWorldUnloadCore();
            }
        }
    }
}
