using System;
using System.Collections.Generic;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Simulation;

namespace ONI_Together.Multiplayer.Host.Joining
{
    internal sealed partial class CanonicalCutCoordinator
        : ICanonicalControlExecutionSink
    {
        private readonly object _gate = new object();
        private CanonicalCutState _state = CanonicalCutState.Idle;
        private CoordinatorProgressRevision _revision
            = new CoordinatorProgressRevision(0);
        private CanonicalCutPlan _plan;
        private CanonicalSnapshot _snapshot;
        private CanonicalControlExecutionIdentity _cutExecution;
        private CanonicalControlExecutionIdentity _restoreExecution;
        private CanonicalControlExecutionIdentity _joinPointExecution;
        private long _lastJoinPointTick;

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
                        || _state == CanonicalCutState.Terminal
                        // The quorum is entered first and left last: the whole
                        // point of the reordering is that nobody simulates
                        // anything while the artifact is being reloaded.
                        || _state == CanonicalCutState.AwaitingReloadQuorum
                        // JoinPointScheduled is deliberately absent: by the
                        // time the stage reaches it the reload is already done
                        // and the only thing left is the tick that carries the
                        // command, exactly as RestoreScheduled does. Holding
                        // there would stop the tick that executes it.
                        || _state == CanonicalCutState.JoinPointExecuting;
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
                        _restoreExecution,
                        _joinPointExecution,
                        _lastJoinPointTick);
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
                if (_state == CanonicalCutState.JoinPointScheduled)
                {
                    RequireJoinPointTick(execution);
                    return;
                }
                // Reached by JoinPointExecuting and AwaitingReloadQuorum on
                // purpose. Both are held states; a tick that starts inside one
                // is a hold that did not hold, and this is the loud failure
                // that names the boundary instead of letting it through.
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
                if (_state == CanonicalCutState.JoinPointExecuting)
                {
                    RequireCompletion(
                        execution, receipt, _joinPointExecution, "JOINPOINT");
                    // The host's copy of the mark the joiner already keeps.
                    // Only the client recorded it, so every canonical
                    // coordinate derived from it -- which seals the evidence
                    // probes retain, and which of them carry their expensive
                    // row payloads -- was measured from the join point on one
                    // peer and from tick zero on the other, and the two peers
                    // therefore kept rows for different seals. Recorded here,
                    // at the completion of the join-point tick, because that is
                    // the same canonical tick the joiner records it at: the
                    // number has to be equal on both peers, and so does the
                    // instant at which each of them starts using it.
                    //
                    // Keyed by generation inside the observation, so this
                    // cannot leak into the next session; a leaf lock, so it
                    // cannot deadlock against this one.
                    Multiplayer.GameBridge.Native.Simulation
                        .CanonicalJoinPointObservation.NoteExecuted(
                            _joinPointExecution.CanonicalGeneration.Value,
                            _joinPointExecution.Tick);
                    ProductionLog.Log(
                        "[join-point] host completed the join-point tick "
                        + _joinPointExecution.Tick + " sequence "
                        + _joinPointExecution.Sequence
                        + "; both peers now anchor on that tick.");
                    // Straight back to Live, because by here the reload has
                    // already happened. The stage order used to be the other
                    // way round -- execute the join-point tick, then reload --
                    // and that reloaded a world one tick staler than the one
                    // the host was in: the artifact this command names is
                    // anchored at the host's last completed tick T0, and the
                    // command itself rides T0+1. Reloading after T0+1 threw
                    // T0+1's simulation away on the host while the joiner,
                    // whose tail begins at T0+1, applied it. Reloading first
                    // and running T0+1 afterwards is what makes both peers run
                    // the same tick on the same bytes.
                    Transition(CanonicalCutState.Live);
                    return;
                }
                if (_state == CanonicalCutState.AwaitingExecution
                    || _state == CanonicalCutState.RestoreScheduled
                    || _state == CanonicalCutState.JoinPointScheduled)
                    Fail<object>(
                        "Canonical control tick completed without its typed handler.");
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

        /// <summary>
        /// Arms the reload every peer owes, and the unique tick that follows it.
        /// </summary>
        /// <remarks>
        /// Deliberately not <see cref="MarkRestoreScheduled"/>. That one
        /// refuses unless the stage is Published, the snapshot is
        /// reference-equal to the published one, the tick is exactly
        /// <c>CutTick + 1</c> and the sequence is past the cut's. A mid-session
        /// join point is by construction not the first post-CUT tick, so every
        /// one of those guards is wrong here and only the shapes of them
        /// transfer:
        ///
        /// - the stage must be Live, because a join point taken while a cut is
        ///   still capturing or publishing would race the artifact it names;
        /// - the snapshot must be the one <see cref="ReplacePublishedSnapshot"/>
        ///   most recently installed, so the bytes every peer is told to load
        ///   are the bytes the host actually cut;
        /// - the tick must be strictly past the RESTORE that opened this
        ///   generation, which is the only ordering fact available to a
        ///   mid-session control command.
        ///
        /// This moves to AwaitingReloadQuorum, not to JoinPointScheduled, and
        /// the difference is the whole correction. The published artifact is
        /// anchored at the host's last completed tick T0
        /// (<see cref="HostAuthorityCoordinator.ReadSnapshotRefreshPoint"/>
        /// reads <c>receipt.CompletedTick</c>), and the join-point command is
        /// allocated onto T0+1. If the reload ran after T0+1 had executed, the
        /// host would restore a world one tick staler than the one it was in
        /// and discard T0+1, while the joiner -- whose tail replay starts at
        /// anchor+1 = T0+1 -- would apply it. So the reload is armed here,
        /// before any of it runs, and <see cref="ReloadQuorumClosed"/> is what
        /// releases the tick that carries the command.
        /// </remarks>
        internal void MarkJoinPointArmed(
            CanonicalSnapshot snapshot,
            CanonicalEpochGeneration generation,
            long tick,
            long sequence)
        {
            lock (_gate)
            {
                if (_state != CanonicalCutState.Live
                    || snapshot == null
                    || !ReferenceEquals(snapshot, _snapshot)
                    || _plan == null
                    || generation != _plan.Identity.CanonicalGeneration
                    || _restoreExecution == null
                    || tick <= _restoreExecution.Tick
                    || sequence <= _restoreExecution.Sequence
                    || tick <= _lastJoinPointTick)
                    Fail<object>(
                        "A join point must name a live canonical generation, the"
                        + " published artifact, and a tick past the RESTORE that"
                        + " opened it.");
                _joinPointExecution = new CanonicalControlExecutionIdentity(
                    generation,
                    tick,
                    sequence,
                    CommandKind.ControlJoinPoint);
                _lastJoinPointTick = tick;
                // Held from here. Nothing ticks until every peer that owes the
                // reload has taken it.
                Transition(CanonicalCutState.AwaitingReloadQuorum);
            }
        }

        /// <summary>
        /// Releases the one tick the armed join point named, once every peer
        /// that owed the reload has taken it.
        /// </summary>
        /// <remarks>
        /// The only edge out of AwaitingReloadQuorum that is not the terminal
        /// one. It does not go to Live: the join-point command is still sitting
        /// on tick T0+1 and has to execute, and JoinPointScheduled is the one
        /// stage in which <see cref="AuthorizeTickStart"/> will let exactly
        /// that tick start and refuse every other.
        /// </remarks>
        internal void ReloadQuorumClosed()
        {
            lock (_gate)
            {
                if (_state != CanonicalCutState.AwaitingReloadQuorum
                    || _joinPointExecution == null)
                    Fail<object>(
                        "A reload quorum can only close on an armed join point.");
                Transition(CanonicalCutState.JoinPointScheduled);
            }
        }

    }
}
