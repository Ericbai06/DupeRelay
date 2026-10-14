using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Host.Journal;
using ONI_Together.Multiplayer.Host.Simulation;
using ONI_Together.Multiplayer.Host.Transport;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.Host
{

    public sealed partial class HostAuthorityCoordinator
        : IHostSimulationTickAuthority, IHostTickHoldGate
    {
        private readonly AuthorityTransactionGate _gate = new AuthorityTransactionGate();
        private readonly HostAuthorityConfiguration _configuration;
        private readonly HostAuthorityPorts _ports;
        private readonly HostAuthoritySeed _seed;
        private readonly HostAuthorityLifecycleBinding _lifecycleBinding;
        private readonly CommandAdmissionService _admission;
        private readonly CommandSequencer _sequencer;
        private readonly HostTickScheduler _scheduler;
        private readonly AuthoritativeCommandJournal _journal;
        private readonly AuthorityFrameFactory _frames;
        private readonly HostAuthorityCausalOutcomeCodec _causalOutcomeCodec;
        private readonly HostPeerAuthorityLeaseLedger _leases;
        private readonly AuthorityEgressTransaction _egress;
        private readonly HostReadyHandoffService _ready;
        private readonly CanonicalCutCoordinator _cut;
        private readonly Simulation.HostPeerProgressLedger _peerProgress
            = new Simulation.HostPeerProgressLedger();
        private readonly AuthorityTerminalFence _terminalFence = new AuthorityTerminalFence();
        private readonly Dictionary<CausalCommitmentId, CausalCommitRecord> _causal
            = new Dictionary<CausalCommitmentId, CausalCommitRecord>();
        private bool _terminal;
        private bool _terminalTeardownIssued;
        private FrozenTickBucket _activeTick;
        private HostTickHandle _activeTickHandle;
        private AppliedSimulationReceipt _hostAppliedReceipt;
        private HostWorldActivationRecord _hostActivation;

        public bool ShouldHoldTicks
        {
            get
            {
                lock (_gate.SyncRoot)
                    return _terminal
                        || _cut.ShouldHoldTicks
                        || HoldForJoiningPeerLocked()
                        || HoldForDrowningPeerLocked();
            }
        }

        /// <summary>
        /// Records what a live client says about its own pace.
        /// </summary>
        internal void RecordPeerProgress(
            Common.Session.ClientProgressReport progress)
        {
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            long tick;
            lock (_gate.SyncRoot) tick = _scheduler.CurrentTick;
            _peerProgress.Record(progress, tick);
        }

        /// <summary>
        /// Retires everything the host was holding for a peer whose carrier is
        /// gone.
        /// </summary>
        /// <remarks>
        /// Nothing used to run when a peer left. Its lease stayed at Live, so
        /// every published frame went on reserving egress for it and its
        /// accepted-commitment map grew a row per frame forever; its pace
        /// report stayed in the ledger and went on ageing, and once the
        /// extrapolation crossed the drowning threshold it stopped the session
        /// for a machine that was no longer there. Both are per-connection
        /// records with nothing to protect once the connection is gone -- a
        /// peer that comes back is admitted afresh under a new lease, which is
        /// what every join already does.
        ///
        /// Tolerant by construction: it is called from a transport callback for
        /// peers this generation may never have admitted, and losing a peer is
        /// not a reason to fail a session.
        /// </remarks>
        internal void RetirePeer(LogicalPeerId peer)
        {
            if (peer == null) return;
            bool released;
            lock (_gate.SyncRoot)
                released = _leases.ReleasePeer(peer);
            // Unconditional, and not only when a lease was released: a peer
            // admitted far enough to report its pace but not far enough to hold
            // a lease would otherwise leave the report behind.
            _peerProgress.Forget(peer);
            if (released)
                Diagnostics.ProductionLog.Log(
                    "[peer-departure] retired the authority lease and pace"
                    + " report for peer " + peer.Value + "; it left.");
        }

        /// <summary>
        /// The pace the slowest live peer allows, for the tick pacer.
        /// </summary>
        public Simulation.HostPeerPacing ReadPeerPacing()
        {
            long tick;
            lock (_gate.SyncRoot) tick = _scheduler.CurrentTick;
            return _peerProgress.ReadPacing(tick);
        }

        private Simulation.HostPeerPacing _lastPacing;
        private bool _drowningHoldAnnounced;

        /// <summary>
        /// Stands still while any live peer is too far behind to catch up.
        /// </summary>
        /// <remarks>
        /// This is the mechanism RimWorld Multiplayer uses to keep a session
        /// together: the authoritative clock simply does not advance while a
        /// player is drowning. Without it the host ran at whatever speed its own
        /// game asked for -- fast-forward is three times normal -- and a slower
        /// peer fell behind by tens of ticks a second until its pending ledger
        /// overflowed and terminated it, about sixteen seconds after the button
        /// was pressed.
        /// </remarks>
        /// <summary>
        /// Gives up on peers that have gone silent, and says so.
        /// </summary>
        /// <remarks>
        /// The hold above is unbounded on purpose -- a peer that stops
        /// reporting only grows more overdue -- so something has to end it, and
        /// this is that something. It is deliberately the noisy path: the host
        /// resuming alone is a decision with a name and a log line, not a
        /// timeout that quietly reopened the gate. Every earlier version of
        /// this ended the same hold by pretending the peer had no opinion,
        /// which is how a client sat frozen for nine minutes while the host ran
        /// two thousand ticks past it with nothing on either screen to say so.
        /// </remarks>
        private void RetireUnresponsivePeersLocked(Simulation.HostPeerPacing pacing)
        {
            foreach (Common.Session.LogicalPeerId peer in pacing.Unresponsive)
            {
                Diagnostics.ProductionLog.LogWarning(
                    "[peer-pace] peer " + peer.Value + " has reported nothing for "
                    + Simulation.HostPeerProgressLedger
                        .PeerSilenceRemovalMilliseconds / 1000
                    + "s; retiring it and resuming without it. It was last seen "
                    + pacing.WorstTicksBehind + " ticks behind.");
                RetirePeer(peer);
            }
            _drowningHoldAnnounced = false;
        }

        private bool HoldForDrowningPeerLocked()
        {
            Simulation.HostPeerPacing pacing =
                _peerProgress.ReadPacing(_scheduler.CurrentTick);
            if (pacing.AnyUnresponsive)
            {
                RetireUnresponsivePeersLocked(pacing);
                // Re-read: the retirement emptied their entries, and the answer
                // this method returns has to describe the session that is left,
                // not the one that included a peer it has just given up on.
                pacing = _peerProgress.ReadPacing(_scheduler.CurrentTick);
            }
            _lastPacing = pacing;
            Diagnostics.RuntimeTelemetry.NotePeerLag(
                pacing.HasReports ? pacing.WorstTicksBehind : -1);
            if (pacing.MayAdvance)
            {
                if (_drowningHoldAnnounced)
                {
                    Diagnostics.ProductionLog.Log(
                        "[peer-pace] every peer is back within reach; host ticks"
                        + " resume.");
                    _drowningHoldAnnounced = false;
                }
                return false;
            }
            if (!_drowningHoldAnnounced)
            {
                _drowningHoldAnnounced = true;
                Diagnostics.ProductionLog.Log(
                    "[peer-pace] holding host ticks: "
                    + (pacing.AnyDrowning
                        ? "these peers are too far behind: "
                            + string.Join(", ", pacing.Drowning)
                        : "no peer is keeping up")
                    + " (worst " + pacing.WorstTicksBehind + " ticks behind).");
            }
            return true;
        }

        /// <summary>
        /// How long the host will stand still for one joining peer.
        /// </summary>
        /// <remarks>
        /// Nothing moves a lease to Terminal when a carrier drops -- a host peer
        /// disconnect only unregisters the carrier -- so a joiner that dies
        /// mid-load would otherwise hold the host's world frozen for the rest of
        /// the session. The budget is far longer than an observed world load
        /// (about two minutes) and only decides what happens when a join never
        /// finishes.
        ///
        /// It is a backstop, not the deadline anyone waits out: the joiner's own
        /// material deadline in ProductionSessionActivationOwner is the clock
        /// that ends this on the failure that produced it, because the joiner is
        /// the side that knows it was admitted and given nothing. This one
        /// exists for the joiner that stops existing without disconnecting,
        /// which no clock on that machine can report.
        /// </remarks>
        private static readonly TimeSpan JoiningPeerTickHoldBudget
            = TimeSpan.FromMinutes(12);
        private System.Diagnostics.Stopwatch _joiningHold;
        private IReadOnlyList<LogicalPeerId> _joiningHeldFor;

        /// <summary>
        /// Holds the host's ticks for an admitted peer that is still loading,
        /// on a bounded budget that ends by dropping that peer.
        /// </summary>
        /// <remarks>
        /// Both halves of this were defects a two-machine run produced. The
        /// budget used to expire into nothing but a warning and a resume: the
        /// lease stayed at Loading forever, so HasJoiningPeer stayed true, every
        /// later tick re-entered the expired branch, and the peer was never
        /// dropped and never told. And the resume line said "every admitted peer
        /// is live" whatever ended the hold -- including a joiner that gave up
        /// and left, which is exactly how it ended twice in the log this was
        /// written from. A wait with no deadline and a wait that lies about its
        /// outcome are the same defect wearing two faces.
        /// </remarks>
        private bool HoldForJoiningPeerLocked()
        {
            IReadOnlyList<LogicalPeerId> joining = _leases.JoiningPeers;
            if (joining.Count == 0)
            {
                if (_joiningHold != null)
                    Diagnostics.ProductionLog.Log(
                        "[join-hold] " + DescribeHoldOutcomeLocked()
                        + "; host ticks resume.");
                _joiningHold = null;
                _joiningHeldFor = null;
                return false;
            }
            if (_joiningHold == null)
            {
                _joiningHold = System.Diagnostics.Stopwatch.StartNew();
                _joiningHeldFor = joining;
                Diagnostics.ProductionLog.Log(
                    "[join-hold] holding host ticks while an admitted peer loads"
                    + " the world; every frame appended now would be one it can"
                    + " never be sent.");
                return true;
            }
            if (_joiningHold.Elapsed <= JoiningPeerTickHoldBudget)
                return true;
            // Only the peers this hold began for. A joiner admitted part-way
            // through someone else's hold has not had a budget of its own, and
            // telling it that it "was admitted twelve minutes ago" would be the
            // same kind of false statement the resume line was fixed for.
            bool dropped = false;
            foreach (LogicalPeerId peer in joining)
            {
                if (!WasHeldForLocked(peer)) continue;
                Diagnostics.ProductionLog.LogWarning(
                    "[join-hold] peer " + peer.Value + " was admitted "
                    + JoiningPeerTickHoldBudget.TotalMinutes + " minutes ago and"
                    + " never went live; the host is dropping it and resuming"
                    + " without it.");
                _leases.ReleasePeer(peer);
                _peerProgress.Forget(peer);
                dropped = true;
            }
            _joiningHold = null;
            _joiningHeldFor = null;
            IReadOnlyList<LogicalPeerId> remaining = _leases.JoiningPeers;
            if (remaining.Count == 0) return false;
            // Someone admitted later is still loading, so the hold goes on for
            // them on a budget of their own rather than releasing frames they
            // could never be sent.
            if (!dropped)
                Diagnostics.ProductionLog.LogWarning(
                    "[join-hold] the budget ran out with nobody left from the"
                    + " hold that started it; the joiners still loading get a"
                    + " hold of their own.");
            _joiningHold = System.Diagnostics.Stopwatch.StartNew();
            _joiningHeldFor = remaining;
            return true;
        }

        private bool WasHeldForLocked(LogicalPeerId peer)
        {
            if (_joiningHeldFor == null) return false;
            foreach (LogicalPeerId held in _joiningHeldFor)
                if (held.Equals(peer)) return true;
            return false;
        }

        /// <summary>
        /// Why the hold ended, told apart by whether the peers it was held for
        /// still hold a lease.
        /// </summary>
        private string DescribeHoldOutcomeLocked()
        {
            if (_joiningHeldFor == null || _joiningHeldFor.Count == 0)
                return "no peer is joining any more";
            int live = 0;
            var gone = new List<string>();
            foreach (LogicalPeerId peer in _joiningHeldFor)
            {
                if (_leases.ContainsPeer(peer)) live++;
                else gone.Add(peer.Value);
            }
            if (gone.Count == 0) return "every admitted peer is live";
            return live == 0
                ? "the joining peer left before it went live: "
                    + string.Join(", ", gone)
                : "some admitted peers went live and these left before they did: "
                    + string.Join(", ", gone);
        }

        public bool IsCanonicalLive
        {
            get
            {
                lock (_gate.SyncRoot)
                    return _cut.IsLive;
            }
        }

        public bool IsCanonicalRestoreScheduled
        {
            get
            {
                lock (_gate.SyncRoot)
                    return _cut.IsRestoreScheduled;
            }
        }

        public ICanonicalControlExecutionSink CanonicalControlExecution
            => _cut;

        internal void BindCanonicalControlExecution(
            CanonicalControlExecutionSlot controlExecution)
        {
            if (controlExecution == null)
                throw new ArgumentNullException(nameof(controlExecution));
            _cut.BindControlExecution(controlExecution);
        }

        public HostAuthorityCoordinator(
            HostAuthorityConfiguration configuration,
            HostAuthorityPorts ports,
            HostAuthoritySeed seed)
        {
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            _ports = ports ?? throw new ArgumentNullException(nameof(ports));
            _seed = seed ?? throw new ArgumentNullException(nameof(seed));
            _lifecycleBinding = ports.LifecycleBindings.Require(
                seed.Position.CanonicalGeneration);
            try
            {
                lock (_gate.SyncRoot)
                {
                    ValidateSeedConfiguration(_configuration, _seed);
                    RestoredAuthorityState restored = RestoreRuntimeLocked();
                    _hostAppliedReceipt = restored.HostAppliedReceipt;
                    _admission = restored.Admission;
                    _sequencer = restored.Sequencer;
                    _scheduler = restored.Scheduler;
                    _journal = restored.Journal;
                    _frames = restored.Frames;
                    _causalOutcomeCodec = restored.CausalOutcomeCodec;
                    _leases = restored.Leases;
                    _egress = restored.Egress;
                    _ready = restored.Ready;
                    _cut = restored.Cut;
                    _sessionAdmission = restored.SessionAdmission;
                    _nextNativeOrdinal = restored.NativeAuthorityOrdinal;
                    RestoreCausalCommitments(seed.CausalCommitments);
                }
            }
            catch (HostAuthorityTerminalException exception)
            {
                TerminalizeOutsideGate(exception);
                throw;
            }
            catch (Exception exception)
            {
                var terminal = new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.InvalidStateTransition,
                    "Persisted host authority state could not restore: "
                    + exception.Message,
                    exception);
                TerminalizeOutsideGate(terminal);
                throw terminal;
            }
        }

        public AuthorityProposalOutcome CommitProposal(TrustedProposalIngress proposal)
        {
            if (proposal == null) throw new ArgumentNullException(nameof(proposal));
            try
            {
                var handoffs = new List<AuthorityDispatchHandoff>();
                AuthorityProposalOutcome outcome;
                lock (_gate.SyncRoot)
                    outcome = CommitProposalLocked(proposal, handoffs);
                DispatchOutsideGate(handoffs);
                return outcome;
            }
            catch (HostAuthorityTerminalException exception) { TerminalizeOutsideGate(exception); throw; }
        }

        public void TerminateSession()
        {
            bool notify;
            lock (_gate.SyncRoot)
            {
                MarkTerminal();
                _activeTick = null;
                _activeTickHandle = null;
                notify = !_terminalTeardownIssued;
                _terminalTeardownIssued = true;
            }
            // Nothing paces a session that is over.
            _peerProgress.Clear();
            _cut.ReleaseControlExecution();
            if (notify)
                _ports.Publication.Terminal.TeardownClosedGeneration(
                    _lifecycleBinding);
        }

        public ReadyPreparedMessage PrepareReady(ReadyPreparationRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            try
            {
                HostReadyPreparedAction action;
                AuthorityDispatchHandoff handoff;
                lock (_gate.SyncRoot)
                {
                    EnsureActive();
                    CanonicalSnapshot snapshot = _cut.Published
                        ?? throw new HostAuthorityTerminalException(
                            HostAuthorityFailureCode.InvalidStateTransition,
                            "Ready cannot prepare before the canonical cut is published.");
                    action = _ready.Prepare(
                        request,
                        snapshot,
                        _hostAppliedReceipt,
                        _journal.Head.Commitment);
                    handoff = CommitEgressUnderGate(action.Egress);
                }
                DispatchOutsideGate(new[] { handoff });
                return action.Message;
            }
            catch (HostAuthorityTerminalException exception) { TerminalizeOutsideGate(exception); throw; }
        }

        public ReadyHandoffRecord AcknowledgeReady(ReadyPreparedAck acknowledgement)
        {
            if (acknowledgement == null)
                throw new ArgumentNullException(nameof(acknowledgement));
            try
            {
                lock (_gate.SyncRoot)
                {
                    EnsureActive();
                    return _ready.Acknowledge(acknowledgement).Ready;
                }
            }
            catch (HostAuthorityTerminalException exception) { TerminalizeOutsideGate(exception); throw; }
        }

        public ReadyCommittedMessage CommitReady(ReadyPreparedAck acknowledgement)
        {
            if (acknowledgement == null)
                throw new ArgumentNullException(nameof(acknowledgement));
            try
            {
                HostReadyCommitAction action;
                AuthorityDispatchHandoff handoff;
                IReadOnlyList<AuthorityDispatchHandoff> catchUp;
                lock (_gate.SyncRoot)
                {
                    EnsureActive();
                    action = _ready.Commit(
                        acknowledgement,
                        _journal.Head.Commitment);
                    // After the acknowledgement is validated and before the
                    // promotion. The promotion is what moves this peer's tail
                    // cursor onto the journal head, and every frame appended
                    // while it was Loading is one FreezeLiveEgress skipped, so
                    // without this the stamp asserts a hand-over that never
                    // happened.
                    catchUp = ReserveJoinCatchUpUnderGate(
                        _leases.Read(acknowledgement.Proof.Peer));
                    using (PreparedAuthorityEgress prepared = _egress.Reserve(
                        action.Egress))
                    {
                        action.CommitLeaseAfterReservationUnderGate(
                            _gate,
                            prepared);
                        handoff = _egress.CommitResponsibilityUnderGate(prepared);
                    }
                }
                DispatchOutsideGate(new[] { handoff });
                // After ReadyCommitted and never before: the joiner replays its
                // snapshot backlog inside that message's own handler, so a frame
                // that arrived first would be applied against a receive cursor
                // still sitting on the snapshot anchor.
                DispatchOutsideGate(catchUp);
                return action.Message;
            }
            catch (HostAuthorityTerminalException exception) { TerminalizeOutsideGate(exception); throw; }
        }

        private AuthorityDispatchHandoff PublishTickStart(
            FrozenTickBucket frozen,
            out AuthorityFrame startFrame)
        {
            EnsureActive();
            if (frozen == null) throw new ArgumentNullException(nameof(frozen));
            AuthorityFrameSubmission start = _frames.CreateTickStart(frozen.Start,
                _configuration.Codecs.TickStart.Encode(frozen.Start));
            AuthorityDispatchHandoff handoff = Publish(
                start,
                () => _scheduler.CommitStart(frozen));
            startFrame = start.Frame;
            return handoff;
        }

        private HostTickCompletionOutcome PublishTickCompletion(
            FrozenTickBucket frozen,
            ImmutableDigest stateHash,
            out AuthorityDispatchHandoff handoff)
        {
            EnsureActive();
            TickCompletionFrame completion = _scheduler.CreateCompletion(
                frozen, stateHash, _journal.Head.Commitment);
            GameBridge.Simulation.StateHashCollector.TryFindAuthoritySeal(
                completion.CanonicalGeneration, completion.Tick, completion.LastExecutedSequence, out var correctionSeal);
            if (correctionSeal != null)
                completion = new TickCompletionFrame(completion.CanonicalGeneration, completion.Tick,
                    completion.LastExecutedSequence, completion.StateHash, completion.RequiredJournalCommitment,
                    completion.SchedulerVersion, completion.RandomAlgorithmVersion, correctionSeal);
            AuthorityFrameSubmission submission = _frames.CreateTickCompletion(completion,
                _configuration.Codecs.TickCompletion.Encode(completion));
            AppliedSimulationReceipt receipt = new AppliedSimulationReceipt(LogicalPeerId.HostSystem,
                completion.CanonicalGeneration, completion.Tick, completion.LastExecutedSequence,
                completion.StateHash, completion.RequiredJournalCommitment);
            handoff = Publish(
                submission,
                () => _scheduler.CommitCompletion(frozen));
            _hostAppliedReceipt = receipt;
            return new HostTickCompletionOutcome(completion, submission.Frame, receipt);
        }

        private AuthorityDispatchHandoff Publish(
            AuthorityFrameSubmission submission,
            System.Action afterAppend)
        {
            if (submission == null) throw new ArgumentNullException(nameof(submission));
            if (afterAppend == null) throw new ArgumentNullException(nameof(afterAppend));
            IReadOnlyList<AuthorityEgressLeaseClaim> claims = _leases.FreezeLiveEgress();
            using (PreparedAuthorityEgress prepared = _egress.Reserve(
                new AuthorityEgressRequest(submission.Frame.CanonicalBytes, claims)))
            {
                _journal.Append(submission);
                try
                {
                    afterAppend();
                    // The journal append is the canonical publication; only
                    // after it may the peer tail cursors move, and they move
                    // for exactly the leases whose outbox is about to take
                    // responsibility for these bytes.
                    _leases.RecordTailAccepted(
                        prepared.Request.FrozenRemoteLiveLeases,
                        submission.Frame);
                    return _egress.CommitResponsibilityUnderGate(prepared);
                }
                catch
                {
                    MarkTerminal();
                    throw;
                }
            }
        }

        private AuthorityDispatchHandoff CommitEgressUnderGate(
            AuthorityEgressRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            using (PreparedAuthorityEgress prepared = _egress.Reserve(request))
                return _egress.CommitResponsibilityUnderGate(prepared);
        }

        private void DispatchOutsideGate(
            IEnumerable<AuthorityDispatchHandoff> handoffs)
        {
            if (handoffs == null) throw new ArgumentNullException(nameof(handoffs));
            try
            {
                foreach (AuthorityDispatchHandoff handoff in handoffs)
                {
                    if (handoff == null)
                        throw new InvalidOperationException(
                            "Authority dispatch handoff is missing.");
                    if (handoff.Request.FrozenRemoteLiveLeases.Count == 0)
                        continue;
                    _ports.Publication.Dispatcher.Dispatch(handoff);
                }
            }
            catch (HostAuthorityTerminalException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.QueueRejected,
                    "Post-gate authority dispatch failed: " + exception.Message,
                    exception);
            }
        }

        private void EnsureActive()
        {
            if (_terminal || _terminalFence.IsTripped)
                throw new InvalidOperationException("Host authority generation is terminal.");
        }

        private void MarkTerminal()
        {
            _terminal = true;
            _terminalFence.Trip();
        }

        private void TerminalizeOutsideGate(HostAuthorityTerminalException exception)
        {
            bool notify;
            lock (_gate.SyncRoot)
            {
                MarkTerminal();
                _activeTick = null;
                _activeTickHandle = null;
                notify = !_terminalTeardownIssued;
                _terminalTeardownIssued = true;
            }
            if (notify)
                _ports.Publication.Terminal.TeardownTerminalGeneration(
                    _lifecycleBinding, exception.Code);
        }

        private CausalCommitmentId CreateCausalCommitmentId(
            TrustedProposalIngress proposal)
        {
            if (proposal == null) throw new ArgumentNullException(nameof(proposal));
            return new CausalCommitmentId(
                _seed.Position.CanonicalGeneration,
                proposal.Identity.SourcePeer,
                proposal.Intent.CausalKey);
        }

        private FrozenTickBucket RequireActiveTick(HostTickHandle handle)
        {
            if (handle == null) throw new ArgumentNullException(nameof(handle));
            lock (_gate.SyncRoot)
            {
                EnsureActive();
                if (!ReferenceEquals(handle, _activeTickHandle) || _activeTick == null)
                    throw new HostAuthorityTerminalException(HostAuthorityFailureCode.TickConflict,
                        "Tick handle does not identify the active native phase.");
                return _activeTick;
            }
        }

    }
}
