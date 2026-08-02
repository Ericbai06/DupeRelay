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

namespace ONI_Together.Multiplayer.GameBridge.U59.Simulation
{
    public sealed class U59CanonicalSimulationStatePort
        : ICanonicalNativeSimulationStatePort,
          ICanonicalNativeLayoutPort
    {
        private const int SnapshotSchemaVersion = 3;
        public const string U59FirstpassAssemblySha256 =
            "a5e6ecac282327854f203b7f85e7628219ceb5aa05d9a87d23c2f097d2a97397";
        private readonly object _gate = new object();
        private readonly FieldInfo _simDeltaTime;
        private readonly FieldInfo _simSubTick;
        private readonly FieldInfo _hasFirstSimTickRun;
        private readonly FieldInfo _simBucketGroups;
        private readonly FieldInfo _nextUpdateIndex;
        private readonly FieldInfo _nextBucketFrame;
        private readonly FieldInfo _bucketFrames;
        private readonly IU59NativeLayoutStateAccessor _layout;
        private CanonicalNativeStepPlan _armedPlan;
        private CanonicalNativeStepPlan _currentPlan;
        private SimulationTickLease _activeLease;

        public string ContributorId => "u59.native-simulation-state.v3";
        public IU59NativeLayoutStateAccessor LayoutState => _layout;

        public U59NativeLayoutManifest SealFresh(
            CanonicalEpochGeneration generation)
            => RequireLayoutPort().SealFresh(generation);

        public U59NativeLayoutManifest RequireClientLayout(
            CanonicalEpochGeneration generation,
            NativeSimulationState snapshotState)
            => RequireLayoutPort().RequireClientLayout(generation, snapshotState);

        public U59NativeLayoutTransitionScope BeginSuccessor(
            U59NativeLayoutTransition transition)
            => RequireLayoutPort().BeginSuccessor(transition);

        public U59NativeLayoutManifest SealSuccessor(
            U59NativeLayoutTransitionScope scope)
            => RequireLayoutPort().SealSuccessor(scope);

        public U59CanonicalSimulationStatePort()
            : this(new U59NativeLayoutPort())
        {
        }

        internal U59CanonicalSimulationStatePort(
            IU59NativeLayoutStateAccessor layout)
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
            _bucketFrames = RequireField(
                typeof(StateMachineUpdater.BucketGroup), "bucketFrames", null);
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

        public NativeSimulationInvocation CreateInvocation()
        {
            lock (_gate)
            {
                return _armedPlan == null
                    ? new NativeSimulationInvocation.OrdinaryNativeCall()
                    : new NativeSimulationInvocation.ArmedCanonicalPlan(_armedPlan);
            }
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
                U59NativeLayoutManifest manifest = RequireCanonicalCursorProof();
                U59NativeLayoutCursorState cursors = CaptureLiveCursorState(manifest);
                ImmutablePayload layoutState = U59NativeLayoutSnapshotCodec.Encode(
                    manifest, cursors);
                return new CanonicalNativeSimulationState(
                    (float)_simDeltaTime.GetValue(game),
                    (int)_simSubTick.GetValue(game),
                    (bool)_hasFirstSimTickRun.GetValue(game),
                    plan,
                    layoutState);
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
                U59NativeLayoutManifest snapshotManifest;
                U59NativeLayoutCursorState cursors;
                U59NativeLayoutSnapshotCodec.Decode(
                    state.StateMachineBucketCursors,
                    out snapshotManifest,
                    out cursors);
                U59NativeLayoutManifest current = RequireCanonicalCursorProof();
                current.RequireSameIdentity(snapshotManifest);
                _layout.ValidateCursorShape(current, cursors);
                ValidateLiveBucketLayout(current);
                RestoreCursorState(cursors);
                _simDeltaTime.SetValue(game, state.SimDeltaTime);
                _simSubTick.SetValue(game, state.SimSubTick);
                _hasFirstSimTickRun.SetValue(game, state.HasFirstSimTickRun);
                _currentPlan = state.CurrentPlan;
            }
        }

        public NativeSimulationState CaptureNativeSimulationState()
        {
            CanonicalNativeSimulationState state = Capture();
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(state.SimDeltaTime);
            writer.Write(state.SimSubTick);
            writer.Write(state.HasFirstSimTickRun);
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
            U59NativeLayoutManifest manifest;
            U59NativeLayoutCursorState cursors;
            U59NativeLayoutSnapshotCodec.Decode(
                decoded.StateMachineBucketCursors, out manifest, out cursors);
            U59NativeLayoutManifest current = RequireCanonicalCursorProof();
            current.RequireSameIdentity(manifest);
            _layout.ValidateCursorShape(current, cursors);
        }

        public void RestoreNativeSimulationState(NativeSimulationState state)
            => Restore(DecodeNativeSimulationState(state));

        public ImmutablePayload CaptureCanonicalState()
        {
            NativeSimulationState state = CaptureNativeSimulationState();
            byte[] payload = state.Payload.ToArray();
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(state.SchemaVersion);
            writer.Write(payload.Length);
            writer.Write(payload);
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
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

        private U59NativeLayoutManifest RequireCanonicalCursorProof()
        {
            StateMachineUpdater updater = StateMachineUpdater.Instance
                ?? throw new InvalidOperationException(
                    "StateMachineUpdater instance is unavailable.");
            if (_simBucketGroups.GetValue(updater) == null
                || _nextUpdateIndex == null
                || _nextBucketFrame == null
                || _bucketFrames == null)
                throw new InvalidOperationException(
                    "StateMachineUpdater cursor ABI is unavailable.");
            return _layout.RequireCurrentManifest();
        }

        private U59NativeLayoutCursorState CaptureLiveCursorState(
            U59NativeLayoutManifest manifest)
        {
            U59NativeLayoutCursorState result = CaptureUnsealedLiveCursorState();
            _layout.ValidateCursorShape(manifest, result);
            ValidateLiveBucketLayout(manifest);
            return result;
        }

        internal U59NativeLayoutCursorState CaptureUnsealedLiveCursorState()
        {
            StateMachineUpdater updater = StateMachineUpdater.Instance;
            if (!(_simBucketGroups.GetValue(updater) is IEnumerable groups))
                throw new InvalidOperationException("U59 simulation bucket groups are unavailable.");
            var cursors = new List<U59NativeLayoutBucketGroupCursor>();
            foreach (object value in groups)
            {
                if (!(value is StateMachineUpdater.BucketGroup group))
                    throw new InvalidOperationException("Unknown U59 simulation bucket group is terminal.");
                if (!(_bucketFrames.GetValue(group) is IList frames) || frames.Count <= 0)
                    throw new InvalidOperationException("U59 simulation bucket frames are unavailable.");
                cursors.Add(new U59NativeLayoutBucketGroupCursor(
                    cursors.Count,
                    ReadInt(_nextUpdateIndex, group),
                    ReadInt(_nextBucketFrame, group),
                    frames.Count));
            }
            if (cursors.Count == 0)
                throw new InvalidOperationException("U59 simulation has no bucket cursor groups.");
            return new U59NativeLayoutCursorState(cursors);
        }

        private void ValidateLiveBucketLayout(U59NativeLayoutManifest manifest)
        {
            StateMachineUpdater updater = StateMachineUpdater.Instance
                ?? throw new InvalidOperationException("StateMachineUpdater instance is unavailable.");
            if (!(_simBucketGroups.GetValue(updater) is IEnumerable groups))
                throw new InvalidOperationException("U59 simulation bucket groups are unavailable.");
            var groupList = groups.Cast<object>().ToArray();
            foreach (U59NativeLayoutRegistration registration in manifest.Registrations)
            {
                if (registration.GroupIndex >= groupList.Length
                    || !(groupList[registration.GroupIndex] is StateMachineUpdater.BucketGroup group)
                    || !(_bucketFrames.GetValue(group) is IList frames)
                    || registration.Frame >= frames.Count
                    || !(frames[registration.Frame] is IList frame)
                    || registration.FrameLocalSlot >= frame.Count)
                    throw new InvalidOperationException("U59 live layout does not contain the manifest slot.");
                object bucket = frame[registration.FrameLocalSlot];
                if (bucket == null)
                    throw new InvalidOperationException("U59 live layout contains a null manifest bucket.");
                FieldInfo nameField = AccessTools.Field(bucket.GetType(), "name");
                FieldInfo frameField = AccessTools.Field(bucket.GetType(), "frame");
                if (nameField == null || frameField == null
                    || !string.Equals(nameField.GetValue(bucket) as string,
                        registration.Name, StringComparison.Ordinal)
                    || Convert.ToInt32(frameField.GetValue(bucket)) != registration.Frame
                    || !string.Equals(bucket.GetType().FullName,
                        registration.BucketType, StringComparison.Ordinal))
                    throw new InvalidOperationException("U59 live bucket identity diverges from the manifest.");
            }
        }

        private void RestoreCursorState(U59NativeLayoutCursorState cursors)
        {
            if (!(_simBucketGroups.GetValue(StateMachineUpdater.Instance) is IEnumerable groups))
                throw new InvalidOperationException("U59 simulation bucket groups are unavailable.");
            object[] groupList = groups.Cast<object>().ToArray();
            if (groupList.Length != cursors.Groups.Count)
                throw new InvalidOperationException("U59 cursor group count diverges from the manifest.");
            foreach (U59NativeLayoutBucketGroupCursor cursor in cursors.Groups)
            {
                if (!(groupList[cursor.GroupIndex] is StateMachineUpdater.BucketGroup group))
                    throw new InvalidOperationException("Unknown U59 cursor group is terminal.");
                if (!(_bucketFrames.GetValue(group) is IList frames)
                    || frames.Count != cursor.FrameCount)
                    throw new InvalidOperationException("U59 cursor frame count diverges from the manifest.");
                _nextUpdateIndex.SetValue(group, cursor.NextUpdateIndex);
                _nextBucketFrame.SetValue(group, cursor.NextBucketFrame);
            }
        }

        private static int ReadInt(FieldInfo field, object instance)
            => Convert.ToInt32(field.GetValue(instance));

        private ICanonicalNativeLayoutPort RequireLayoutPort()
            => _layout as ICanonicalNativeLayoutPort
                ?? throw new InvalidOperationException(
                    "U59 native layout provider does not expose the canonical layout seam.");

        private static Game RequireGame()
            => Game.Instance ?? throw new InvalidOperationException(
                "U59 has no active Game instance for canonical simulation state.");

        private static FieldInfo RequireField(Type declaringType, string name, Type expectedType)
        {
            FieldInfo field = AccessTools.Field(declaringType, name)
                ?? throw new MissingFieldException(declaringType.FullName, name);
            if (expectedType != null && field.FieldType != expectedType)
                throw new MissingFieldException(
                    $"U59 field '{declaringType.FullName}.{name}' has unexpected type.");
            return field;
        }

        private static void ValidateFirstpassAssemblyFingerprint()
        {
            string path = typeof(StateMachineUpdater).Assembly.Location;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new InvalidOperationException(
                    "U59 Assembly-CSharp-firstpass location is unavailable.");
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            string actual = string.Concat(sha.ComputeHash(stream).Select(value => value.ToString("x2")));
            if (!string.Equals(actual, U59FirstpassAssemblySha256, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"U59 Assembly-CSharp-firstpass fingerprint mismatch: {actual}.");
        }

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
            var plan = new CanonicalNativeStepPlan(reader.ReadInt32(), reader.ReadSingle());
            int layoutLength = reader.ReadInt32();
            long remaining = stream.Length - stream.Position;
            if (layoutLength <= 0 || layoutLength != remaining)
                throw new InvalidDataException("Canonical U59 native layout payload is malformed.");
            byte[] layout = reader.ReadBytes(layoutLength);
            if (layout.Length != layoutLength || stream.Position != stream.Length)
                throw new InvalidDataException("Canonical native simulation snapshot is truncated.");
            U59NativeLayoutManifest manifest;
            U59NativeLayoutCursorState cursors;
            U59NativeLayoutSnapshotCodec.Decode(new ImmutablePayload(layout), out manifest, out cursors);
            return new CanonicalNativeSimulationState(
                simDeltaTime,
                simSubTick,
                hasFirstSimTickRun,
                plan,
                new ImmutablePayload(layout));
        }
    }
}
