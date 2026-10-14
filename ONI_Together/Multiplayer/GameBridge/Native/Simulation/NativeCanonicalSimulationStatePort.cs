using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    public sealed class NativeCanonicalSimulationStatePort
        : ICanonicalNativeSimulationStatePort,
          ICanonicalNativeLayoutPort
    {
        private const int SnapshotSchemaVersion = 5;
        // Separate from the snapshot version: the hash encoding carries the
        // layout as a digest, the snapshot encoding carries it whole. Bumping
        // this is what the contributor id's v5 announces.
        private const int StateHashSchemaVersion = 5;
        public const string FirstpassAssemblySha256 =
            "a5e6ecac282327854f203b7f85e7628219ceb5aa05d9a87d23c2f097d2a97397";
        private readonly object _gate = new object();
        private readonly FieldInfo _simDeltaTime;
        private readonly FieldInfo _simSubTick;
        private readonly FieldInfo _hasFirstSimTickRun;
        private readonly FieldInfo _simBucketGroups;
        private readonly FieldInfo _nextUpdateIndex;
        private readonly FieldInfo _accumulatedTime;
        private readonly FieldInfo _nextBucketFrame;
        private readonly FieldInfo _bucketFrames;
        private readonly FieldInfo _bucketName;
        private readonly INativeLayoutStateAccessor _layout;
        private CanonicalNativeStepPlan _armedPlan;
        private CanonicalNativeStepPlan _currentPlan;
        private SimulationTickLease _activeLease;
        private readonly NativePhysicalGridStateContributor _physicalGrid = new();

        public string ContributorId => "native.layout.v7";
        public INativeLayoutStateAccessor LayoutState => _layout;

        public NativeLayoutManifest SealFresh(
            CanonicalEpochGeneration generation)
            => RequireLayoutPort().SealFresh(generation);

        public NativeLayoutManifest RequireClientLayout(
            CanonicalEpochGeneration generation,
            NativeSimulationState snapshotState)
            => RequireLayoutPort().RequireClientLayout(generation, snapshotState);

        public NativeLayoutTransitionScope BeginSuccessor(
            NativeLayoutTransition transition)
            => RequireLayoutPort().BeginSuccessor(transition);

        public void ResetSessionLayout()
            => RequireLayoutPort().ResetSessionLayout();

        public NativeLayoutManifest SealSuccessor(
            NativeLayoutTransitionScope scope)
            => RequireLayoutPort().SealSuccessor(scope);

        public NativeCanonicalSimulationStatePort()
            : this(new NativeLayoutPort())
        {
        }

        internal NativeCanonicalSimulationStatePort(
            INativeLayoutStateAccessor layout)
        {
            _layout = layout ?? throw new ArgumentNullException(nameof(layout));
            ValidateFirstpassAssemblyFingerprint();
            _simDeltaTime = RequireField(typeof(Game), "simDt", typeof(float));
            _simSubTick = RequireField(typeof(Game), "simSubTick", typeof(int));
            _hasFirstSimTickRun = RequireField(
                typeof(Game), "hasFirstSimTickRun", typeof(bool));
            _simBucketGroups = RequireField(
                typeof(StateMachineUpdater), "simBucketGroups", null);
            _nextUpdateIndex = RequireField(
                typeof(StateMachineUpdater.BucketGroup), "nextUpdateIndex", typeof(int));
            _nextBucketFrame = RequireField(
                typeof(StateMachineUpdater.BucketGroup), "nextBucketFrame", typeof(int));
            _accumulatedTime = RequireField(
                typeof(StateMachineUpdater.BucketGroup), "accumulatedTime", typeof(float));
            _bucketFrames = RequireField(
                typeof(StateMachineUpdater.BucketGroup), "bucketFrames", null);
            _bucketName = RequireField(
                typeof(StateMachineUpdater.BaseUpdateBucket),
                "<name>k__BackingField", null);
            if (!(_layout is NativeLayoutPort liveLayout))
                throw new InvalidOperationException(
                    "Native canonical simulation state requires the live bucket graph layout port.");
            liveLayout.BindLiveManifestProvider(BuildLiveManifest);
        }

        public void Arm(CanonicalNativeStepPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            lock (_gate)
            {
                if (_activeLease != null || _armedPlan != null)
                    throw new InvalidOperationException(
                        "A canonical native step plan is already armed or executing.");
                _armedPlan = plan;
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                if (_activeLease != null)
                    throw new InvalidOperationException(
                        "Canonical native execution cannot be cleared while active.");
                _armedPlan = null;
                _currentPlan = null;
                CanonicalGameplayPause.Reset();
                InvalidateCursorHashCache();
            }
        }

        public CanonicalNativeStepPlan AbandonArmedPlanForWorldLoad()
        {
            lock (_gate)
            {
                if (_activeLease != null)
                    throw new InvalidOperationException(
                        "A canonical native execution lease is active; a world"
                        + " load cannot abandon the plan it is running on.");
                CanonicalNativeStepPlan abandoned = _armedPlan;
                // Only the arm. _currentPlan is the last plan that completed,
                // and Capture reads it to build the rollback point the restore
                // is about to be measured against; clearing it here would make
                // that point unavailable at the one moment it is needed.
                _armedPlan = null;
                InvalidateCursorHashCache();
                return abandoned;
            }
        }

        internal void SeedCompletedPlan(CanonicalNativeStepPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            lock (_gate)
            {
                if (_currentPlan != null || _armedPlan != null || _activeLease != null)
                    throw new InvalidOperationException(
                        "A completed native plan already exists or native execution is active.");
                _currentPlan = plan;
            }
        }

        public NativeSimulationInvocation CreateInvocation()
        {
            lock (_gate)
            {
                ProbeLiveRegistrationGrowthLocked();
                return _armedPlan == null
                    ? new NativeSimulationInvocation.OrdinaryNativeCall()
                    : new NativeSimulationInvocation.ArmedCanonicalPlan(_armedPlan);
            }
        }

        // A joiner's deterministic restore runs at Game.OnSpawn and found 873
        // live sim registrations where the host's snapshot carries 5977, so the
        // bucket graph is still filling at that point. Every part of the restore
        // that touches native state depends on it being complete, so the restore
        // has to move to whichever frame it settles on -- and that frame is a
        // measurement, not a guess. This probe reports the count over the first
        // frames after a world spawn and then goes quiet.
        private int _liveProbeInvocation;
        private int _liveProbeLastCount = -1;

        // Conditional on the method, not just its log line: the probe calls
        // CountLiveRegistrations, which walks the entire bucket graph. In a
        // release build the call site disappears and the walk with it.
        [System.Diagnostics.Conditional("DEBUG")]
        private void ProbeLiveRegistrationGrowthLocked()
        {
            if (_liveProbeInvocation > 600) return;
            _liveProbeInvocation++;
            if (_liveProbeInvocation % 20 != 1) return;
            int count;
            try { count = CountLiveRegistrations(); }
            catch (Exception error)
            {
                Diagnostics.ProductionLog.Debug(
                    "[live-layout-probe] frame " + _liveProbeInvocation
                    + " could not be counted: " + error.Message);
                return;
            }
            if (count == _liveProbeLastCount) return;
            _liveProbeLastCount = count;
            Diagnostics.ProductionLog.Debug(
                "[live-layout-probe] frame " + _liveProbeInvocation
                + " live sim registrations=" + count + ".");
        }

        private int CountLiveRegistrations()
        {
            StateMachineUpdater updater = StateMachineUpdater.Instance
                ?? throw new InvalidOperationException(
                    "StateMachineUpdater instance is unavailable.");
            if (!(_simBucketGroups.GetValue(updater) is IList groups))
                throw new InvalidOperationException(
                    "Native simulation bucket groups are unavailable.");
            int total = 0;
            foreach (object value in groups)
            {
                if (!(value is StateMachineUpdater.BucketGroup group)
                    || !(_bucketFrames.GetValue(group) is IList frames))
                    continue;
                foreach (object frame in frames)
                {
                    if (frame is IList items)
                        total += items.Count;
                }
            }
            return total;
        }

        public void BeginExecution(SimulationTickLease lease, ref float deltaTime)
        {
            if (lease == null) throw new ArgumentNullException(nameof(lease));
            lock (_gate)
            {
                if (_activeLease != null)
                    throw new InvalidOperationException(
                        "Canonical native execution is already active.");
                if (_armedPlan == null || !ReferenceEquals(_armedPlan, lease.NativeStepPlan))
                    throw new InvalidOperationException(
                        "The simulation lease does not carry the exact armed native plan.");
                RequireNativeStateAvailable();
                _activeLease = lease;
                _currentPlan = _armedPlan;
                deltaTime = _armedPlan.DeltaTime;
                Diagnostics.RuntimeTelemetry.NotePlanDelta(_armedPlan.DeltaTime);
            }
        }

        public void CompleteExecution(SimulationTickLease lease) => FinishExecution(lease);
        public void AbortExecution(SimulationTickLease lease) => FinishExecution(lease);

        public CanonicalNativeSimulationState Capture()
        {
            lock (_gate)
            {
                Game game = RequireGame();
                CanonicalNativeStepPlan plan = _currentPlan
                    ?? throw new InvalidOperationException(
                        "Canonical native state has no completed current plan.");
                NativeLayoutManifest manifest = RequireCanonicalCursorProof();
                NativeLayoutCursorState cursors = CaptureLiveCursorState(manifest);
                ImmutablePayload layoutState = NativeLayoutSnapshotCodec.Encode(
                    manifest, cursors);
                return new CanonicalNativeSimulationState(
                    (float)_simDeltaTime.GetValue(game),
                    (int)_simSubTick.GetValue(game),
                    (bool)_hasFirstSimTickRun.GetValue(game),
                    plan,
                    layoutState,
                    CanonicalGameplayPause.IsPaused);
            }
        }

        public void Restore(CanonicalNativeSimulationState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            lock (_gate)
            {
                if (_activeLease != null || _armedPlan != null)
                    throw new InvalidOperationException(
                        "Canonical native state cannot restore over armed execution.");
                Game game = RequireGame();
                NativeLayoutManifest snapshotManifest;
                NativeLayoutCursorState cursors;
                NativeLayoutSnapshotCodec.Decode(
                    state.StateMachineBucketCursors,
                    out snapshotManifest,
                    out cursors);
                NativeLayoutManifest current = RequireCanonicalCursorProof();
                current.RequireSameIdentity(snapshotManifest);
                // Cursor shape -- group count, frames per group, the indices
                // walking them -- is structural, so it is reproduced by loading
                // the save and is checked here.
                //
                // Per-slot bucket identity is not. Two loads of the same save
                // on two machines put different buckets in the same slot:
                // group1/frame0/slot0 held KComponentsInitializer on the host
                // and a FallStates instance on the joiner, with 6012 live
                // registrations against the 5975 sealed. The surplus and the
                // reordering are transient state-machine instances, which
                // register and unregister as creatures and chores act. They can
                // only agree at the same simulation instant, and this runs
                // before the restore that establishes that instant -- so as a
                // precondition it can never hold.
                //
                // This shape check does not establish equal bucket contents
                // or entry timing. The separate physical-grid contributor
                // checks cell state during play; this restore must still
                // establish the native buffers from the actual save.
                _layout.ValidateCursorShape(current, cursors);
                RestoreCursorState(cursors);
                InvalidateCursorHashCache();
                _simDeltaTime.SetValue(game, state.SimDeltaTime);
                _simSubTick.SetValue(game, state.SimSubTick);
                _hasFirstSimTickRun.SetValue(game, state.HasFirstSimTickRun);
                _currentPlan = state.CurrentPlan;
                CanonicalGameplayPause.Set(state.GameplayPaused);
            }
        }

        /// <summary>
        /// Game.simSubTick, the 0-11 cursor within the current native frame.
        /// </summary>
        /// <remarks>
        /// Captured and restored with the rest of the canonical native state,
        /// so both peers agree on it. Paired with the lease's tick it names a
        /// simulation sub-step uniquely, which is what lets a per-sub-tick
        /// seed be the same on both peers.
        /// </remarks>
        internal int CurrentSimSubTick
        {
            get { lock (_gate) return (int)_simSubTick.GetValue(RequireGame()); }
        }

        public bool HasCompletedNativeStepPlan
        {
            get { lock (_gate) return _currentPlan != null; }
        }

        public NativeSimulationState CaptureNativeSimulationState()
        {
            CanonicalNativeSimulationState state = Capture();
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(state.SimDeltaTime);
            writer.Write(state.SimSubTick);
            writer.Write(state.HasFirstSimTickRun);
            writer.Write(state.GameplayPaused);
            writer.Write(state.CurrentPlan.SchemaVersion);
            writer.Write(state.CurrentPlan.DeltaTime);
            byte[] layoutState = state.StateMachineBucketCursors.ToArray();
            writer.Write(layoutState.Length);
            writer.Write(layoutState);
            writer.Flush();
            return new NativeSimulationState(
                SnapshotSchemaVersion,
                new ImmutablePayload(stream.ToArray()));
        }

        public void ValidateNativeSimulationState(NativeSimulationState state)
        {
            CanonicalNativeSimulationState decoded = DecodeNativeSimulationState(state);
            NativeLayoutManifest manifest;
            NativeLayoutCursorState cursors;
            NativeLayoutSnapshotCodec.Decode(
                decoded.StateMachineBucketCursors, out manifest, out cursors);
            NativeLayoutManifest current = RequireCanonicalCursorProof();
            current.RequireSameIdentity(manifest);
            _layout.ValidateCursorShape(current, cursors);
        }

        public void RestoreNativeSimulationState(NativeSimulationState state)
            => Restore(DecodeNativeSimulationState(state));

        /// <summary>
        /// The state-hash view of native simulation state: everything that can
        /// move within a tick, with the sealed layout represented by its digest.
        /// </summary>
        /// <remarks>
        /// This deliberately does not go through <see cref="CaptureNativeSimulationState"/>.
        /// That builds the *snapshot* encoding, which has to carry the sealed
        /// manifest whole -- about two megabytes for this world's ~6000
        /// registrations. Every ImmutablePayload constructor clones its input
        /// and SHA-256s it, and every ToArray clones again, so routing the hash
        /// through the snapshot encoding paid for three full hashes and six
        /// clones of an immutable body on every single tick. Measured: 120ms of
        /// a ~135ms tick, which is what held the host at 3 ticks/s instead of 5.
        ///
        /// The manifest is sealed when the world finishes loading and cannot
        /// change without a reseal, and its digest is already computed once, in
        /// its own CanonicalBody. Substituting that digest for the body leaves
        /// detection unchanged -- two peers whose manifests differ still get
        /// different digests, which is the same comparison RequireSameIdentity
        /// makes -- while the cursors, the part that actually advances each
        /// tick, stay in full. The snapshot path above is untouched, so joining
        /// still transfers a complete manifest.
        /// </remarks>
        public ImmutablePayload CaptureCanonicalState()
        {
            lock (_gate)
            {
                RequireGame();
                if (_currentPlan == null)
                    throw new InvalidOperationException(
                        "Canonical native state has no completed current plan.");
                NativeLayoutManifest manifest = RequireCanonicalCursorProof();
                byte[] manifestDigest = manifest.Digest.ToArray();
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
                writer.Write(StateHashSchemaVersion);
                writer.Write(manifestDigest.Length);
                writer.Write(manifestDigest);
                writer.Flush();
                return new ImmutablePayload(stream.ToArray());
            }
        }

        private NativeLayoutCursorState _cursorHashCache;
        private CanonicalNativeStepPlan _cursorHashCachePlan;

        /// <summary>
        /// One cursor capture per tick, shared by every cursor contributor.
        /// </summary>
        /// <remarks>
        /// Splitting native state to field granularity meant four contributors
        /// each walking the bucket graph and each building a
        /// NativeLayoutCursorState -- whose constructor encodes and SHA-256s
        /// the result. That took the state hash from 2.1ms to 7.96ms per tick.
        /// The cache is keyed on the current step plan and dropped when the
        /// tick's execution finishes, so it can never outlive the tick it
        /// describes.
        /// </remarks>
        private NativeLayoutCursorState CaptureCursorsForHash()
        {
            lock (_gate)
            {
                if (_cursorHashCache != null
                    && ReferenceEquals(_cursorHashCachePlan, _currentPlan))
                {
                    return _cursorHashCache;
                }
                NativeLayoutManifest manifest = RequireCanonicalCursorProof();
                _cursorHashCache = CaptureLiveCursorState(manifest);
                _cursorHashCachePlan = _currentPlan;
                return _cursorHashCache;
            }
        }

        private void InvalidateCursorHashCache()
        {
            _cursorHashCache = null;
            _cursorHashCachePlan = null;
        }

        private ImmutablePayload CaptureCursorField(
            Func<NativeLayoutBucketGroupCursor, int> field)
        {
            NativeLayoutCursorState cursors = CaptureCursorsForHash();
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(StateHashSchemaVersion);
            writer.Write(cursors.Groups.Count);
            foreach (NativeLayoutBucketGroupCursor cursor in cursors.Groups)
                writer.Write(field(cursor));
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        private ImmutablePayload CaptureCursorTime()
        {
            NativeLayoutCursorState cursors = CaptureCursorsForHash();
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(StateHashSchemaVersion);
            writer.Write(cursors.Groups.Count);
            foreach (NativeLayoutBucketGroupCursor cursor in cursors.Groups)
                writer.Write(cursor.AccumulatedTime);
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        private sealed class NativeDelegateContributor
            : IReadOnlyStateHashContributor
        {
            private readonly Func<ImmutablePayload> _capture;
            public string ContributorId { get; }

            internal NativeDelegateContributor(
                string contributorId, Func<ImmutablePayload> capture)
            {
                ContributorId = contributorId;
                _capture = capture;
            }

            public ImmutablePayload CaptureCanonicalState() => _capture();
        }

        /// <summary>
        /// The native step's scalars, as a contributor of their own.
        /// </summary>
        /// <remarks>
        /// Split out from the layout/cursor digest purely so a desync can be
        /// attributed. Bundled together, all a mismatch said was "native state
        /// differs", which covers the sim clock, the step plan, the bucket
        /// layout and the bucket cursors -- four unrelated causes. Two entries
        /// in the seal cost nothing and say which half moved.
        /// </remarks>
        public IReadOnlyStateHashContributor SimStepContributor
            => new NativeSimStepContributor(this);

        /// <summary>
        /// Native state split to field granularity, so a desync names the field.
        /// </summary>
        /// <remarks>
        /// The two bucket cursors have different drivers -- nextUpdateIndex
        /// advances on accumulated time, nextBucketFrame advances on bucket
        /// registration -- so lumping them together cannot distinguish "the
        /// graph gained a state machine on one side" from "the two sides
        /// stepped the ring at different moments". Each real-machine round trip
        /// costs minutes, so this splits all the way down in one pass.
        /// </remarks>
        /// <summary>
        /// Recorded on every seal, deliberately excluded from the hash.
        /// </summary>
        /// <remarks>
        /// nextBucketFrame advances once per AddBucket, so it is a count of
        /// every bucket this process has ever registered -- a property of the
        /// machine's history, not of the world. Two peers cannot agree on it,
        /// and restoring it does not help because subsequent registrations
        /// still happen at different moments. It was the only quantity
        /// disagreeing at tick 131 while the eight covered contributors
        /// matched. That observation did not establish physical-state equality.
        /// The registration cursor remains visible in the seal for diagnosis.
        /// </remarks>
        /// <remarks>
        /// Per-window random states are diagnostic until the complete draw
        /// stream has been validated for synchronization. Known presentation
        /// consumers, including the deferred FX spawner, now have isolation
        /// patches; that does not establish coverage of every consumer. A
        /// difference here is reported without changing the combined digest
        /// or the existing StateHashMismatch policy for formal contributors.
        /// </remarks>
        public IReadOnlyList<IReadOnlyStateHashContributor> ObservationContributors
        {
            get
            {
                var observations = new List<IReadOnlyStateHashContributor>
                {
                    new NativeDelegateContributor(
                        "native.cursor-frame.v7",
                        () => CaptureCursorField(cursor => cursor.NextBucketFrame)),
                    new NativeThermalObjectObservation(),
                };
                observations.AddRange(
                    CanonicalRandomWindowObservation.Contributors);
                return observations;
            }
        }

        public IReadOnlyList<IReadOnlyStateHashContributor> SplitContributors
            => new IReadOnlyStateHashContributor[]
            {
                _physicalGrid,
                new NativeSimStepContributor(this),
                new NativeDelegateContributor(
                    "native.cursor-index.v7",
                    () => CaptureCursorField(cursor => cursor.NextUpdateIndex)),
                new NativeDelegateContributor(
                    "native.cursor-framecount.v7",
                    () => CaptureCursorField(cursor => cursor.FrameCount)),
                new NativeDelegateContributor(
                    "native.cursor-time.v7", CaptureCursorTime),
            };

        private ImmutablePayload CaptureSimStepState()
        {
            lock (_gate)
            {
                Game game = RequireGame();
                CanonicalNativeStepPlan plan = _currentPlan
                    ?? throw new InvalidOperationException(
                        "Canonical native state has no completed current plan.");
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
                writer.Write(StateHashSchemaVersion);
                writer.Write((float)_simDeltaTime.GetValue(game));
                writer.Write((int)_simSubTick.GetValue(game));
                writer.Write((bool)_hasFirstSimTickRun.GetValue(game));
                writer.Write(CanonicalGameplayPause.IsPaused);
                writer.Write(plan.SchemaVersion);
                writer.Write(plan.DeltaTime);
                NativeIdentity.WriteCanonicalCraftState(writer);
                writer.Flush();
                return new ImmutablePayload(stream.ToArray());
            }
        }

        private sealed class NativeSimStepContributor
            : IReadOnlyStateHashContributor
        {
            private readonly NativeCanonicalSimulationStatePort _owner;

            internal NativeSimStepContributor(
                NativeCanonicalSimulationStatePort owner)
                => _owner = owner ?? throw new ArgumentNullException(nameof(owner));

            public string ContributorId => "native.sim-step.v8";
            public ImmutablePayload CaptureCanonicalState()
                => _owner.CaptureSimStepState();
        }

        private void FinishExecution(SimulationTickLease lease)
        {
            if (lease == null) throw new ArgumentNullException(nameof(lease));
            lock (_gate)
            {
                if (!ReferenceEquals(_activeLease, lease))
                    throw new InvalidOperationException(
                        "Canonical native execution lease does not match.");
                _activeLease = null;
                _armedPlan = null;
                InvalidateCursorHashCache();
            }
        }

        private void RequireNativeStateAvailable()
        {
            RequireGame();
            if (StateMachineUpdater.Instance == null)
                throw new InvalidOperationException(
                    "StateMachineUpdater cursor state is unavailable; native execution is closed.");
            RequireCanonicalCursorProof();
        }

        private NativeLayoutManifest RequireCanonicalCursorProof()
        {
            StateMachineUpdater updater = StateMachineUpdater.Instance
                ?? throw new InvalidOperationException(
                    "StateMachineUpdater instance is unavailable.");
            if (_simBucketGroups.GetValue(updater) == null
                || _nextUpdateIndex == null
                || _nextBucketFrame == null
                || _accumulatedTime == null
                || _bucketFrames == null)
                throw new InvalidOperationException(
                    "StateMachineUpdater cursor ABI is unavailable.");
            return _layout.RequireCurrentManifest();
        }

        private NativeLayoutCursorState CaptureLiveCursorState(
            NativeLayoutManifest manifest)
        {
            NativeLayoutCursorState result = CaptureUnsealedLiveCursorState();
            // Same reason as in Restore: the sealed manifest describes the
            // world as it was when it finished loading, and the live graph has
            // moved on by the time anything captures. Shape still holds.
            _layout.ValidateCursorShape(manifest, result);
            return result;
        }

        internal NativeLayoutCursorState CaptureUnsealedLiveCursorState()
        {
            StateMachineUpdater updater = StateMachineUpdater.Instance;
            if (!(_simBucketGroups.GetValue(updater) is IEnumerable groups))
                throw new InvalidOperationException("Native simulation bucket groups are unavailable.");
            var cursors = new List<NativeLayoutBucketGroupCursor>();
            foreach (object value in groups)
            {
                if (!(value is StateMachineUpdater.BucketGroup group))
                    throw new InvalidOperationException("Unknown Native simulation bucket group is terminal.");
                if (!(_bucketFrames.GetValue(group) is IList frames) || frames.Count <= 0)
                    throw new InvalidOperationException("Native simulation bucket frames are unavailable.");
                cursors.Add(new NativeLayoutBucketGroupCursor(
                    cursors.Count,
                    ReadInt(_nextUpdateIndex, group),
                    ReadInt(_nextBucketFrame, group),
                    frames.Count,
                    Convert.ToSingle(_accumulatedTime.GetValue(group))));
            }
            if (cursors.Count == 0)
                throw new InvalidOperationException("Native simulation has no bucket cursor groups.");
            return new NativeLayoutCursorState(cursors);
        }

        private NativeLayoutManifest BuildLiveManifest(
            CanonicalEpochGeneration generation,
            long layoutEpoch)
        {
            StateMachineUpdater updater = StateMachineUpdater.Instance
                ?? throw new InvalidOperationException(
                    "StateMachineUpdater instance is unavailable.");
            if (!(_simBucketGroups.GetValue(updater) is IList groups)
                || groups.Count != 5)
                throw new InvalidOperationException(
                    "Native simulation bucket group ABI is not the expected five-rate graph.");
            var registrations = new List<NativeLayoutRegistration>();
            var cursors = new List<NativeLayoutBucketGroupCursor>(groups.Count);
            for (int groupIndex = 0; groupIndex < groups.Count; groupIndex++)
            {
                if (!(groups[groupIndex] is StateMachineUpdater.BucketGroup group)
                    || !(_bucketFrames.GetValue(group) is IList frames)
                    || frames.Count <= 0)
                    throw new InvalidOperationException(
                        "Native live simulation bucket group is malformed.");
                cursors.Add(new NativeLayoutBucketGroupCursor(
                    groupIndex,
                    ReadInt(_nextUpdateIndex, group),
                    ReadInt(_nextBucketFrame, group),
                    frames.Count,
                    Convert.ToSingle(_accumulatedTime.GetValue(group))));
                for (int frame = 0; frame < frames.Count; frame++)
                {
                    if (!(frames[frame] is IList frameItems))
                        throw new InvalidOperationException(
                            "Native live simulation bucket frame is malformed.");
                    // StateMachineUpdater.BucketGroup pre-creates every frame
                    // empty and fills them round robin, so any group holding
                    // fewer buckets than it has frames -- the SIM_4000ms group
                    // alone has 240 -- legitimately carries empty frames. Which
                    // frames are empty depends on how many buckets have
                    // registered by the time the layout is sealed, so rejecting
                    // them failed host activation intermittently.
                    for (int slot = 0; slot < frameItems.Count; slot++)
                    {
                        object bucket = frameItems[slot]
                            ?? throw new InvalidOperationException(
                                "Native live simulation bucket graph contains a null slot.");
                        FieldInfo frameField = AccessTools.Field(bucket.GetType(), "frame");
                        string name = _bucketName.GetValue(bucket) as string;
                        string bucketType = bucket.GetType().FullName;
                        if (frameField == null
                            || Convert.ToInt32(frameField.GetValue(bucket)) != frame
                            || string.IsNullOrWhiteSpace(name)
                            || string.IsNullOrWhiteSpace(bucketType))
                            throw new InvalidOperationException(
                                "Native live simulation bucket identity is unavailable.");
                        registrations.Add(
                            NativeLayoutRegistration.FromLiveBucketGraph(
                                registrations.Count,
                                bucketType,
                                name,
                                groupIndex + 3,
                                groupIndex,
                                frame,
                                slot));
                    }
                }
            }
            if (registrations.Count == 0)
                throw new InvalidOperationException(
                    "Native live simulation bucket graph has no registrations.");
            // Every seal and every identity check goes through here, so this
            // line is what lets the two sides' counts be compared directly
            // instead of inferred from when a mismatch happens to fire.
            Diagnostics.ProductionLog.Log(
                "[live-layout] built manifest for generation "
                + generation.Value + " epoch " + layoutEpoch + " with "
                + registrations.Count + " registrations.");
            return new NativeLayoutManifest(
                FirstpassAssemblySha256,
                generation,
                layoutEpoch,
                registrations,
                new NativeLayoutCursorState(cursors));
        }

        private void ValidateLiveBucketLayout(NativeLayoutManifest manifest)
        {
            StateMachineUpdater updater = StateMachineUpdater.Instance
                ?? throw new InvalidOperationException("StateMachineUpdater instance is unavailable.");
            if (!(_simBucketGroups.GetValue(updater) is IEnumerable groups))
                throw new InvalidOperationException("Native simulation bucket groups are unavailable.");
            var groupList = groups.Cast<object>().ToArray();
            foreach (NativeLayoutRegistration registration in manifest.Registrations)
            {
                if (registration.GroupIndex >= groupList.Length
                    || !(groupList[registration.GroupIndex] is StateMachineUpdater.BucketGroup group)
                    || !(_bucketFrames.GetValue(group) is IList frames)
                    || registration.Frame >= frames.Count
                    || !(frames[registration.Frame] is IList frame)
                    || registration.FrameLocalSlot >= frame.Count)
                    throw new InvalidOperationException("Native live layout does not contain the manifest slot.");
                object bucket = frame[registration.FrameLocalSlot];
                if (bucket == null)
                    throw new InvalidOperationException("Native live layout contains a null manifest bucket.");
                FieldInfo frameField = AccessTools.Field(bucket.GetType(), "frame");
                string actualName = _bucketName.GetValue(bucket) as string;
                int actualFrame = frameField == null
                    ? -1
                    : Convert.ToInt32(frameField.GetValue(bucket));
                string actualType = bucket.GetType().FullName;
                if (frameField == null
                    || !string.Equals(actualName,
                        registration.Name, StringComparison.Ordinal)
                    || actualFrame != registration.Frame
                    || !string.Equals(actualType,
                        registration.BucketType, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        string.Concat(
                            "Native live bucket identity diverges from the manifest: expected=",
                            registration.GroupIndex, "/", registration.Frame, "/",
                            registration.FrameLocalSlot, "/", registration.BucketType,
                            "/", registration.Name, ";actual=", actualType, "/",
                            actualFrame, "/", actualName ?? "<null>"));
                }
            }
        }

        private void RestoreCursorState(NativeLayoutCursorState cursors)
        {
            if (!(_simBucketGroups.GetValue(StateMachineUpdater.Instance) is IEnumerable groups))
                throw new InvalidOperationException("Native simulation bucket groups are unavailable.");
            object[] groupList = groups.Cast<object>().ToArray();
            if (groupList.Length != cursors.Groups.Count)
                throw new InvalidOperationException("Native cursor group count diverges from the manifest.");
            foreach (NativeLayoutBucketGroupCursor cursor in cursors.Groups)
            {
                if (!(groupList[cursor.GroupIndex] is StateMachineUpdater.BucketGroup group))
                    throw new InvalidOperationException("Unknown Native cursor group is terminal.");
                if (!(_bucketFrames.GetValue(group) is IList frames)
                    || frames.Count != cursor.FrameCount)
                    throw new InvalidOperationException("Native cursor frame count diverges from the manifest.");
                _nextUpdateIndex.SetValue(group, cursor.NextUpdateIndex);
                _nextBucketFrame.SetValue(group, cursor.NextBucketFrame);
                // Without this the joiner resumes with the right index but the
                // wrong distance to its next AdvanceOneSubTick, and the two
                // sides step the cursor on different ticks.
                _accumulatedTime.SetValue(group, cursor.AccumulatedTime);
            }
        }

        private static int ReadInt(FieldInfo field, object instance)
            => Convert.ToInt32(field.GetValue(instance));

        private ICanonicalNativeLayoutPort RequireLayoutPort()
            => _layout as ICanonicalNativeLayoutPort
                ?? throw new InvalidOperationException(
                    "native layout provider does not expose the canonical layout seam.");

        private static Game RequireGame()
            => Game.Instance ?? throw new InvalidOperationException(
                "Native has no active Game instance for canonical simulation state.");

        private static FieldInfo RequireField(Type declaringType, string name, Type expectedType)
        {
            FieldInfo field = AccessTools.Field(declaringType, name)
                ?? throw new MissingFieldException(declaringType.FullName, name);
            if (expectedType != null && field.FieldType != expectedType)
                throw new MissingFieldException(
                    $"Native field '{declaringType.FullName}.{name}' has unexpected type.");
            return field;
        }

        private static void ValidateFirstpassAssemblyFingerprint()
        {
            string path = typeof(StateMachineUpdater).Assembly.Location;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new InvalidOperationException(
                    "Native Assembly-CSharp-firstpass location is unavailable.");
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            string actual = string.Concat(sha.ComputeHash(stream).Select(value => value.ToString("x2")));
            if (!string.Equals(actual, FirstpassAssemblySha256, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"Native Assembly-CSharp-firstpass fingerprint mismatch: {actual}.");
        }

#if DEBUG
        internal string CaptureDebugLayoutState()
            => _layout.CurrentManifest == null
                ? "unbound"
                : "live-bucket-graph";
#endif

        private static CanonicalNativeSimulationState DecodeNativeSimulationState(
            NativeSimulationState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (state.SchemaVersion != SnapshotSchemaVersion)
                throw new InvalidDataException("Canonical native simulation snapshot schema is unsupported.");
            using var stream = new MemoryStream(state.Payload.ToArray(), false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            float simDeltaTime = reader.ReadSingle();
            int simSubTick = reader.ReadInt32();
            byte firstTickValue = reader.ReadByte();
            if (firstTickValue > 1)
                throw new InvalidDataException("Canonical native first-tick flag is malformed.");
            bool hasFirstSimTickRun = firstTickValue == 1;
            byte pauseValue = reader.ReadByte();
            if (pauseValue > 1)
                throw new InvalidDataException("Canonical gameplay pause flag is malformed.");
            var plan = new CanonicalNativeStepPlan(reader.ReadInt32(), reader.ReadSingle());
            int layoutLength = reader.ReadInt32();
            long remaining = stream.Length - stream.Position;
            if (layoutLength <= 0 || layoutLength != remaining)
                throw new InvalidDataException("Canonical native layout payload is malformed.");
            byte[] layout = reader.ReadBytes(layoutLength);
            if (layout.Length != layoutLength || stream.Position != stream.Length)
                throw new InvalidDataException("Canonical native simulation snapshot is truncated.");
            NativeLayoutManifest manifest;
            NativeLayoutCursorState cursors;
            NativeLayoutSnapshotCodec.Decode(new ImmutablePayload(layout), out manifest, out cursors);
            return new CanonicalNativeSimulationState(
                simDeltaTime,
                simSubTick,
                hasFirstSimTickRun,
                plan,
                new ImmutablePayload(layout),
                pauseValue == 1);
        }
    }
}
