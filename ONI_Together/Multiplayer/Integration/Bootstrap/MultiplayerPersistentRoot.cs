using System;
using System.Collections.Generic;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public enum PersistentIngressStatus
    {
        Applied = 1,
        Quarantined = 2,
        Rejected = 3,
        Terminal = 4
    }

    public sealed partial class MultiplayerPersistentRoot :
        IRuntimeStatusPort,
        ICanonicalSnapshotCaptureSource,
        IFreshHostRandomBindingPort,
        IInitialHostArtifactCapturePort,
        ICanonicalWireIngress,
        Transport.IHostCanonicalSnapshotRefreshSource
    {
        public const int MaximumWireBytes = 16 * 1024 * 1024;
        public const int MaximumProposalBytes = 1024 * 1024;

        private const int AuthorityEnvelopeMagic = 0x46494E4F;
        private const int ClientIntentEnvelopeMagic = 0x544e4943;
        private readonly AuthorityFrameEnvelopeCodec _authorityCodec;
        private readonly AuthenticatedClientIntentDecoder _clientIntentDecoder;
        private readonly ReadyCommittedMessageCodec _readyCodec;
        private readonly ReadyPreparedMessageCodec _readyPreparedCodec;
        private readonly ReadyPreparedAckCodec _readyAckCodec;
        private readonly IAuthorityTransportPort _authorityTransport;
        private readonly ISessionControlIngress _sessionControl;
        private readonly ITrustedProposalIdentityResolver _proposalIdentities;
        private readonly ITrustedAuthorityBindingResolver _authorityBindings;
        private readonly object _sessionGate = new object();
        private readonly MultiplayerCommandPlanes _planes;
        private readonly RuntimeRoleSlot _roles;
        private readonly NativeMutationGate _mutations;
        private readonly ISessionRandomStatePort _random;
        private readonly SealedArtifactLifecycle _sessionArtifacts;
        private readonly ICanonicalSnapshotCaptureSource _snapshotCapture;
        private readonly SealedArtifactCaptureHandoff _initialCapture;
        private readonly ProductionSessionLifecycleBridge _sessionLifecycle;
        private readonly CanonicalControlExecutionSlot _canonicalControlExecution;
        private IClientSessionActivationObserver _sessionActivationObserver;
        private TransportPumpOutcome _transportFault;

        private readonly PersistentSimulationLoop _simulationLoop;
        internal WorldLoadDispatchGate WorldLoadDispatchGate { get; }
        internal ISessionActivationPort SessionActivation { get; private set; }
        internal ISaveArtifactCatalogPort SaveArtifactCatalog { get; private set; }
        internal ISimulationLoopSink GenerationSimulationLoop
            => _simulationLoop;

        /// <summary>
        /// Polls the session transport from Game.Update, for the stretches when
        /// no simulation tick runs.
        /// </summary>
        internal void PumpSessionTransportFromUpdate()
        {
            _simulationLoop.PumpTransportFromUpdate();
            // A joiner whose admission never arrives has no tick and no role
            // yet, so this frame hook is the only thing that can time it out.
            PollJoinAdmissionDeadline();
            // Before SimEveryTick, not inside it: the native path refuses to
            // call the simulation loop at all without an armed plan.
            if (_roles.TryGet(out MultiplayerRuntimeRole role)
                && role == MultiplayerRuntimeRole.Client)
            {
                _planes.ClientStatus.ArmNextPendingTick();
                // Tell the host how far behind we are. It cannot see this any
                // other way, and without it the host runs at whatever speed its
                // own game asks for and leaves slower peers to overflow.
                _sessionControl.PumpClientProgress(
                    _planes.ClientStatus.ReadPendingTickCount(),
                    Diagnostics.RuntimeTelemetry.ReadAverageFrameMicroseconds());
            }
        }

        private void PollJoinAdmissionDeadline()
        {
            ISessionActivationPort activation;
            lock (_sessionGate) activation = SessionActivation;
            (activation as ProductionSessionActivationOwner)
                ?.PollAdmissionDeadline();
        }
        internal IIntentPort IntentPort { get; }
        public RuntimeSessionStatus Read()
        {
            lock (_sessionGate)
            {
                MultiplayerRuntimeRole? role = _roles.TryGet(
                    out MultiplayerRuntimeRole boundRole)
                    ? boundRole
                    : null;
                WorldLoadDispatchStatus worldLoad =
                    WorldLoadDispatchGate.CaptureStatus();
                ClientRuntimeStatus client =
                    _planes.ClientStatus.ReadStatus();
                TransportPumpOutcome transportFault =
                    _sessionLifecycle.ClientHandshakeFault ?? _transportFault;
                return new RuntimeSessionStatus(
                    role,
                    worldLoad,
                    client,
                    transportFault,
                    _mutations.Current?.Kind,
                    CapturePlayers(role));
            }
        }

        private IReadOnlyList<RuntimeSessionPlayerStatus> CapturePlayers(
            MultiplayerRuntimeRole? role)
        {
            if (!role.HasValue)
                return Array.Empty<RuntimeSessionPlayerStatus>();
            IReadOnlyList<NativeTransportPlayerStatus> transportPlayers =
                _sessionLifecycle.CapturePlayers();
            var players = new List<RuntimeSessionPlayerStatus>(
                transportPlayers.Count == 0 ? 1 : transportPlayers.Count);
            foreach (NativeTransportPlayerStatus player in transportPlayers)
            {
                players.Add(new RuntimeSessionPlayerStatus(
                    player.DisplayName,
                    player.LatencyMs,
                    player.IsLocal,
                    player.IsHost,
                    player.ConnectionState));
            }
            if (players.Count == 0)
            {
                players.Add(new RuntimeSessionPlayerStatus(
                    "You",
                    0,
                    true,
                    role == MultiplayerRuntimeRole.Host,
                    "Connected"));
            }
            return players;
        }

        internal void BindSessionActivation(ISessionActivationPort activation)
        {
            if (activation == null) throw new ArgumentNullException(nameof(activation));
            lock (_sessionGate)
            {
                if (SessionActivation != null)
                    throw new InvalidOperationException(
                        "The persistent root already owns a session activation port.");
                SessionActivation = activation;
                _sessionActivationObserver = activation
                    as IClientSessionActivationObserver;
            }
        }

        internal void BindSaveArtifactCatalog(ISaveArtifactCatalogPort catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            lock (_sessionGate)
            {
                if (SaveArtifactCatalog != null)
                    throw new InvalidOperationException(
                        "The persistent root already owns a save artifact catalog.");
                SaveArtifactCatalog = catalog;
            }
        }

        internal MultiplayerPersistentRoot(
            MultiplayerCommandPlanes planes,
            BootstrapBoundaries boundaries,
            ProductionProtocolCodecs codecs,
            CanonicalControlExecutionSlot canonicalControlExecution,
            ISessionControlIngress sessionControl,
            IProcessSessionControl processSessionControl,
            ProductionSessionLifecycleBridge sessionLifecycle,
            IAuthorityTransportPort authorityTransport,
            IClientProposalTransportPort clientProposalTransport,
            NativeMutationGate mutationGate,
            WorldLoadDispatchGate worldLoadDispatchGate,
            RuntimeRoleSlot roles,
            ISessionRandomStatePort random,
            SealedArtifactLifecycle sessionArtifacts,
            ICanonicalSnapshotCaptureSource snapshotCapture,
            SealedArtifactCaptureHandoff initialCapture)
        {
            if (planes == null)
                throw new ArgumentNullException(nameof(planes));
            _planes = planes;
            if (boundaries == null)
                throw new ArgumentNullException(nameof(boundaries));
            if (codecs == null) throw new ArgumentNullException(nameof(codecs));
            _canonicalControlExecution = canonicalControlExecution
                ?? throw new ArgumentNullException(nameof(canonicalControlExecution));
            _authorityCodec = codecs.AuthorityEnvelope;
            _clientIntentDecoder = new AuthenticatedClientIntentDecoder(
                codecs.ClientIntentEnvelope);
            _readyCodec = codecs.ReadyCommitted;
            _readyPreparedCodec = codecs.ReadyPrepared;
            _readyAckCodec = codecs.ReadyPreparedAck;
            _sessionControl = sessionControl
                ?? throw new ArgumentNullException(nameof(sessionControl));
            _sessionLifecycle = sessionLifecycle
                ?? throw new ArgumentNullException(nameof(sessionLifecycle));
            _authorityTransport = authorityTransport
                ?? throw new ArgumentNullException(nameof(authorityTransport));
            _mutations = mutationGate
                ?? throw new ArgumentNullException(nameof(mutationGate));
            _random = random ?? throw new ArgumentNullException(nameof(random));
            _sessionArtifacts = sessionArtifacts
                ?? throw new ArgumentNullException(nameof(sessionArtifacts));
            _snapshotCapture = snapshotCapture
                ?? throw new ArgumentNullException(nameof(snapshotCapture));
            _initialCapture = initialCapture
                ?? throw new ArgumentNullException(nameof(initialCapture));
            WorldLoadDispatchGate = worldLoadDispatchGate
                ?? throw new ArgumentNullException(nameof(worldLoadDispatchGate));
            _roles = roles ?? throw new ArgumentNullException(nameof(roles));
            IntentPort = new RoleAwareIntentPort(
                _roles,
                boundaries.LocalProposalIdentity,
                WorldLoadDispatchGate,
                codecs.ClientIntentEnvelope,
                clientProposalTransport ?? throw new ArgumentNullException(nameof(clientProposalTransport)));
            _simulationLoop = new PersistentSimulationLoop(
                planes.Host,
                planes.ClientSimulation,
                WorldLoadDispatchGate,
                _roles,
                processSessionControl
                    ?? throw new ArgumentNullException(nameof(processSessionControl)),
                HandleTransportFault);
            _proposalIdentities = boundaries.ProposalIdentities;
            _authorityBindings = boundaries.AuthorityBindings;
        }

        internal void PumpClientHandshakeBeforeNativeTickCapture()
            => _sessionLifecycle.PumpClientHandshakeBeforeNativeTickCapture();

        public CanonicalSnapshotCaptureSections Capture(
            CanonicalSnapshotCaptureRequest request)
            => _snapshotCapture.Capture(
                request ?? throw new ArgumentNullException(nameof(request)));

        /// <summary>
        /// Captures the live world again and publishes it over the artifact the
        /// session has been serving.
        /// </summary>
        /// <remarks>
        /// Runs on the game thread: admission is dispatched from the transport
        /// pump at the top of a simulation tick, before the tick executes, so a
        /// native save here sees a world that is between ticks and cannot move
        /// underneath it.
        /// </remarks>
        public bool TryCaptureAndPublishRefreshed(
            CanonicalSnapshotCaptureRequest request,
            out SealedCanonicalArtifact artifact)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            artifact = null;
            lock (_sessionGate)
            {
                SnapshotGeneration generation =
                    _sessionArtifacts.NextSnapshotGeneration;
                CanonicalSnapshotCaptureSections sections =
                    _snapshotCapture.Capture(request);
                if (sections == null) return false;
                CanonicalSnapshot snapshot = CanonicalSnapshot.Create(
                    request, sections);
                // Cleared only once the capture succeeded: a failed save must
                // leave the session still serving the artifact it had.
                if (!_sessionArtifacts.TryBeginRefresh()) return false;
                artifact = _sessionArtifacts.PublishRefreshed(
                    snapshot, generation);
                return artifact != null;
            }
        }

        public SealedCanonicalArtifact CaptureAndPublishInitialArtifact(
            CanonicalSnapshotCaptureRequest request,
            SnapshotGeneration snapshotGeneration)
        {
            lock (_sessionGate)
            {
                if (_roles.TryGet(out _) || !_random.IsBound)
                    throw new InvalidOperationException(
                        "Initial canonical capture requires an unbound root with exact random state.");
                return _initialCapture.CaptureAndPublish(
                    request ?? throw new ArgumentNullException(nameof(request)),
                    snapshotGeneration);
            }
        }

        public bool TryBindFreshHostRandom(FreshHostWorldRandomFact fact)
        {
            if (fact == null) throw new ArgumentNullException(nameof(fact));
            lock (_sessionGate)
            {
                if (_roles.TryGet(out _) || _random.IsBound)
                    return false;
                _random.RestoreCanonicalSnapshotState(fact.RandomState);
                return true;
            }
        }

        internal void ClearTransportFault()
        {
            lock (_sessionGate)
                _transportFault = null;
        }

        private void HandleTransportFault(TransportPumpOutcome outcome)
        {
            if (outcome == null)
                throw new ArgumentNullException(nameof(outcome));
            lock (_sessionGate)
            {
                _transportFault ??= outcome;
                WorldLoadDispatchGate.FailClosed();
                _sessionActivationObserver?.OnClientTransportFault(outcome);
                // This runs inside Game.SimEveryTick. The gate is already failed
                // closed above, so a teardown failure must be recorded rather than
                // thrown: an escaping exception here repeats on every later tick
                // and buries the fault that started it.
                try
                {
                    ResetSession();
                }
                catch (Exception reset)
                {
                    ProductionLog.LogError(
                        "Session reset failed after transport fault "
                        + outcome.FaultCause + ": " + reset);
                }
            }
        }

        private void BindOrAdoptHostRandom(ImmutablePayload canonicalState)
        {
            if (!_random.IsBound)
            {
                _random.RestoreCanonicalSnapshotState(canonicalState);
                return;
            }
            byte[] bound = _random.CaptureCanonicalSnapshotState().ToArray();
            byte[] expected = canonicalState?.ToArray()
                ?? throw new ArgumentNullException(nameof(canonicalState));
            if (bound.Length != expected.Length)
                throw RandomStateMismatch();
            for (int index = 0; index < bound.Length; index++)
                if (bound[index] != expected[index])
                    throw RandomStateMismatch();
        }

        private static InvalidOperationException RandomStateMismatch()
            => new InvalidOperationException(
                "Prebound host random state differs from the canonical snapshot.");

        internal void TerminateCanonicalSessionArtifacts()
            => _sessionArtifacts.Terminate();

        public void BindHostSession(HostAuthoritySeed seed)
        {
            if (seed == null)
                throw new ArgumentNullException(nameof(seed));
            lock (_sessionGate)
            {
                EnsureNoSessionRole();
                HostAuthorityCoordinator coordinator = null;
                try
                {
                    BindOrAdoptHostRandom(
                        seed.Snapshot.DeterministicState.RandomState);
                    coordinator = _planes.HostSessions.Create(seed);
                    WorldLoadDispatchGate.BindHostGeneration(
                        seed.Position.CanonicalGeneration);
                    _roles.Bind(MultiplayerRuntimeRole.Host);
                    _planes.Host.Bind(
                        coordinator, _canonicalControlExecution, this);
                }
                catch
                {
                    coordinator?.TerminateSession();
                    WorldLoadDispatchGate.ResetSession();
                    _random.ResetSessionBinding();
                    _roles.Reset();
                    throw;
                }
            }
        }

        public bool TryCommitHostWorldActivation()
        {
            lock (_sessionGate)
            {
                var record = _planes.Host.CommitWorldActivation();
                return record?.Proof != null
                    && WorldLoadDispatchGate.Phase == WorldLoadDispatchPhase.Live;
            }
        }

        private static bool SameRandomState(
            ImmutablePayload bound, ImmutablePayload snapshot)
        {
            if (bound == null || snapshot == null)
                return false;
            byte[] left = bound.ToArray();
            byte[] right = snapshot.ToArray();
            if (left.Length != right.Length)
                return false;
            for (int index = 0; index < left.Length; index++)
            {
                if (left[index] != right[index])
                    return false;
            }
            return true;
        }

        public void BindClientSession(ClientSessionStart start)
        {
            if (start == null)
                throw new ArgumentNullException(nameof(start));
            lock (_sessionGate)
            {
                EnsureNoSessionRole();
                // Generation assembly restores the joiner's deterministic state
                // -- random included -- from this same snapshot before the
                // session is bound, so arriving here already bound is the
                // ordinary case rather than a conflict. What would be a
                // conflict is arriving bound to something *else*, so that is
                // what is checked. The guard used to reject any bound state,
                // which was correct only while this was the first code to touch
                // it.
                ImmutablePayload snapshotRandom =
                    start.Epoch.Snapshot.DeterministicState.RandomState;
                if (_random.IsBound
                    && !SameRandomState(
                        _random.CaptureCanonicalSnapshotState(), snapshotRandom))
                {
                    throw new InvalidOperationException(
                        "Session random state is already bound to another snapshot.");
                }
                ClientSessionRuntime runtime = null;
                try
                {
                    _random.RestoreCanonicalSnapshotState(snapshotRandom);
                    if (_authorityBindings is IClientLeaseBindingSink bindingSink)
                        bindingSink.Bind(start);
                    runtime = _planes.ClientRuntimeFactory.Create(start);
                    WorldLoadDispatchGate.BindClientGeneration(
                        start.Epoch.Snapshot.Manifest.PrefixAnchor.CanonicalGeneration);
                    _roles.Bind(MultiplayerRuntimeRole.Client);
                    _planes.ClientSessions.Bind(runtime);
                }
                catch
                {
                    runtime?.Terminate(
                        "Client session binding failed before publication.");
                    if (_authorityBindings is IClientLeaseBindingSink failedBinding)
                        failedBinding.Reset();
                    WorldLoadDispatchGate.ResetSession();
                    _random.ResetSessionBinding();
                    _roles.Reset();
                    throw;
                }
            }
        }

        public ClientStepResult PrepareClientReady()
        {
            lock (_sessionGate)
            {
                RequireClientLoadingRole();
                ClientStepResult result = _planes.Client.PrepareReady();
                if (result?.IsFailure != false)
                    WorldLoadDispatchGate.FailClosed();
                return result;
            }
        }

        public void ResetSession()
        {
            lock (_sessionGate)
                ResetSessionCore();
        }

        public void ReleaseSessionCheckpoint()
        {
            lock (_sessionGate)
            {
                _planes.ClientSessions.ReleaseCheckpoint();
                ResetSessionCore();
            }
        }

        private void ResetSessionCore()
        {
            _sessionArtifacts.TryReadPublished(
                out SealedCanonicalArtifact artifact);
            if (SessionActivation is IWorldUnloadSessionResetObserver resetObserver)
                resetObserver.ResetAfterWorldUnload();
            WorldLoadDispatchGate.ResetSession();
            _simulationLoop.ResetSession();
            _planes.ClientSessions.Reset();
            _planes.Host.Reset();
            if (_authorityBindings is IClientLeaseBindingSink bindingSink)
                bindingSink.Reset();
            _random.ResetSessionBinding();
            if (artifact != null)
            {
                _sessionArtifacts.TryInvalidate(
                    artifact.PrefixAnchor.CanonicalGeneration);
            }
            // After the invalidate, and unconditional: a join that failed before
            // publishing anything still consumed a snapshot generation from the
            // host it was talking to, and the next host starts counting again.
            _sessionArtifacts.ResetTransferLineage();
            _roles.Reset();
        }

        public PersistentIngressStatus ReceiveWire(
            byte[] wireBytes,
            TrustedTransportIdentity source)
        {
            if (wireBytes == null
                || wireBytes.Length < sizeof(int)
                || wireBytes.Length > MaximumWireBytes
                || source == null)
                return PersistentIngressStatus.Rejected;

            var immutableWire = new ImmutablePayload(wireBytes);
            SessionControlIngressStatus sessionControl =
                _sessionControl.TryReceive(immutableWire, source);
            if (sessionControl != SessionControlIngressStatus.Not)
                return MapSessionControl(sessionControl);

            return ReceiveNonSessionWire(immutableWire, source);
        }

        public CanonicalWireIngressResult Receive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source)
        {
            if (canonicalBytes == null || source == null)
                return CanonicalWireIngressResult.Rejected;
            return MapCanonicalWireResult(
                ReceiveNonSessionWire(canonicalBytes, source));
        }

        private PersistentIngressStatus ReceiveNonSessionWire(
            ImmutablePayload immutableWire,
            TrustedTransportIdentity source)
        {
            if (immutableWire == null
                || immutableWire.Length < sizeof(int)
                || immutableWire.Length > MaximumWireBytes
                || source == null)
                return PersistentIngressStatus.Rejected;
            byte[] wireBytes = immutableWire.ToArray();

            bool isAuthorityEnvelope =
                BitConverter.ToInt32(wireBytes, 0) == AuthorityEnvelopeMagic;
            if (isAuthorityEnvelope)
            {
                if (!_authorityCodec.TryDecode(
                        immutableWire,
                        out CanonicalAuthorityEnvelope envelope,
                        out string decodeFailure)
                    || envelope == null)
                {
                    ProductionLog.LogError(
                        "[root-ingress] an authority envelope could not be"
                        + " decoded; failing closed: "
                        + (decodeFailure ?? "no failure detail"));
                    WorldLoadDispatchGate.FailClosed();
                    return PersistentIngressStatus.Terminal;
                }
                if (!_authorityBindings.TryResolve(
                        source,
                        envelope,
                        out AuthorityReceiveBinding binding)
                    || binding == null)
                    return PersistentIngressStatus.Rejected;
                if (_planes.Client.TryReceiveAuthorityEnvelope(
                        envelope,
                        immutableWire,
                        binding))
                {
                    return PersistentIngressStatus.Applied;
                }
                // The plane logs which check refused the frame; this line pins
                // the frame it happened on. Between them a dead session names
                // its killer instead of surfacing as a generic pump fault.
                ProductionLog.LogError(
                    "[root-ingress] authority frame " + envelope.FrameOrdinal
                    + " was refused by the client session; failing closed.");
                WorldLoadDispatchGate.FailClosed();
                return PersistentIngressStatus.Terminal;
            }

            // The client's leg of the Ready handoff. It shares the Ready wire
            // category with the two host-to-client messages, so the decoders
            // discriminate: only one of the three magics can match.
            if (_readyAckCodec.TryDecode(
                    immutableWire,
                    out ReadyPreparedAck acknowledgement,
                    out _)
                && acknowledgement != null)
            {
                return _planes.Host.TryCommitReady(acknowledgement)
                    ? PersistentIngressStatus.Applied
                    : PersistentIngressStatus.Rejected;
            }

            if (_readyPreparedCodec.TryDecode(
                    immutableWire,
                    out ReadyPreparedMessage prepared,
                    out _)
                && prepared != null)
            {
                // Authenticated by sender, not by a resolved ready binding.
                // The host prepares the handoff at admission, so this arrives
                // before the client lease binding exists -- requiring one here
                // refused the very message that carries the commit token.
                if (source == null || !source.SenderIsHost)
                    return PersistentIngressStatus.Rejected;
                return _planes.Client.TryReceiveReadyPrepared(prepared)
                    ? PersistentIngressStatus.Applied
                    : PersistentIngressStatus.Rejected;
            }

            if (_readyCodec.TryDecode(
                    immutableWire,
                    out ReadyCommittedMessage ready,
                    out _)
                && ready != null)
            {
                if (!_authorityBindings.TryResolveReady(
                        source,
                        out AuthorityReceiveBinding readyBinding)
                    || readyBinding == null)
                    return PersistentIngressStatus.Rejected;
                PersistentIngressStatus status = Map(
                    WorldLoadDispatchGate.DispatchReadyCommitted(
                        readyBinding,
                        immutableWire));
                if (status == PersistentIngressStatus.Applied)
                    _sessionActivationObserver?.OnClientReadyCommitted();
                return status;
            }

            bool isClientIntentEnvelope =
                BitConverter.ToInt32(wireBytes, 0) == ClientIntentEnvelopeMagic;
            if (isClientIntentEnvelope)
            {
                if (source.SenderIsHost
                    || !_proposalIdentities.TryResolve(
                        source,
                        out TrustedProposalIdentity authenticatedIdentity)
                    || authenticatedIdentity == null)
                    return PersistentIngressStatus.Rejected;
                if (!_clientIntentDecoder.TryDecode(
                        authenticatedIdentity,
                        wireBytes,
                        out TrustedProposalIngress ingress,
                        out _))
                    return PersistentIngressStatus.Rejected;
                return Map(WorldLoadDispatchGate.DispatchProposal(ingress));
            }

            return PersistentIngressStatus.Rejected;
        }

        private static CanonicalWireIngressResult MapCanonicalWireResult(
            PersistentIngressStatus status)
        {
            return status switch
            {
                PersistentIngressStatus.Applied =>
                    CanonicalWireIngressResult.Applied,
                PersistentIngressStatus.Rejected =>
                    CanonicalWireIngressResult.Rejected,
                PersistentIngressStatus.Quarantined =>
                    CanonicalWireIngressResult.Rejected,
                PersistentIngressStatus.Terminal =>
                    CanonicalWireIngressResult.Terminal,
                _ => CanonicalWireIngressResult.Terminal
            };
        }

        public bool TrySendAuthorityFrame(
            AuthorityFrame frame,
            AuthorityPeerTarget target)
        {
            if (frame == null || target == null)
                return false;
            byte[] encoded = frame.CanonicalBytes.ToArray();
            return encoded != null
                   && encoded.Length >= sizeof(int)
                   && encoded.Length <= MaximumWireBytes
                   && _authorityTransport.TrySend(target, encoded);
        }

        private static PersistentIngressStatus Map(GateDispatchStatus status)
        {
            return status switch
            {
                GateDispatchStatus.Applied => PersistentIngressStatus.Applied,
                GateDispatchStatus.Quarantined => PersistentIngressStatus.Quarantined,
                GateDispatchStatus.Rejected => PersistentIngressStatus.Rejected,
                GateDispatchStatus.Terminal => PersistentIngressStatus.Terminal,
                _ => PersistentIngressStatus.Terminal
            };
        }

        private PersistentIngressStatus MapSessionControl(
            SessionControlIngressStatus status)
        {
            switch (status)
            {
                case SessionControlIngressStatus.Applied:
                    return PersistentIngressStatus.Applied;
                case SessionControlIngressStatus.Rejected:
                    return PersistentIngressStatus.Rejected;
                case SessionControlIngressStatus.Terminal:
                    WorldLoadDispatchGate.FailClosed();
                    return PersistentIngressStatus.Terminal;
                default:
                    WorldLoadDispatchGate.FailClosed();
                    return PersistentIngressStatus.Terminal;
            }
        }

        private void EnsureNoSessionRole()
        {
            if (_roles.TryGet(out _))
                throw new InvalidOperationException(
                    "A multiplayer session is already bound; reset it before rebinding.");
        }

        private void RequireClientLoadingRole()
        {
            if (!_roles.TryGet(out MultiplayerRuntimeRole role)
                || role != MultiplayerRuntimeRole.Client
                || WorldLoadDispatchGate.Phase != WorldLoadDispatchPhase.Loading)
                throw new InvalidOperationException(
                    "Typed client tail/Ready flow requires a loading client root.");
        }
    }
}
