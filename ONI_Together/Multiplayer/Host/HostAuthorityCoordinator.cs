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
        private bool HoldForDrowningPeerLocked()
        {
            Simulation.HostPeerPacing pacing =
                _peerProgress.ReadPacing(_scheduler.CurrentTick);
            _lastPacing = pacing;
            Diagnostics.RuntimeTelemetry.NotePeerLag(
                pacing.HasFreshReports ? pacing.WorstTicksBehind : -1);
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
        /// finishes: the host resumes and that joiner is lost, instead of the
        /// host being lost with it.
        /// </remarks>
        private static readonly TimeSpan JoiningPeerTickHoldBudget
            = TimeSpan.FromMinutes(6);
        private System.Diagnostics.Stopwatch _joiningHold;
        private bool _joiningHoldExpired;

        private bool HoldForJoiningPeerLocked()
        {
            if (!_leases.HasJoiningPeer)
            {
                if (_joiningHold != null)
                    Diagnostics.ProductionLog.Log(
                        "[join-hold] every admitted peer is live; host ticks resume.");
                _joiningHold = null;
                _joiningHoldExpired = false;
                return false;
            }
            if (_joiningHold == null)
            {
                _joiningHold = System.Diagnostics.Stopwatch.StartNew();
                _joiningHoldExpired = false;
                Diagnostics.ProductionLog.Log(
                    "[join-hold] holding host ticks while an admitted peer loads"
                    + " the world; every frame appended now would be one it can"
                    + " never be sent.");
                return true;
            }
            if (_joiningHold.Elapsed <= JoiningPeerTickHoldBudget)
                return true;
            if (!_joiningHoldExpired)
            {
                _joiningHoldExpired = true;
                Diagnostics.ProductionLog.LogWarning(
                    "[join-hold] a peer has been joining for longer than "
                    + JoiningPeerTickHoldBudget.TotalMinutes + " minutes; the"
                    + " host resumes without it.");
            }
            return false;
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

        public IHostCanonicalControlExecutionSink CanonicalControlExecution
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
                lock (_gate.SyncRoot)
                {
                    EnsureActive();
                    action = _ready.Commit(acknowledgement);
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
