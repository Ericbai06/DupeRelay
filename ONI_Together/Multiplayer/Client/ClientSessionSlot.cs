using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Multiplayer.Client
{
	public sealed partial class ClientSessionRuntime
        : IClientWorldLoadContinuation, IClientJoinPointReloadDriver
    {
        private readonly object _loadGate = new object();
        public ClientEpochTransaction Epoch { get; }
        public ClientCommandPlane CommandPlane { get; }
        public ClientSimulationLoop SimulationLoop { get; }
        public ClientSessionStateGate StateGate { get; }
        public ClientAppliedCheckpointCoordinator CheckpointCoordinator { get; }
        public ClientAppliedCheckpointIdentity CheckpointIdentity
            => CheckpointCoordinator.Checkpoint.Identity;
        private readonly ClientTailReplayer _tail;
        private readonly ClientTailBuffer _tailBuffer;
        private readonly ClientJournalBacklogSlot _journalBacklog;
        private readonly ClientReadyCommittedReceiver _ready;
        private readonly ClientReadyHandoffService _handoff;
        private readonly ReadyCommitToken _expectedReadyToken;
        private readonly CanonicalSnapshot _snapshot;
        private readonly SnapshotGeneration _snapshotGeneration;
        private readonly SnapshotLoadCoordinator _loader;
        private readonly ClientWorldLoadFence _worldLoadFence;
        private readonly AuthorityFrameDecoder _decoder;
        private readonly IClientReadyTransportPort _readyTransport;
        private readonly ReadyPreparedAckCodec _readyAckCodec;
        private readonly ILocalWorldResumePort _localWorldResume;
        private readonly ClientCanonicalControlBinding _controlBinding;
        private ReadyPreparedMessage _readyPrepared;
        private bool _readyAcknowledged;
        private bool _nativeLoadStarted;
        private bool _continuationCompleted;
        private ImmutablePayload _acceptedReadyCommittedBytes;
        public CanonicalEpochGeneration CanonicalGeneration
            => CommandPlane.Simulator.AppliedReceipt.CanonicalGeneration;

        public ClientSessionRuntime(
            ClientEpochTransaction epoch,
            ClientCommandPlane commandPlane,
            ClientSimulationLoop simulationLoop,
            ClientTailReplayer tail,
            ClientTailBuffer tailBuffer,
            ClientJournalBacklogSlot journalBacklog,
            ClientReadyCommittedReceiver ready,
            ClientReadyHandoffService handoff,
            ReadyCommitToken expectedReadyToken,
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration,
            SnapshotLoadCoordinator loader,
            ClientWorldLoadFence worldLoadFence,
            AuthorityFrameDecoder decoder,
            ClientSessionStateGate stateGate,
            ClientAppliedCheckpointCoordinator checkpointCoordinator,
            IClientReadyTransportPort readyTransport,
            ReadyPreparedAckCodec readyAckCodec,
            ILocalWorldResumePort localWorldResume,
            ClientCanonicalControlBinding controlBinding)
        {
            _controlBinding = controlBinding
                ?? throw new ArgumentNullException(nameof(controlBinding));
            _readyTransport = readyTransport
                ?? throw new ArgumentNullException(nameof(readyTransport));
            _readyAckCodec = readyAckCodec
                ?? throw new ArgumentNullException(nameof(readyAckCodec));
            _localWorldResume = localWorldResume
                ?? throw new ArgumentNullException(nameof(localWorldResume));
            Epoch = epoch ?? throw new ArgumentNullException(nameof(epoch));
            CommandPlane = commandPlane
                ?? throw new ArgumentNullException(nameof(commandPlane));
            SimulationLoop = simulationLoop
                ?? throw new ArgumentNullException(nameof(simulationLoop));
            _tail = tail ?? throw new ArgumentNullException(nameof(tail));
            _tailBuffer = tailBuffer
                ?? throw new ArgumentNullException(nameof(tailBuffer));
            _journalBacklog = journalBacklog
                ?? throw new ArgumentNullException(nameof(journalBacklog));
            _ready = ready ?? throw new ArgumentNullException(nameof(ready));
            _handoff = handoff ?? throw new ArgumentNullException(nameof(handoff));
            _expectedReadyToken = expectedReadyToken
                ?? throw new ArgumentNullException(nameof(expectedReadyToken));
            _snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            _snapshotGeneration = snapshotGeneration;
            _lastReloadedSnapshotGeneration = snapshotGeneration;
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _worldLoadFence = worldLoadFence
                ?? throw new ArgumentNullException(nameof(worldLoadFence));
            _decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
            StateGate = stateGate
                ?? throw new ArgumentNullException(nameof(stateGate));
            CheckpointCoordinator = checkpointCoordinator
                ?? throw new ArgumentNullException(nameof(checkpointCoordinator));
        }

        internal void StartNativeLoad()
        {
            lock (_loadGate)
            {
                if (_nativeLoadStarted || _continuationCompleted)
                    throw new InvalidOperationException(
                        "Client native snapshot load was already started.");
                WorldLoadTransitionResult begin = _worldLoadFence.BeginSnapshot(
                    _snapshotGeneration, this);
                if (!begin.Succeeded)
                    throw new InvalidOperationException(begin.Failure);
                _nativeLoadStarted = true;
                ClientStepResult load = _loader.BeginNativeLoad(
                    _snapshot,
                    Epoch.Binding,
                    _snapshotGeneration,
                    begin.Capability);
                if (load.Status != ClientStepStatus.Accepted)
                {
                    _worldLoadFence.Fail(load.Detail);
                    Terminate(load.Detail);
                    throw new InvalidOperationException(load.Detail);
                }
            }
        }

        public void ContinueAfterWorldSpawned(
            NativeWorldLoadCompletion completion)
        {
            try
            {
                lock (_loadGate)
                {
                    if (!_nativeLoadStarted || _continuationCompleted)
                        throw new InvalidOperationException(
                            "Client native snapshot continuation is stale or duplicated.");
                    ClientStepResult restored = Epoch.CompleteAfterNativeSpawn(
                        _snapshot,
                        _snapshotGeneration,
                        _loader,
                        completion);
                    if (restored.Status != ClientStepStatus.Applied)
                        throw new InvalidOperationException(restored.Detail);
                    BeginTailReplay();
                    _continuationCompleted = true;
                }
            }
            catch (Exception exception)
            {
                Terminate(
                    "Client native snapshot continuation failed: "
                    + exception.GetType().FullName + ".");
                throw;
            }
        }

        public bool TryReceiveReadyCommitted(
            AuthorityReceiveBinding binding,
            ImmutablePayload canonicalMessageBytes)
        {
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            if (canonicalMessageBytes == null)
                throw new ArgumentNullException(nameof(canonicalMessageBytes));
            // A retransmission of the initial handoff remains a duplicate
            // after the receipt advances and during a shared physical reload.
            // It must never drive the reload's fence or press play again.
            if (_acceptedReadyCommittedBytes != null)
                return !CommandPlane.IsTerminal
                    && binding.Connection.Equals(Epoch.Binding.Lease.Connection)
                    && string.Equals(binding.CapabilityId, Epoch.Binding.Lease.CapabilityId,
                        StringComparison.Ordinal)
                    && _acceptedReadyCommittedBytes.Equals(canonicalMessageBytes);
            AppliedSimulationReceipt receipt = CommandPlane.Simulator.AppliedReceipt;
            JournalPrefixCommitment commitment = CommandPlane.ReceivedCommitment;
            ClientStepResult result = _ready.Receive(
                new ReadyCommittedReceiveEnvelope(
                    binding,
                    canonicalMessageBytes),
                receipt,
                commitment);
            if (result.IsFailure
                || (result.Status != ClientStepStatus.Accepted
                    && result.Status != ClientStepStatus.Duplicate))
                return false;
            if (result.Status == ClientStepStatus.Duplicate
                && _worldLoadFence.State.Phase
                    == WorldLoadLifecyclePhase.Completed)
                return true;
            if (!_tailBuffer.TryReleasePostTail())
                return false;
            WorldLoadTransitionResult completed =
                _worldLoadFence.CompleteTailReplay();
            if (!completed.Succeeded) return false;
            // Only now. The journal the host published past this snapshot's
            // anchor cannot be replayed before Ready -- the Ready proof ties
            // the applied receipt, the receive cursor and the tail target to
            // one commitment, and a joiner cannot advance its receipt until it
            // is Live. Past this point it is Live, its cursor sits on the
            // anchor, and these frames extend it exactly as live frames would.
            ReplayJournalBacklog();
            // ONI leaves every world paused at the end of its spawn and a joiner
            // has nobody to press play. Without this it reaches Gameplay and
            // then holds at the tick its snapshot was taken on, because a paused
            // world never calls SimEveryTick.
            _localWorldResume.ResumeAfterWorldLoad();
            _acceptedReadyCommittedBytes = canonicalMessageBytes;
            return true;
        }

        public bool TryReceiveAuthorityEnvelope(
            CanonicalAuthorityEnvelope envelope,
            ImmutablePayload exactEnvelopeBytes,
            AuthorityReceiveBinding binding)
            => _tailBuffer.TryReceive(envelope, exactEnvelopeBytes, binding);

        public ClientStepResult PrepareReady()
            => PrepareReadyWithToken(
                _readyPrepared?.Token ?? _expectedReadyToken);

        /// <summary>
        /// Prepares against the token the host issued for this handoff.
        /// </summary>
        /// <remarks>
        /// Not the admission token. The host mints a distinct commit token when
        /// it prepares -- a different derivation entirely -- and puts that one
        /// in ReadyCommitted, which AdmitCommitted compares against whatever
        /// was recorded here. Preparing against the admission token makes that
        /// comparison fail on a join that is otherwise complete.
        /// </remarks>
        private ClientStepResult PrepareReadyWithToken(
            ReadyCommitToken expectedToken)
        {
            ClientStepResult captured = _tail.TryCaptureFinalCheckpoint(
                out TailReplayCheckpoint checkpoint);
            if (captured.IsFailure)
                return captured;
            var body = new ClientPreparedProofBody(
                checkpoint.Binding,
                checkpoint.AppliedReceipt,
                checkpoint.ReceivedCommitment,
                checkpoint.TailReplayTarget);
            var proof = new ClientPreparedProof(
                body,
                ClientPreparedProof.ComputeProofDigest(
                    body.Binding,
                    body.AppliedReceipt,
                    body.JournalCommitment,
                    body.TailReplayTarget));
            return _handoff.Prepare(
                proof,
                checkpoint.AppliedReceipt,
                checkpoint.ReceivedCommitment,
                checkpoint.TailReplayTarget,
                expectedToken);
        }

		public void Terminate(string detail)
		{
            AbandonSharedReload();
            // Before the planes, and unconditionally: the control-execution
            // slot is process-lived and shared with whatever this process
            // hosts next. A binding that outlived its session is the recorded
            // failure of this exact slot -- the next host's coordinator found
            // it bound and its assembly failed closed.
            _controlBinding.Release();
            _tailBuffer.Terminate(detail);
            CommandPlane.TerminateSession(detail);
		}

        /// <summary>
        /// The canonical generation this client is bound to.
        /// </summary>
        public CanonicalEpochGeneration? BoundCanonicalGeneration
            => Epoch.Binding?.CanonicalGeneration;

        /// <summary>
        /// The snapshot generation of the bytes this client joined on.
        /// </summary>
        /// <remarks>
        /// The admission's, not a local allocation: it arrives as
        /// SnapshotTransfer.Manifest.SnapshotGeneration and is handed here
        /// through ClientEpochStart. So it names the artifact rather than the
        /// load, and a join point naming the same artifact carries the same
        /// number.
        /// </remarks>
        public SnapshotGeneration LoadedSnapshotGeneration
            => _lastReloadedSnapshotGeneration;

        /// <summary>
        /// Parks this client at a canonical join point.
        /// </summary>
        /// <remarks>
        /// The park is the epoch, not a flag: ClientSessionSlot.Begin already
        /// skips every tick whose epoch is not Gameplay, so moving to
        /// ReloadingAtJoinPoint stops the tick loop with no new code on the
        /// tick path at all.
        ///
        /// The shared reload channel normally transfers and validates the
        /// artifact before this marker can execute. The marker handler checks
        /// LastReloadedSnapshotGeneration and treats that exact completed
        /// reload as satisfied. A newly admitted client has also loaded it.
        ///
        /// Reaching this fallback means no matching artifact was loaded. Park
        /// the epoch and reject the handler, preserving the failure boundary
        /// instead of executing a marker against an unverified native world.
        /// </remarks>
        public string BeginJoinPointReload(
            CanonicalJoinPointIdentity joinPoint)
        {
            if (joinPoint == null) throw new ArgumentNullException(nameof(joinPoint));
            ClientEpochBinding binding = Epoch.Binding;
            if (binding == null)
                return "the client epoch is not bound";
            if (Epoch.State != ClientEpochState.Gameplay)
                return "the client epoch is " + Epoch.State
                    + " rather than Gameplay, so it is not a live peer of this"
                    + " join point";
            ClientStepResult parked = Epoch.Transition(
                binding,
                ClientEpochState.Gameplay,
                ClientEpochState.ReloadingAtJoinPoint);
            if (parked.Status != ClientStepStatus.Accepted)
                return "the client epoch refused to park at the join point: "
                    + parked.Detail;
            Diagnostics.ProductionLog.Log(
                "[join-point] client parked at tick " + joinPoint.JoinPointTick
                + "; awaiting the artifact for snapshot generation "
                + joinPoint.SnapshotGeneration + ".");
            return "no artifact for snapshot generation "
                + joinPoint.SnapshotGeneration
                + " has been transferred to this client";
        }

        public void ReleaseCheckpoint()
        {
            try
            {
                CheckpointCoordinator.ReleaseCheckpoint();
            }
            finally
            {
                if (!CommandPlane.IsTerminal)
                    Terminate("Client session checkpoint was released.");
            }
        }

        private static void RequireTransition(WorldLoadTransitionResult result)
        {
            if (result == null || !result.Succeeded)
                throw new InvalidOperationException(
                    result?.Failure ?? "Client world-load transition returned no result.");
        }

        private void BeginTailReplay()
        {
            RequireTransition(_worldLoadFence.AdvanceToTailReplay());
            ClientStepResult replaying = _tail.BeginReplay();
            if (replaying.Status != ClientStepStatus.Accepted)
                throw new InvalidOperationException(replaying.Detail);
            if (!_tailBuffer.TryBind(_tail, _decoder, CommandPlane))
                throw new InvalidOperationException(
                    "tail buffer could not bind after client world validation.");
            PrepareReadyOnceTailIsComplete();
        }

        /// <summary>
        /// Sends the Ready proof the moment the tail target is covered.
        /// </summary>
        /// <remarks>
        /// Nothing else does. The host skips a peer at the Loading stage in
        /// FreezeLiveEgress, so no authority frame can arrive between the
        /// backlog and Ready -- the target is therefore reached inside
        /// ReplayJournalBacklog or not at all, and this is the one point at
        /// which Ready is both due and valid. Called earlier it returns
        /// Terminal, which is why the previous attempt to drive it from the
        /// frame ticker was taken back out.
        /// </remarks>
        private void PrepareReadyOnceTailIsComplete()
        {
            if (!_tail.TargetReached)
            {
                Diagnostics.ProductionLog.LogWarning(
                    "[tail-replay] the tail target was not reached, so Ready is"
                    + " not due; this join cannot complete.");
                return;
            }
            TryPrepareAndAcknowledgeReady();
        }

        /// <summary>
        /// Answers the host's Ready preparation, once both halves are in hand:
        /// the tail target covered locally, and the host's ReadyPrepared with
        /// the commit token this client must echo.
        /// </summary>
        /// <remarks>
        /// Either can land first -- the host prepares while the joiner is still
        /// loading -- so both arrival points call this and it does nothing
        /// until both are true.
        /// </remarks>
        private void TryPrepareAndAcknowledgeReady()
        {
            ReadyPreparedMessage prepared;
            lock (_loadGate)
            {
                if (_readyAcknowledged || _readyPrepared == null
                    || !_tail.TargetReached)
                    return;
                prepared = _readyPrepared;
                _readyAcknowledged = true;
            }
            ClientStepResult result = PrepareReadyWithToken(prepared.Token);
            if (result.IsFailure)
            {
                string detail = "Ready preparation failed after tail replay: "
                    + result.Detail;
                Diagnostics.ProductionLog.LogError("[ready] " + detail);
                Terminate(detail);
                return;
            }
            ImmutablePayload encoded = _readyAckCodec.Encode(
                new ReadyPreparedAck(
                    prepared.Proof, prepared.Revision, prepared.Token));
            if (!_readyTransport.TrySend(encoded))
            {
                const string detail =
                    "the Ready acknowledgement could not be sent to the host.";
                Diagnostics.ProductionLog.LogError("[ready] " + detail);
                Terminate(detail);
                return;
            }
            Diagnostics.ProductionLog.Log(
                "[ready] prepared and acknowledged; awaiting the host's"
                + " committed handoff.");
        }

        public bool TryReceiveReadyPrepared(ReadyPreparedMessage message)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            lock (_loadGate)
            {
                if (_readyPrepared != null)
                    return _readyPrepared.Token.Equals(message.Token);
                _readyPrepared = message;
            }
            Diagnostics.ProductionLog.Log(
                "[ready] the host's preparation arrived; tailReached="
                + _tail.TargetReached + ".");
            TryPrepareAndAcknowledgeReady();
            return true;
        }

        /// <summary>
        /// Feeds the frames that rode in with the snapshot, which carry this
        /// client from its snapshot anchor to the tail target it was admitted
        /// against. Live egress starts only past that target, so without them a
        /// joiner sits in ReplayingTail forever.
        /// </summary>
        private void ReplayJournalBacklog()
        {
            IReadOnlyList<ImmutablePayload> frames = _journalBacklog.Take();
            if (frames.Count == 0) return;
            var binding = new AuthorityReceiveBinding(
                Epoch.Binding.Lease.Connection,
                Epoch.Binding.Lease.CapabilityId);
            int replayed = 0;
            foreach (ImmutablePayload frameBytes in frames)
            {
                if (!_decoder.Envelope.TryDecode(
                        frameBytes,
                        out CanonicalAuthorityEnvelope envelope,
                        out string failure)
                    || envelope == null)
                {
                    // The continuation's own handler reports only the exception
                    // type, so the reason has to be logged where it is known.
                    string detail = "journal backlog frame " + replayed + " of "
                        + frames.Count + " did not decode: " + failure;
                    Diagnostics.ProductionLog.LogError("[tail-replay] " + detail);
                    Terminate(detail);
                    throw new InvalidOperationException(detail);
                }
                if (!_tailBuffer.TryReceive(envelope, frameBytes, binding))
                {
                    string detail = "journal backlog frame " + replayed + " of "
                        + frames.Count + " (ordinal " + envelope.FrameOrdinal
                        + ") was rejected during tail replay.";
                    Diagnostics.ProductionLog.LogError("[tail-replay] " + detail);
                    throw new InvalidOperationException(detail);
                }
                replayed++;
            }
            Diagnostics.ProductionLog.Log(
                "[tail-replay] replayed " + replayed + " of " + frames.Count
                + " journal backlog frame(s); targetReached="
                + _tail.TargetReached + ".");
        }

		public ClientRuntimeStatus ReadStatus()
		{
			ClientEpochState state = Epoch.State;
			ConnectionGeneration? connectionGeneration = Epoch.Binding?.Lease
				.Connection.ConnectionGeneration;
			return new ClientRuntimeStatus(
				state,
				CanonicalGeneration,
				connectionGeneration,
				state == ClientEpochState.Terminal || CommandPlane.IsTerminal);
		}
    }

    public interface IClientSessionBoundary
    {
        void Bind(ClientSessionRuntime runtime);
        void Reset();
        void ReleaseCheckpoint();
    }

    public sealed class ClientSessionSlot
        : IClientCommandPlane,
          ISimulationLoopSink,
          IClientSessionBoundary,
          IClientRuntimeStatusSource
    {
        private readonly object _gate = new object();
        private ClientSessionRuntime _runtime;
        private ReadyPreparedMessage _pendingReadyPrepared;
        private ClientSessionRuntime _checkpointOwner;
        private ClientSessionRuntime _leaseRuntime;
        private SimulationTickLease _activeLease;
        private SimulationTickLease _staleLease;

        public void Bind(ClientSessionRuntime runtime)
        {
            if (runtime == null)
                throw new ArgumentNullException(nameof(runtime));
            ReadyPreparedMessage pending;
            lock (_gate)
            {
                if (_runtime != null || _staleLease != null)
                    throw new InvalidOperationException(
                        "A client runtime or stale native lease is still active.");
                if (_checkpointOwner != null)
                {
                    if (!_checkpointOwner.CheckpointIdentity.ExactlyEquals(
                            runtime.CheckpointIdentity))
                        _checkpointOwner.ReleaseCheckpoint();
                }
                _checkpointOwner = runtime;
                _runtime = runtime;
                pending = _pendingReadyPrepared;
                _pendingReadyPrepared = null;
            }
            // The host opens the Ready handoff the moment it admits this peer,
            // so its preparation routinely lands while the world is still
            // loading and there is no runtime to route it to. Held above and
            // handed over here; the runtime does nothing with it until the tail
            // is covered.
            if (pending != null)
                runtime.TryReceiveReadyPrepared(pending);
        }

		public void Reset()
        {
            ClientSessionRuntime retired;
            lock (_gate)
            {
                retired = _runtime;
                _runtime = null;
                // Session-scoped, so it dies with the session. Carrying it into
                // the next one would answer "how long since contact?" with the
                // previous session's silence -- a confident wrong answer on the
                // one field a joiner reads to find out whether it is alone.
                _lastAuthorityFrameAtMs = -1;
                if (_activeLease != null)
                    _staleLease = _activeLease;
                _activeLease = null;
                _leaseRuntime = null;
                if (retired != null)
                {
                    _checkpointOwner = retired;
					retired.Terminate("Client session boundary was reset.");
                }
            }
		}

        public void ReleaseCheckpoint()
        {
            lock (_gate)
            {
                ClientSessionRuntime owner = _runtime ?? _checkpointOwner;
                _runtime = null;
                if (_activeLease != null)
                    _staleLease = _activeLease;
                _activeLease = null;
                _leaseRuntime = null;
                _checkpointOwner = null;
                try
                {
                    owner?.ReleaseCheckpoint();
                }
                catch
                {
                    _checkpointOwner = owner;
                    throw;
                }
            }
        }

		public ClientRuntimeStatus ReadStatus()
		{
			lock (_gate)
				return _runtime == null
					? ClientRuntimeStatus.Unbound
					: _runtime.ReadStatus();
		}

        public bool TryReceiveAuthorityEnvelope(
            CanonicalAuthorityEnvelope envelope,
            ImmutablePayload exactEnvelopeBytes,
            AuthorityReceiveBinding binding)
        {
            lock (_gate)
            {
                if (_runtime == null
                    || !_runtime.TryReceiveAuthorityEnvelope(
                        envelope, exactEnvelopeBytes, binding))
                    return false;
                _lastAuthorityFrameAtMs = _authorityClock.ElapsedMilliseconds;
                return true;
            }
        }

        /// <summary>
        /// Milliseconds since an authority frame last landed, or null when
        /// none has in this session.
        /// </summary>
        /// <remarks>
        /// The only honest local answer to "am I still in this session?".
        /// Pending-tick count cannot answer it: it counts frames that arrived,
        /// so a client receiving nothing reads zero pending and looks perfectly
        /// healthy, which is exactly how one sat frozen for nine minutes on
        /// 2026-08-30 reporting ClientLive with no fault. RimWorld Multiplayer
        /// gets the same answer the other way round, from a server clock it
        /// broadcasts; that needs a wire change, and this needs none.
        ///
        /// Stamped only on a frame this client accepted, so a rejected or
        /// malformed envelope cannot pass for contact.
        /// </remarks>
        public long? ReadMillisecondsSinceAuthorityFrame()
        {
            lock (_gate)
            {
                if (_runtime == null || _lastAuthorityFrameAtMs < 0) return null;
                return Math.Max(
                    0, _authorityClock.ElapsedMilliseconds - _lastAuthorityFrameAtMs);
            }
        }

        private readonly System.Diagnostics.Stopwatch _authorityClock
            = System.Diagnostics.Stopwatch.StartNew();
        private long _lastAuthorityFrameAtMs = -1;

        public bool TryReceiveReadyCommitted(
            AuthorityReceiveBinding binding,
            ImmutablePayload canonicalMessageBytes)
        {
            lock (_gate)
                return _runtime != null
                    && _runtime.TryReceiveReadyCommitted(
                        binding,
                        canonicalMessageBytes);
        }

        public bool TryReceiveReadyPrepared(ReadyPreparedMessage message)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            lock (_gate)
            {
                if (_runtime == null)
                {
                    // Retained rather than refused: the host prepares at
                    // admission and this arrives minutes before the world
                    // finishes loading. Bind hands it over.
                    _pendingReadyPrepared = message;
                    return true;
                }
            }
            return _runtime.TryReceiveReadyPrepared(message);
        }

        /// <summary>
        /// Fills the native plan slot for the next tick this client owes.
        /// </summary>
        /// <remarks>
        /// Driven from Game.Update, because the native SimEveryTick path
        /// demands an armed plan before it will call into the simulation loop
        /// at all -- arming from inside that loop is one step too late and the
        /// joiner throws "a generation simulation requires its exact armed
        /// native plan" every frame instead of ticking.
        /// </remarks>
        public void ArmNextPendingTick()
        {
            ClientSessionRuntime runtime;
            lock (_gate) runtime = _runtime;
            if (runtime?.Epoch.State == ClientEpochState.ReloadingAtJoinPoint)
                return;
            runtime?.CommandPlane.Simulator.ArmNextPendingTick();
        }

        /// <summary>
        /// This client's last applied tick receipt, or null, for diagnostics.
        /// </summary>
        public AppliedSimulationReceipt ReadAppliedReceipt()
        {
            lock (_gate)
                return _runtime?.CommandPlane.Simulator.AppliedReceipt;
        }

        /// <summary>
        /// Ticks received but not applied, or -1 when nothing is bound. The
        /// host reads this through the pace report to decide whether it may
        /// keep ticking.
        /// </summary>
        public int ReadPendingTickCount()
        {
            lock (_gate)
                return _runtime?.CommandPlane.Simulator.PendingTickCount ?? -1;
        }

        /// <summary>
        /// How far this client's receive cursor has advanced, or null.
        /// </summary>
        public JournalPrefixCommitment ReadReceivedCommitment()
        {
            lock (_gate)
                return _runtime?.CommandPlane.ReceivedCommitment;
        }

        public ClientStepResult PrepareReady()
        {
            lock (_gate)
                return RequireRuntime().PrepareReady();
        }

        public void EnterTerminal(string detail)
        {
            ClientSessionRuntime runtime;
            lock (_gate)
                runtime = _runtime;
            runtime?.Terminate(detail);
        }

        private ClientSessionRuntime RequireRuntime()
            => _runtime ?? throw new InvalidOperationException(
                "No  client session is bound.");

        internal ClientSessionRuntime ReadRuntimeForSharedReload()
        {
            lock (_gate) return _runtime;
        }

        public SimulationTickStart Begin(NativeSimulationInvocation invocation)
        {
            if (invocation == null)
                throw new ArgumentNullException(nameof(invocation));
            lock (_gate)
            {
                if (_runtime == null)
                    return new SimulationTickStart.Skip();
                if (_runtime.Epoch.State != ClientEpochState.Gameplay)
                    return new SimulationTickStart.Skip();
                SimulationTickStart start = _runtime.SimulationLoop.Begin(invocation);
                if (start is SimulationTickStart.Execute execute)
                {
                    if (_activeLease != null)
                        throw new InvalidOperationException(
                            "A client simulation lease is already active.");
                    _activeLease = execute.Lease;
                    _leaseRuntime = _runtime;
                }
                return start;
            }
        }

        public void Complete(SimulationTickLease lease)
        {
            lock (_gate)
            {
                if (ConsumeStale(lease))
                    return;
                ClientSessionRuntime runtime = RequireActive(lease);
                try { runtime.SimulationLoop.Complete(lease); }
                finally { ClearActive(); }
            }
        }

        public void Abort(SimulationTickLease lease, Exception error)
        {
            if (error == null)
                throw new ArgumentNullException(nameof(error));
            lock (_gate)
            {
                if (ConsumeStale(lease))
                    return;
                ClientSessionRuntime runtime = RequireActive(lease);
                try { runtime.SimulationLoop.Abort(lease, error); }
                finally { ClearActive(); }
            }
        }

        private bool ConsumeStale(SimulationTickLease lease)
        {
            if (lease == null)
                throw new ArgumentNullException(nameof(lease));
            if (!ReferenceEquals(lease, _staleLease))
                return false;
            _staleLease = null;
            return true;
        }

        private ClientSessionRuntime RequireActive(SimulationTickLease lease)
        {
            if (_leaseRuntime == null || !ReferenceEquals(lease, _activeLease)
                || !ReferenceEquals(
                    lease.NativeStepPlan,
                    _activeLease.NativeStepPlan))
                throw new InvalidOperationException(
                    "Simulation lease does not belong to the active client session.");
            return _leaseRuntime;
        }

        private void ClearActive()
        {
            _activeLease = null;
            _leaseRuntime = null;
        }
    }
}
