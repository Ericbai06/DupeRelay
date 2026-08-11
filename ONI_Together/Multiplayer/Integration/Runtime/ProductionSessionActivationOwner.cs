using System;
using System.Collections;
using System.IO;
using Klei;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Integration.Transport.Native.Lan;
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
            INativeWorldLoadPort nativeWorldLoads)
        {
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
            => TryLoadHostSave(artifactId, request);

        public SessionActivationOutcome TryBeginHost(
            HostActivationRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            lock (_gate)
            {
                if (_state == SessionState.Idle
                    && !TryReadHostPrecondition(out string detail))
                    return Rejected(detail);
                return DispatchHost(request);
            }
        }

        public SessionActivationOutcome TryBeginClient(
            ClientActivationRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            lock (_gate)
                return DispatchClient(request);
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
        }

        public SessionActivationOutcome TryTerminate()
        {
            lock (_gate)
                return DispatchTerminate();
        }

        public SessionActivationStatus Read()
        {
            lock (_gate)
                return new SessionActivationStatus(_state, _transport, _detail);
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
            if (_state != SessionState.Terminated)
                throw new InvalidOperationException(
                    "World unload cannot reset a live session activation.");
            if (_bootstrap?.TransportLifecycle.IsBound == true)
                throw new InvalidOperationException(
                    "World unload found a live session transport.");
            _bootstrap = null;
            _localAuthority = null;
            _hostArtifact = null;
            _runtime = null;
            _pendingHostSaveLoad = null;
            _selectedHostArtifact = null;
            _transport = null;
            ReleaseUnallocatedHostGeneration();
            SetState(SessionState.Idle,
                "world unloaded; session activation reset");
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
            _root.ClearTransportFault();
            _transport = request.Transport;
            SetState(SessionState.HostArming, "host transport and reload are arming");
            try
            {
                CanonicalEpochGeneration canonicalGeneration =
                    _canonicalGenerationAllocator.ReserveCanonicalGeneration();
                _hostCanonicalGeneration = canonicalGeneration;
                _bootstrap = _sessions.PrepareAuthenticatedBootstrap();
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
                    Debug.Log("[U8-probe] HandleHost snapshot capture starting.");
                    _hostArtifact = _snapshotArtifacts.Capture(
                        new SnapshotCaptureRequest(
                            BuildArtifactId(request), canonicalGeneration));
                    Debug.Log("[U8-probe] HandleHost snapshot capture completed length="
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
                Debug.Log("[U8-probe] HandleHost native snapshot load starting.");
                NativeWorldLoadResult loaded = _worldLoads.Load(
                    nativeRequest,
                    new ExactSnapshotArtifactReader(_hostArtifact));
                Debug.Log("[U8-probe] HandleHost native snapshot load returned success="
                    + loaded.Succeeded);
                return loaded.Succeeded
                    ? Awaiting(SessionActivationOutcomeCode.AwaitingNativeSpawn,
                        "host snapshot load is awaiting Game.OnSpawn")
                    : FailHost(loaded.FailureDetail);
            }
            catch (Exception error)
            {
                Debug.LogError("[U8-probe] HandleHost exception: " + error);
                return FailHost(error.Message);
            }
        }

        private SessionActivationOutcome HandleClient(
            ClientActivationRequest request)
        {
            _root.ClearTransportFault();
            _transport = request.Transport;
            SetState(SessionState.ClientJoining,
                "client transport is connecting and awaiting host admission");
            try
            {
                _bootstrap = _sessions.PrepareClientBootstrap();
                NativeTransportActivationResult transport =
                    _bootstrap.TryActivateClient(
                        new ClientSessionActivationRequest(
                            CreateClientTransportConfiguration(request),
                            _sessions.CreateClientHello(),
                            null));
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
            lock (_gate)
            {
                if (_state != SessionState.ClientJoining)
                    return;
                _localAuthority = authority
                    ?? throw new InvalidOperationException(
                        "Client admission callback returned no authority identity.");
                RuntimeSessionActivationResult result =
                    _sessions.TryActivateClient(_localAuthority);
                if (result == RuntimeSessionActivationResult.AwaitingClientMaterial)
                {
                    _detail = "host admission installed; client snapshot material is pending";
                    return;
                }
                if (result != RuntimeSessionActivationResult.Applied)
                {
                    FailSession("client activation rejected: " + result);
                    return;
                }
                _runtime = _sessions.ActiveRuntime;
                SetState(SessionState.ClientLoading,
                    "client snapshot load is awaiting ReadyCommitted");
            }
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
                Debug.Log(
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
            lock (_gate)
            {
                // The transport pump is shared by both roles, so a fault has to
                // terminate whichever session is live. Leaving a host activation
                // running here used to make the follow-up world-unload reset throw
                // out of Game.SimEveryTick and strand the generation slot.
                if (_state == SessionState.Idle || _state == SessionState.Terminated)
                    return;
                string detail = "transport fault: " + outcome.FaultCause;
                if (outcome.Inner != null)
                    detail += ": " + outcome.Inner.Message;
                TerminateFailedAttempt(ref detail);
                SetState(SessionState.Terminated, detail);
            }
        }

        private SessionActivationOutcome HandleTerminate()
        {
            try
            {
                if (_runtime != null || _sessions.ActiveRuntime != null)
                    _sessions.TerminateSession();
                else if (_bootstrap != null)
                    _bootstrap.TerminateAttempt();
                _pendingHostSaveLoad = null;
                ReleaseUnallocatedHostGeneration();
                SetState(SessionState.Terminated, "session terminated");
                return new SessionActivationOutcome(
                    SessionActivationOutcomeCode.Terminated,
                    _state, _detail);
            }
            catch (Exception error)
            {
                _pendingHostSaveLoad = null;
                ReleaseUnallocatedHostGeneration();
                SetState(SessionState.Terminated,
                    "session termination failed closed: " + error.Message);
                return new SessionActivationOutcome(
                    SessionActivationOutcomeCode.Terminated,
                    _state, _detail);
            }
        }

        private void OnHostWorldSpawned(NativeWorldLoadCompletion completion)
        {
            lock (_gate)
            {
                if (_state != SessionState.HostLoading)
                    throw new InvalidOperationException(
                        "Host world spawn arrived outside HostLoading.");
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
        }

        private void OnUnclaimedWorldSpawned()
        {
            Debug.Log("[U8-probe] OnUnclaimedWorldSpawned entered.");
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
                Debug.Log("[U8-probe] OnUnclaimedWorldSpawned Game instance missing.");
                lock (_gate)
                    SetState(SessionState.Terminated,
                        "host activation scheduler is unavailable");
                return;
            }
            game.StartCoroutine(BeginPendingHostAfterUnclaimedLoadNextFrame(request));
            Debug.Log("[U8-probe] OnUnclaimedWorldSpawned scheduling next frame.");
        }

        private IEnumerator BeginPendingHostAfterUnclaimedLoadNextFrame(
            HostActivationRequest request)
        {
            Debug.Log("[U8-probe] BeginPendingHost coroutine entered.");
            yield return null;
            Debug.Log("[U8-probe] BeginPendingHost coroutine resumed.");
            BeginPendingHostAfterUnclaimedLoad(request);
        }

        private void BeginPendingHostAfterUnclaimedLoad(
            HostActivationRequest request)
        {
            lock (_gate)
            {
                if (_state != SessionState.Idle)
                {
                    Debug.Log("[U8-probe] BeginPendingHost skipped non-Idle state=" + _state);
                    return;
                }
                Debug.Log("[U8-probe] BeginPendingHost calling TryBeginHost.");
                SessionActivationOutcome outcome = TryBeginHost(request);
                if (outcome.Code == SessionActivationOutcomeCode.Rejected)
                {
                    Debug.Log("[U8-probe] BeginPendingHost rejected=" + outcome.Detail);
                    _detail = outcome.Detail;
                }
            }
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
            }
        }

        private SessionActivationOutcome FailHost(string detail)
        {
            TerminateFailedAttempt(ref detail);
            SetState(SessionState.Terminated, "host activation rejected: " + detail);
            return Rejected(_detail);
        }

        private SessionActivationOutcome FailSession(string detail)
        {
            TerminateFailedAttempt(ref detail);
            SetState(SessionState.Terminated, detail);
            return Rejected(detail);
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
            handlers[(int)SessionState.Terminated, (int)SessionAction.Terminate] = Reject(SessionState.Terminated, SessionAction.Terminate, owner, "terminate is not accepted in this state");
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
