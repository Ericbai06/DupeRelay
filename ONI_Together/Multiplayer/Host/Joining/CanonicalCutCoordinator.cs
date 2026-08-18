using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Simulation;

namespace ONI_Together.Multiplayer.Host.Joining
{
    internal sealed partial class CanonicalCutCoordinator
        : IHostCanonicalControlExecutionSink
    {
        private readonly object _gate = new object();
        private CanonicalCutState _state = CanonicalCutState.Idle;
        private CoordinatorProgressRevision _revision
            = new CoordinatorProgressRevision(0);
        private CanonicalCutPlan _plan;
        private CanonicalSnapshot _snapshot;
        private CanonicalControlExecutionIdentity _cutExecution;
        private CanonicalControlExecutionIdentity _restoreExecution;
        private bool _captureResumptionPending;

        internal bool BlocksAdmissions
        {
            get
            {
                lock (_gate)
                    return _state != CanonicalCutState.Idle
                        && _state != CanonicalCutState.Live;
            }
        }

        internal bool IsLive
        {
            get
            {
                lock (_gate)
                    return _state == CanonicalCutState.Live;
            }
        }

        internal bool IsRestoreScheduled
        {
            get
            {
                lock (_gate)
                    return _state == CanonicalCutState.RestoreScheduled;
            }
        }

        internal bool ShouldHoldTicks
        {
            get
            {
                lock (_gate)
                    return _state == CanonicalCutState.CutCompleted
                        || _state == CanonicalCutState.Capturing
                        || _state == CanonicalCutState.Published
                        || _state == CanonicalCutState.Terminal;
            }
        }

        internal CanonicalSnapshot Published
        {
            get { lock (_gate) return _snapshot; }
        }

        internal CanonicalCutPlan Plan
        {
            get { lock (_gate) return _plan; }
        }

        internal CanonicalCutCoordinatorProgress Progress
        {
            get
            {
                lock (_gate)
                    return new CanonicalCutCoordinatorProgress(
                        _state,
                        _revision,
                        _plan?.Identity,
                        _plan?.PrefixAnchor,
                        _cutExecution,
                        _restoreExecution);
            }
        }

        internal CanonicalCutCoordinator() { }

        private CanonicalControlExecutionSlot _controlExecution;

        internal void BindControlExecution(CanonicalControlExecutionSlot slot)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            slot.Bind(this);
            _controlExecution = slot;
        }

        /// <summary>
        /// Hands the control-execution slot back when this session ends. The
        /// binding used to be permanent, so the next host could never bind.
        /// </summary>
        internal void ReleaseControlExecution()
        {
            CanonicalControlExecutionSlot slot = _controlExecution;
            _controlExecution = null;
            slot?.ReleaseExact(this);
        }

        internal CanonicalCutPlan Start(
            CanonicalCutRequest request,
            CanonicalCutIdentity identity,
            JournalPrefixCommitment markerCommitment,
            IReadOnlyList<HostPeerAuthorityLease> peers,
            ProposalRegistryFingerprint proposals,
            SyncRegistryFingerprint registry)
        {
            lock (_gate)
            {
                if (_state != CanonicalCutState.Idle)
                    return Fail<CanonicalCutPlan>(
                        "Canonical cut is already active.");
                var anchor = new CommandPrefixAnchor(
                    identity.CanonicalGeneration,
                    identity.CutTick,
                    identity.CutSequence,
                    identity.MarkerFrameOrdinal,
                    markerCommitment);
                var capture = new CanonicalSnapshotCaptureRequest(
                    request.SnapshotId,
                    identity.GameBuildId,
                    anchor,
                    proposals,
                    registry);
                _plan = new CanonicalCutPlan(
                    identity,
                    anchor,
                    FreezePeers(peers),
                    capture);
                _cutExecution = new CanonicalControlExecutionIdentity(
                    identity.CanonicalGeneration,
                    identity.CutTick,
                    identity.CutSequence,
                    CommandKind.ControlCut);
                Transition(CanonicalCutState.AwaitingExecution);
                return _plan;
            }
        }

        internal bool MatchesRequest(CanonicalCutRequest request)
        {
            lock (_gate)
                return request != null && _plan != null
                    && string.Equals(
                        request.SnapshotId,
                        _plan.Identity.SnapshotId,
                        StringComparison.Ordinal);
        }

        internal void AuthorizeTickStart(HostTickExecution execution)
        {
            if (execution == null) throw new ArgumentNullException(nameof(execution));
            lock (_gate)
            {
                if (_state == CanonicalCutState.Idle
                    || _state == CanonicalCutState.Live)
                    return;
                if (_state == CanonicalCutState.AwaitingExecution)
                {
                    RequireCutTick(execution);
                    return;
                }
                if (_state == CanonicalCutState.RestoreScheduled)
                {
                    RequireRestoreTick(execution);
                    return;
                }
                Fail<object>("Tick start crossed a held canonical CUT boundary.");
            }
        }

        internal void OnTickCompleted(
            HostTickExecution execution,
            AppliedSimulationReceipt receipt)
        {
            if (execution == null) throw new ArgumentNullException(nameof(execution));
            if (receipt == null) throw new ArgumentNullException(nameof(receipt));
            lock (_gate)
            {
                if (_state == CanonicalCutState.CutExecuting)
                {
                    RequireCompletion(execution, receipt, _cutExecution, "CUT");
                    Transition(CanonicalCutState.CutCompleted);
                    return;
                }
                if (_state == CanonicalCutState.RestoreExecuting)
                {
                    RequireCompletion(
                        execution, receipt, _restoreExecution, "RESTORE");
                    Transition(CanonicalCutState.Live);
                    return;
                }
                if (_state == CanonicalCutState.AwaitingExecution
                    || _state == CanonicalCutState.RestoreScheduled)
                    Fail<object>(
                        "Canonical control tick completed without its typed handler.");
            }
        }

        internal bool TryBeginCapture(
            long completedTick,
            long lastExecutedSequence,
            AppliedSimulationReceipt receipt,
            out CanonicalCutPlan plan)
        {
            lock (_gate)
            {
                plan = _plan;
                bool resumingCapture = _state == CanonicalCutState.Capturing
                    && _captureResumptionPending;
                if (_state != CanonicalCutState.CutCompleted
                    && !resumingCapture)
                    return false;
                if (!IsExactReceipt(
                        receipt,
                        _cutExecution,
                        completedTick,
                        lastExecutedSequence))
                    return Fail<bool>(
                        "Snapshot capture is not at the exact completed CUT boundary.");
                if (resumingCapture)
                    _captureResumptionPending = false;
                else
                    Transition(CanonicalCutState.Capturing);
                return true;
            }
        }

        internal CanonicalSnapshot Publish(
            CanonicalCutPlan plan,
            CanonicalSnapshot snapshot)
        {
            lock (_gate)
            {
                if (_state != CanonicalCutState.Capturing
                    || !ReferenceEquals(plan, _plan)
                    || snapshot == null
                    || !snapshot.Manifest.PrefixAnchor.Equals(
                        plan.PrefixAnchor))
                    return Fail<CanonicalSnapshot>(
                        "Snapshot conflicts with the active global cut.");
                _snapshot = snapshot;
                Transition(CanonicalCutState.Published);
                return snapshot;
            }
        }

        /// <summary>
        /// Swaps the published snapshot for one captured at the host's current
        /// execution point, keeping the cut stage exactly where it is.
        /// </summary>
        /// <remarks>
        /// A joiner has to be admitted onto the state the host is in right now:
        /// the Ready proof compares its receipt field by field against the
        /// host's own, so a snapshot from genesis can only be served to a host
        /// that has not run a tick since. This is not a new cut -- no marker is
        /// journalled and no stage moves -- it re-points the published artifact
        /// at a later, equally sealed moment.
        /// </remarks>
        internal void ReplacePublishedSnapshot(CanonicalSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            lock (_gate)
            {
                if (_state != CanonicalCutState.Published
                    && _state != CanonicalCutState.Live)
                {
                    Fail<object>(
                        "A published snapshot can only be replaced while the"
                        + " canonical cut is published or live.");
                }
                if (_snapshot != null
                    && !snapshot.Manifest.PrefixAnchor.CanonicalGeneration.Equals(
                        _snapshot.Manifest.PrefixAnchor.CanonicalGeneration))
                {
                    Fail<object>(
                        "A replacement snapshot must stay in the same canonical"
                        + " generation.");
                }
                _snapshot = snapshot;
                _revision = new CoordinatorProgressRevision(
                    checked(_revision.Value + 1));
            }
        }

        internal void MarkRestoreScheduled(
            CanonicalSnapshot snapshot,
            CanonicalEpochGeneration generation,
            long tick,
            long sequence)
        {
            lock (_gate)
            {
                if (_state != CanonicalCutState.Published
                    || !ReferenceEquals(snapshot, _snapshot)
                    || generation != _plan.Identity.CanonicalGeneration
                    || tick != checked(_plan.Identity.CutTick + 1)
                    || sequence <= _plan.Identity.CutSequence)
                    Fail<object>(
                        "RESTORE does not identify the unique first post-CUT tick.");
                _restoreExecution = new CanonicalControlExecutionIdentity(
                    generation,
                    tick,
                    sequence,
                    CommandKind.ControlRestore);
                Transition(CanonicalCutState.RestoreScheduled);
            }
        }

    }
}
