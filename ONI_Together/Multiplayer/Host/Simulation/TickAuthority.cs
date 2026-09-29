using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Host.Simulation
{
    public sealed class HostTickTrigger
    {
        public CanonicalNativeStepPlan NativeStepPlan { get; }

        public HostTickTrigger(CanonicalNativeStepPlan nativeStepPlan)
            => NativeStepPlan = nativeStepPlan
                ?? throw new ArgumentNullException(nameof(nativeStepPlan));
    }

    public sealed class HostTickExecution
    {
        private readonly ONIScheduledCommand[] _commands;
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long Tick { get; }
        public long LastExecutedSequence { get; }
        public IReadOnlyList<ONIScheduledCommand> Commands => Array.AsReadOnly(_commands);

        internal HostTickExecution(
            CanonicalEpochGeneration generation,
            long tick,
            long lastExecutedSequence,
            ONIScheduledCommand[] commands)
        {
            CanonicalGeneration = generation;
            Tick = tick;
            LastExecutedSequence = lastExecutedSequence;
            _commands = commands;
        }
    }

    public interface IHostSimulationTickAuthority
    {
        HostTickBeginOutcome BeginTick(HostTickTrigger trigger);
        HostTickCompletionOutcome CompleteTick(HostTickHandle handle);
        void AbortTick(HostTickHandle handle, HostTickAbort abort);
    }

    public interface IHostTickHoldGate
    {
        bool ShouldHoldTicks { get; }

        /// <summary>
        /// What the slowest live peer allows, or null when nothing is bound.
        /// </summary>
        HostPeerPacing ReadPeerPacing();
    }

    public sealed class HostSimulationLoop : ISimulationLoopSink
    {
        private readonly object _gate = new object();
        private readonly IHostSimulationTickAuthority _authority;
        private readonly IHostTickHoldGate _holdGate;
        private HostTickHandle _activeHandle;
        private SimulationTickLease _activeLease;
        private SimulationTickLease _staleLease;

        /// <summary>
        /// Wall-clock pacing for canonical ticks.
        /// </summary>
        /// <remarks>
        /// Without this the host runs one canonical tick per rendered frame,
        /// and the prefix forces dt to the plan's step -- measured 66.7ms -- so
        /// the simulation advances 66.7ms of game time per frame no matter how
        /// fast the frames come. At 60fps that is four times real speed.
        /// Vanilla ONI instead accumulates real time inside SimEveryTick and
        /// steps about every fourth frame; pacing the plan's own dt against the
        /// wall clock reproduces that 1x cadence from the outside and leaves
        /// the intervening frames to render.
        ///
        /// This does nothing for frame rate: the tick is 4.2ms of work, so
        /// suppressing it cannot rescue a slow frame. It was written when the
        /// frame rate had collapsed onto the tick rate (6.2 fps against 6.20
        /// ticks/s) and that reading was wrong -- the 154ms the two had in
        /// common was a per-frame scene scan in GameUpdatePostfix, not the
        /// tick. With that gone the gate finally fires, for the reason above.
        ///
        /// Skip is the same decision the hold gate already returns, so the
        /// suppressed frames take a path the loop is built for.
        /// </remarks>
        /// <summary>
        /// Used only when a plan carries no step. 200ms is ONI's own cadence.
        /// </summary>
        /// <remarks>
        /// The interval is otherwise the plan's own dt, and that equality is
        /// what makes the clock right: advancing dt of simulation per dt of
        /// wall time is 1x speed. A floor was tried here on the theory that
        /// ticking every frame was dirtying the KAnim batches and inflating
        /// the render phase. It was not -- halving the tick rate moved render
        /// by 1ms out of 104 -- and the floor only slowed the world to a third
        /// of real time. The render cost was an always-open IMGUI debug menu.
        /// </remarks>
        private const double FallbackTickIntervalMs = 200.0;

        private readonly System.Diagnostics.Stopwatch _pace =
            System.Diagnostics.Stopwatch.StartNew();
        private double _nextStepMs;

        public HostSimulationLoop(
            IHostSimulationTickAuthority authority,
            IHostTickHoldGate holdGate)
        {
            _authority = authority ?? throw new ArgumentNullException(nameof(authority));
            _holdGate = holdGate ?? throw new ArgumentNullException(nameof(holdGate));
        }

        public SimulationTickStart Begin(NativeSimulationInvocation invocation)
        {
            if (invocation == null)
                throw new ArgumentNullException(nameof(invocation));
            lock (_gate)
            {
                if (_activeLease != null || _staleLease != null)
                    throw new InvalidOperationException(
                        "A host simulation lease is active or awaiting stale completion.");
                if (_holdGate.ShouldHoldTicks)
                    return new SimulationTickStart.Skip();
                var armed = invocation as NativeSimulationInvocation.ArmedCanonicalPlan;
                if (armed == null)
                    return new SimulationTickStart.Skip();
                double nowMs = _pace.Elapsed.TotalMilliseconds;
                if (nowMs < _nextStepMs)
                    return new SimulationTickStart.Skip();
                // Clamp forward rather than adding a fixed interval to the due
                // time: a tick that overruns its budget must not bank debt and
                // then spend it as a burst of catch-up ticks, which is the same
                // every-frame stepping this exists to prevent.
                double intervalMs = armed.Plan.DeltaTime * 1000.0;
                if (intervalMs <= 0) intervalMs = FallbackTickIntervalMs;
                intervalMs = PaceForSlowestPeer(intervalMs);
                _nextStepMs = Math.Max(nowMs, _nextStepMs) + intervalMs;
                HostTickBeginOutcome outcome = _authority.BeginTick(
                    new HostTickTrigger(armed.Plan));
                if (!ReferenceEquals(outcome.Start.NativeStepPlan, armed.Plan))
                    throw new InvalidOperationException(
                        "Host authority did not preserve the exact armed native plan.");
                _activeHandle = outcome.Handle;
                _activeLease = new SimulationTickLease(
                    outcome.Handle.CanonicalGeneration,
                    outcome.Handle.Tick,
                    outcome.Start.ExecutableThroughSequence,
                    outcome.Start.NativeStepPlan);
                return new SimulationTickStart.Execute(_activeLease);
            }
        }

        /// <summary>
        /// Stretches one tick's budget to what the slowest live peer can hold.
        /// </summary>
        /// <remarks>
        /// Ported from RimWorld Multiplayer, which does the same two things: it
        /// floors the tick period at the slowest player's frame time so nobody
        /// is asked to run faster than they render, and it stretches the period
        /// further, up to three times, as the worst peer falls behind. The
        /// clamp keeps a single struggling machine from freezing the session
        /// outright -- past four times normal the host stops slowing and the
        /// drowning gate takes over.
        /// </remarks>
        private double PaceForSlowestPeer(double intervalMs)
        {
            HostPeerPacing pacing;
            try
            {
                pacing = _holdGate.ReadPeerPacing();
            }
            catch (Exception)
            {
                // Pacing is advisory. It must never be the reason a tick fails.
                return intervalMs;
            }
            if (pacing == null || !pacing.HasReports)
                return intervalMs;
            double floorMs = pacing.SlowestFrameMicroseconds / 1000.0;
            double pacedMs = Math.Max(intervalMs, floorMs);
            double slowdown = Math.Min(
                pacing.WorstTicksBehind / (double)TicksBehindPerDoubling, 2.0);
            pacedMs *= 1.0 + slowdown;
            double ceilingMs = intervalMs * MaximumPeerSlowdownFactor;
            return Math.Min(pacedMs, ceilingMs);
        }

        /// <summary>
        /// How many ticks behind adds one whole tick period of slowdown.
        /// </summary>
        private const long TicksBehindPerDoubling = 60;

        /// <summary>
        /// The furthest the host will stretch a tick for a slow peer.
        /// </summary>
        private const double MaximumPeerSlowdownFactor = 4.0;

        public void Complete(SimulationTickLease lease)
        {
            lock (_gate)
            {
                if (ConsumeStale(lease))
                    return;
                HostTickHandle handle = RequireActive(lease);
                try { _authority.CompleteTick(handle); }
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
                HostTickHandle handle = RequireActive(lease);
                try
                {
                    _authority.AbortTick(
                        handle,
                        new HostTickAbort(
                            HostTickAbortCode.NativePhaseFailed,
                            "Native SimEveryTick threw "
                            + error.GetType().FullName + "."));
                }
                finally { ClearActive(); }
            }
        }

        public void ResetSession()
        {
            lock (_gate)
            {
                HostTickHandle handle = _activeHandle;
                try
                {
                    if (handle != null)
                        _authority.AbortTick(
                            handle,
                            new HostTickAbort(
                                HostTickAbortCode.NativePhaseFailed,
                                "Host session reset during an active native tick."));
                }
                finally
                {
                    _staleLease = _activeLease;
                    ClearActive();
                }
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

        private HostTickHandle RequireActive(SimulationTickLease lease)
        {
            if (lease == null)
                throw new ArgumentNullException(nameof(lease));
            if (_activeHandle == null || !ReferenceEquals(lease, _activeLease)
                || lease.CanonicalGeneration != _activeHandle.CanonicalGeneration
                || lease.Tick != _activeHandle.Tick)
                throw new InvalidOperationException(
                    "Simulation lease does not identify the active host tick.");
            return _activeHandle;
        }

        private void ClearActive()
        {
            _activeHandle = null;
            _activeLease = null;
        }
    }

    public interface IHostTypedSimulatorPort
    {
        void ExecuteCommands(HostTickExecution execution);
    }

    public interface IHostStateHashPort
    {
        /// <summary>
        /// Seals the state at one exact moment inside a tick.
        /// </summary>
        /// <remarks>
        /// The phase has no default on purpose. A generation's first tick is
        /// sealed twice under one tick label, so a caller that does not say
        /// which moment it means is producing a seal nothing can key on.
        /// </remarks>
        ImmutableDigest ComputeStateHash(
            HostTickExecution execution,
            GameBridge.Simulation.StateHashSealPhase phase);
    }

    internal sealed class FrozenTickBucket
    {
        internal HostTickExecution Execution { get; }
        internal TickStartFrame Start { get; }
        internal long DerivedLastExecutedSequence { get; }

        internal FrozenTickBucket(
            HostTickExecution execution,
            TickStartFrame start,
            long derivedLastExecutedSequence)
        {
            Execution = execution;
            Start = start;
            DerivedLastExecutedSequence = derivedLastExecutedSequence;
        }
    }

    internal sealed class HostTickScheduler
    {
        private readonly SortedDictionary<long, List<ONIScheduledCommand>> _buckets
            = new SortedDictionary<long, List<ONIScheduledCommand>>();
        private readonly int _schedulerVersion;
        private readonly int _randomVersion;
        private readonly CanonicalEpochGeneration _generation;
        private long _currentTick;
        private long _lastExecutedSequence;
        private long _scheduledSequenceFrontier;
        private long _admissionFloor;
        private bool _tickOpen;

        internal long CurrentTick => _currentTick;
        internal long LastExecutedSequence => _lastExecutedSequence;

        internal HostTickScheduler(
            HostAuthorityPosition position,
            HostSchedulerRestoreState restore)
        {
            if (position == null) throw new ArgumentNullException(nameof(position));
            if (restore == null) throw new ArgumentNullException(nameof(restore));
            if (restore.TickOpen)
                throw new ArgumentException(
                    "An in-flight native tick cannot be restored.",
                    nameof(restore));
            _generation = position.CanonicalGeneration;
            _currentTick = position.CurrentTick;
            _lastExecutedSequence = position.LastExecutedSequence;
            _scheduledSequenceFrontier = _lastExecutedSequence;
            _schedulerVersion = restore.Versions.SchedulerVersion;
            _randomVersion = restore.Versions.RandomAlgorithmVersion;
            _admissionFloor = restore.AdmissionFloor;
            _tickOpen = restore.TickOpen;
            long previousPendingTick = _currentTick;
            long previousPendingSequence = _lastExecutedSequence;
            foreach (ONIScheduledCommand command in restore.PendingCommands)
            {
                if (command == null
                    || command.Tick < previousPendingTick
                    || (command.Tick == previousPendingTick
                        && command.Sequence <= previousPendingSequence))
                    Fail("Restored pending commands are not in canonical tick/sequence order.");
                Schedule(command);
                previousPendingTick = command.Tick;
                previousPendingSequence = command.Sequence;
            }
        }

        internal HostTickScheduler(
            HostAuthorityPosition position,
            int schedulerVersion,
            int randomVersion)
        {
            if (position == null) throw new ArgumentNullException(nameof(position));
            if (schedulerVersion <= 0 || randomVersion <= 0) throw new ArgumentOutOfRangeException(nameof(schedulerVersion));
            _generation = position.CanonicalGeneration;
            _currentTick = position.CurrentTick;
            _lastExecutedSequence = position.LastExecutedSequence;
            _scheduledSequenceFrontier = _lastExecutedSequence;
            _schedulerVersion = schedulerVersion;
            _randomVersion = randomVersion;
        }

        internal long EarliestAdmissionTick => Math.Max(
            checked(_currentTick + (_tickOpen ? 2 : 1)),
            _admissionFloor);

        internal void FenceAdmissionsAfter(long markerTick)
        {
            if (markerTick < _currentTick || markerTick == long.MaxValue)
                Fail("Admission fence conflicts with scheduler state.");
            _admissionFloor = checked(markerTick + 1);
        }

        internal void Schedule(ONIScheduledCommand command)
        {
            if (command == null
                || command.CanonicalGeneration != _generation
                || command.Tick <= _currentTick
                || command.Sequence <= _scheduledSequenceFrontier)
                Fail("Scheduled command conflicts with scheduler state.");
            _scheduledSequenceFrontier = command.Sequence;
            if (!_buckets.TryGetValue(command.Tick, out List<ONIScheduledCommand> bucket))
            {
                bucket = new List<ONIScheduledCommand>();
                _buckets.Add(command.Tick, bucket);
            }
            if (bucket.Count > 0 && bucket[bucket.Count - 1].Sequence >= command.Sequence)
                Fail("Tick bucket command sequence must increase.");
            bucket.Add(command);
        }

        internal FrozenTickBucket PreviewNext(
            CanonicalNativeStepPlan nativeStepPlan)
        {
            if (nativeStepPlan == null)
                throw new ArgumentNullException(nameof(nativeStepPlan));
            if (_tickOpen || _currentTick == long.MaxValue) Fail("A tick is already open or tick overflowed.");
            long tick = _currentTick + 1;
            ONIScheduledCommand[] commands = _buckets.TryGetValue(tick, out List<ONIScheduledCommand> bucket)
                ? bucket.ToArray() : Array.Empty<ONIScheduledCommand>();
            long frontier = commands.Length == 0
                ? _lastExecutedSequence : commands[commands.Length - 1].Sequence;
            TickStartFrame start = new TickStartFrame(_generation, tick, frontier,
                _schedulerVersion, _randomVersion, nativeStepPlan);
            return new FrozenTickBucket(
                new HostTickExecution(_generation, tick, frontier, commands),
                start,
                frontier);
        }

        internal void CommitStart(FrozenTickBucket frozen)
        {
            if (_tickOpen || frozen == null || frozen.Execution.Tick != _currentTick + 1)
                Fail("Published tick-start does not match scheduler state.");
            _tickOpen = true;
        }

        internal TickCompletionFrame CreateCompletion(
            FrozenTickBucket frozen,
            ImmutableDigest stateHash,
            JournalPrefixCommitment requiredJournalCommitment)
        {
            if (!_tickOpen || frozen == null || frozen.Execution.Tick != _currentTick + 1)
                return Fail<TickCompletionFrame>("Completion does not match the frozen tick.");
            return new TickCompletionFrame(_generation, frozen.Execution.Tick,
                frozen.DerivedLastExecutedSequence,
                stateHash, requiredJournalCommitment,
                _schedulerVersion, _randomVersion);
        }

        internal void CommitCompletion(FrozenTickBucket frozen)
        {
            if (!_tickOpen || frozen == null || frozen.Execution.Tick != _currentTick + 1)
                Fail("Published tick-completion does not match scheduler state.");
            _tickOpen = false;
            _currentTick = frozen.Execution.Tick;
            _lastExecutedSequence = frozen.DerivedLastExecutedSequence;
            _buckets.Remove(_currentTick);
        }

        internal IReadOnlyList<ONIScheduledCommand> CapturePendingCommands()
        {
            var pending = new List<ONIScheduledCommand>();
            foreach (KeyValuePair<long, List<ONIScheduledCommand>> bucket in _buckets)
                pending.AddRange(bucket.Value);
            return pending.AsReadOnly();
        }

        internal HostSchedulerRestoreState CaptureRestoreState()
            => new HostSchedulerRestoreState(
                new HostSchedulerLinearization(
                    LastScheduledTick(),
                    _admissionFloor,
                    _tickOpen),
                new HostDeterminismVersions(
                    _schedulerVersion,
                    _randomVersion),
                CapturePendingCommands());

        private long LastScheduledTick()
        {
            long lastScheduled = _currentTick;
            foreach (long tick in _buckets.Keys)
                lastScheduled = Math.Max(lastScheduled, tick);
            return lastScheduled;
        }

        private static void Fail(string detail) => Fail<object>(detail);
        private static T Fail<T>(string detail)
            => throw new HostAuthorityTerminalException(HostAuthorityFailureCode.TickConflict, detail);
    }
}
