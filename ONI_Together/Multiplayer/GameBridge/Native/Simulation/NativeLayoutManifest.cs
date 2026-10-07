using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    public enum NativeLayoutObservationKind
    {
        LiveBucketGraph = 2
    }

    public sealed class NativeLayoutBucketGroupCursor : IEquatable<NativeLayoutBucketGroupCursor>
    {
        public int GroupIndex { get; }
        public int NextUpdateIndex { get; }
        public int NextBucketFrame { get; }
        public int FrameCount { get; }

        /// <summary>
        /// The bucket group's unspent time, carried with the cursor it drives.
        /// </summary>
        /// <remarks>
        /// NextUpdateIndex does not advance on a tick, it advances when
        /// accumulatedTime crosses secondsPerSubTick -- decompiled
        /// StateMachineUpdater.BucketGroup.InternalAdvance does
        /// `accumulatedTime += dt; while (accumulatedTime >= secondsPerSubTick)
        /// { AdvanceOneSubTick(...); accumulatedTime -= secondsPerSubTick; }`.
        /// Restoring the index without the remainder hands the joiner a cursor
        /// at the right place but a different distance from its next step, so
        /// the two sides step on different ticks. Measured: identical hashes at
        /// tick 141, native contributor alone diverging at 142, with the other
        /// three contributors agreeing at both.
        /// </remarks>
        public float AccumulatedTime { get; }

        public NativeLayoutBucketGroupCursor(
            int groupIndex,
            int nextUpdateIndex,
            int nextBucketFrame,
            int frameCount,
            float accumulatedTime)
        {
            if (groupIndex < 0) throw new ArgumentOutOfRangeException(nameof(groupIndex));
            if (nextUpdateIndex < 0) throw new ArgumentOutOfRangeException(nameof(nextUpdateIndex));
            if (nextBucketFrame < 0) throw new ArgumentOutOfRangeException(nameof(nextBucketFrame));
            if (frameCount <= 0) throw new ArgumentOutOfRangeException(nameof(frameCount));
            if (nextBucketFrame >= frameCount)
                throw new ArgumentOutOfRangeException(nameof(nextBucketFrame));
            if (float.IsNaN(accumulatedTime) || float.IsInfinity(accumulatedTime))
                throw new ArgumentOutOfRangeException(nameof(accumulatedTime));
            GroupIndex = groupIndex;
            NextUpdateIndex = nextUpdateIndex;
            NextBucketFrame = nextBucketFrame;
            FrameCount = frameCount;
            AccumulatedTime = accumulatedTime;
        }

        public bool Equals(NativeLayoutBucketGroupCursor other)
            => other != null
                && GroupIndex == other.GroupIndex
                && NextUpdateIndex == other.NextUpdateIndex
                && NextBucketFrame == other.NextBucketFrame
                && FrameCount == other.FrameCount
                && BitConverter.SingleToInt32Bits(AccumulatedTime)
                    == BitConverter.SingleToInt32Bits(other.AccumulatedTime);

        public override bool Equals(object obj) => Equals(obj as NativeLayoutBucketGroupCursor);
        public override int GetHashCode()
            => (((GroupIndex * 397) ^ NextUpdateIndex) * 397
                ^ NextBucketFrame * 397 ^ FrameCount) * 397
                ^ BitConverter.SingleToInt32Bits(AccumulatedTime);
    }

    public sealed class NativeLayoutCursorState : IEquatable<NativeLayoutCursorState>
    {
        public const int SchemaVersion = 5;
        private readonly NativeLayoutBucketGroupCursor[] _groups;
        public IReadOnlyList<NativeLayoutBucketGroupCursor> Groups
            => Array.AsReadOnly(_groups);
        public ImmutablePayload Payload { get; }

        public NativeLayoutCursorState(
            IEnumerable<NativeLayoutBucketGroupCursor> groups)
        {
            if (groups == null) throw new ArgumentNullException(nameof(groups));
            _groups = groups.ToArray();
            if (_groups.Length == 0)
                throw new ArgumentException("At least one simulation bucket group is required.", nameof(groups));
            for (int index = 0; index < _groups.Length; index++)
            {
                NativeLayoutBucketGroupCursor group = _groups[index]
                    ?? throw new ArgumentException("A cursor group is required.", nameof(groups));
                if (group.GroupIndex != index)
                    throw new ArgumentException("Cursor groups must use canonical live-graph order.", nameof(groups));
            }
            Payload = new ImmutablePayload(Encode(_groups));
        }

        public static NativeLayoutCursorState Decode(ImmutablePayload payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            using var stream = new MemoryStream(payload.ToArray(), false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            if (reader.ReadInt32() != SchemaVersion)
                throw new InvalidDataException("native layout cursor schema is unsupported.");
            int count = reader.ReadInt32();
            if (count <= 0 || count > 4096)
                throw new InvalidDataException("native layout cursor group count is malformed.");
            var groups = new List<NativeLayoutBucketGroupCursor>(count);
            for (int index = 0; index < count; index++)
                groups.Add(new NativeLayoutBucketGroupCursor(
                    reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(),
                    reader.ReadInt32(), reader.ReadSingle()));
            if (stream.Position != stream.Length)
                throw new InvalidDataException("native layout cursor payload has trailing bytes.");
            return new NativeLayoutCursorState(groups);
        }

        public bool HasSameShape(NativeLayoutCursorState other)
        {
            if (other == null || _groups.Length != other._groups.Length)
                return false;
            for (int index = 0; index < _groups.Length; index++)
            {
                NativeLayoutBucketGroupCursor left = _groups[index];
                NativeLayoutBucketGroupCursor right = other._groups[index];
                if (left.FrameCount != right.FrameCount)
                    return false;
            }
            return true;
        }

        public bool Equals(NativeLayoutCursorState other)
            => other != null && Payload.Equals(other.Payload);
        public override bool Equals(object obj) => Equals(obj as NativeLayoutCursorState);
        public override int GetHashCode() => Payload.GetHashCode();

        private static byte[] Encode(IReadOnlyList<NativeLayoutBucketGroupCursor> groups)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(SchemaVersion);
            writer.Write(groups.Count);
            foreach (NativeLayoutBucketGroupCursor group in groups)
            {
                writer.Write(group.GroupIndex);
                writer.Write(group.NextUpdateIndex);
                writer.Write(group.NextBucketFrame);
                writer.Write(group.FrameCount);
                writer.Write(group.AccumulatedTime);
            }
            writer.Flush();
            return stream.ToArray();
        }
    }

    public sealed class NativeLayoutRegistration : IEquatable<NativeLayoutRegistration>
    {
        public int GlobalOrder { get; }
        public NativeLayoutObservationKind ObservationKind { get; }
        public string StableKey { get; }
        public string BucketType { get; }
        public string Name { get; }
        public int Rate { get; }
        public int GroupIndex { get; }
        public int Frame { get; }
        public int FrameLocalSlot { get; }

        internal static NativeLayoutRegistration FromLiveBucketGraph(
            int globalOrder,
            string bucketType,
            string name,
            int rate,
            int groupIndex,
            int frame,
            int frameLocalSlot)
        {
            if (rate < 3 || rate > 7)
                throw new InvalidDataException("Live Native simulation bucket rate is malformed.");
            string stableKey = string.Join(
                "|",
                "live-bucket-graph",
                rate,
                groupIndex,
                frame,
                frameLocalSlot,
                bucketType,
                name);
            return new NativeLayoutRegistration(
                globalOrder,
                NativeLayoutObservationKind.LiveBucketGraph,
                stableKey,
                bucketType,
                name,
                rate,
                groupIndex,
                frame,
                frameLocalSlot);
        }

        private NativeLayoutRegistration(
            int globalOrder,
            NativeLayoutObservationKind observationKind,
            string stableKey,
            string bucketType,
            string name,
            int rate,
            int groupIndex,
            int frame,
            int frameLocalSlot)
        {
            if (globalOrder < 0 || groupIndex < 0 || frame < 0 || frameLocalSlot < 0)
                throw new InvalidDataException("Serialized Native layout registration index is malformed.");
            if (rate < 3 || rate > 7)
                throw new InvalidDataException("Serialized Native layout registration rate is malformed.");
            ObservationKind = observationKind;
            if (observationKind != NativeLayoutObservationKind.LiveBucketGraph)
                throw new InvalidDataException(
                "Serialized Native layout observation kind is unknown.");
            GlobalOrder = globalOrder;
            StableKey = RequireSerializedText(stableKey);
            BucketType = RequireSerializedText(bucketType);
            Name = RequireSerializedText(name);
            Rate = rate;
            GroupIndex = groupIndex;
            Frame = frame;
            FrameLocalSlot = frameLocalSlot;
        }

        internal static NativeLayoutRegistration Decode(
            int globalOrder,
            NativeLayoutObservationKind observationKind,
            string stableKey,
            string bucketType,
            string name,
            int rate,
            int groupIndex,
            int frame,
            int frameLocalSlot)
            => new NativeLayoutRegistration(
                globalOrder, observationKind, stableKey,
                bucketType, name, rate,
                groupIndex, frame, frameLocalSlot);

        public bool Equals(NativeLayoutRegistration other)
            => other != null && CanonicalKey() == other.CanonicalKey();
        public override bool Equals(object obj) => Equals(obj as NativeLayoutRegistration);
        public override int GetHashCode() => CanonicalKey().GetHashCode();

        internal string CanonicalKey()
            => string.Join("|", GlobalOrder, ObservationKind, StableKey,
                BucketType, Name, Rate, GroupIndex,
                Frame, FrameLocalSlot);

        private static string RequireSerializedText(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 1_048_576)
                throw new InvalidDataException("Serialized Native layout registration text is malformed.");
            return value;
        }
    }

    public sealed class NativeLayoutManifest : IEquatable<NativeLayoutManifest>
    {
        public const int SchemaVersion = 3;
        private readonly NativeLayoutRegistration[] _registrations;
        public string AssemblyFingerprint { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long LayoutEpoch { get; }
        public IReadOnlyList<NativeLayoutRegistration> Registrations
            => Array.AsReadOnly(_registrations);
        public NativeLayoutCursorState CursorState { get; }
        public ImmutablePayload CanonicalBody { get; }
        public ImmutableDigest Digest => CanonicalBody.Digest;

        internal NativeLayoutManifest(
            string assemblyFingerprint,
            CanonicalEpochGeneration canonicalGeneration,
            long layoutEpoch,
            IEnumerable<NativeLayoutRegistration> registrations,
            NativeLayoutCursorState cursorState)
        {
            if (string.IsNullOrWhiteSpace(assemblyFingerprint))
                throw new ArgumentException("Native assembly fingerprint is required.", nameof(assemblyFingerprint));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (layoutEpoch <= 0) throw new ArgumentOutOfRangeException(nameof(layoutEpoch));
            if (registrations == null) throw new ArgumentNullException(nameof(registrations));
            if (cursorState == null) throw new ArgumentNullException(nameof(cursorState));
            _registrations = registrations.ToArray();
            if (_registrations.Length == 0)
                throw new ArgumentException("A canonical layout must contain simulation registrations.", nameof(registrations));
            for (int index = 0; index < _registrations.Length; index++)
            {
                NativeLayoutRegistration registration = _registrations[index]
                    ?? throw new ArgumentException("A layout registration is required.", nameof(registrations));
                if (registration.GlobalOrder != index)
                    throw new ArgumentException("Layout registrations must be in canonical live-graph order.", nameof(registrations));
                if (_registrations.Take(index).Any(previous => previous.StableKey == registration.StableKey))
                    throw new InvalidOperationException("Duplicate native layout stable key is terminal.");
            }
            AssemblyFingerprint = assemblyFingerprint;
            CanonicalGeneration = canonicalGeneration;
            LayoutEpoch = layoutEpoch;
            CursorState = cursorState;
            CanonicalBody = new ImmutablePayload(EncodeBody());
        }

        public bool Equals(NativeLayoutManifest other)
            => other != null && CanonicalBody.Equals(other.CanonicalBody);
        public override bool Equals(object obj) => Equals(obj as NativeLayoutManifest);
        public override int GetHashCode() => CanonicalBody.GetHashCode();

        public void RequireSameIdentity(NativeLayoutManifest other)
        {
            if (!Equals(other))
                throw new InvalidOperationException(
                    "native layout manifest identity mismatch. " + Describe(other));
        }

        /// <summary>
        /// Names what actually differs. The bare message says two multi-thousand
        /// entry bucket graphs disagree and nothing about where, which is not
        /// enough to tell a genuine layout divergence from a manifest read
        /// before the graph finished registering.
        /// </summary>
        private string Describe(NativeLayoutManifest other)
        {
            if (other == null) return "the other manifest is absent.";
            if (AssemblyFingerprint != other.AssemblyFingerprint)
                return "assembly fingerprints differ: " + AssemblyFingerprint
                    + " vs " + other.AssemblyFingerprint + ".";
            if (CanonicalGeneration != other.CanonicalGeneration)
                return "generations differ: " + CanonicalGeneration.Value
                    + " vs " + other.CanonicalGeneration.Value + ".";
            if (LayoutEpoch != other.LayoutEpoch)
                return "layout epochs differ: " + LayoutEpoch
                    + " vs " + other.LayoutEpoch + ".";
            if (Registrations.Count != other.Registrations.Count)
                return "registration counts differ: " + Registrations.Count
                    + " vs " + other.Registrations.Count + ". "
                    + DescribeExclusiveKinds(other);
            for (int index = 0; index < Registrations.Count; index++)
            {
                NativeLayoutRegistration mine = Registrations[index];
                NativeLayoutRegistration theirs = other.Registrations[index];
                if (mine.Equals(theirs)) continue;
                return "registration " + index + " of " + Registrations.Count
                    + " differs: " + DescribeRegistration(mine)
                    + " vs " + DescribeRegistration(theirs) + ".";
            }
            return "registrations agree; the cursor state or schema differs.";
        }

        /// <summary>
        /// When the counts differ, the interesting thing is which kinds of
        /// updater one side has and the other does not. Comparing by bucket
        /// type collapses thousands of per-entity registrations into a handful
        /// of names, which is what makes a 35-entry surplus readable.
        /// </summary>
        private string DescribeExclusiveKinds(NativeLayoutManifest other)
        {
            var mine = new Dictionary<string, int>(StringComparer.Ordinal);
            var theirs = new Dictionary<string, int>(StringComparer.Ordinal);
            Tally(Registrations, mine);
            Tally(other.Registrations, theirs);
            var differences = new List<string>();
            foreach (KeyValuePair<string, int> entry in mine)
            {
                theirs.TryGetValue(entry.Key, out int count);
                if (count != entry.Value)
                    differences.Add(entry.Key + " " + entry.Value + " vs " + count);
            }
            foreach (KeyValuePair<string, int> entry in theirs)
            {
                if (!mine.ContainsKey(entry.Key))
                    differences.Add(entry.Key + " 0 vs " + entry.Value);
            }
            differences.Sort(StringComparer.Ordinal);
            return differences.Count == 0
                ? "every bucket type has the same population."
                : "by bucket type: " + string.Join("; ", differences) + ".";
        }

        private static void Tally(
            IReadOnlyList<NativeLayoutRegistration> registrations,
            IDictionary<string, int> into)
        {
            foreach (NativeLayoutRegistration registration in registrations)
            {
                string key = registration.BucketType ?? "<none>";
                into.TryGetValue(key, out int count);
                into[key] = count + 1;
            }
        }

        private static string DescribeRegistration(NativeLayoutRegistration value)
            => value == null
                ? "<none>"
                : value.Name + "@" + value.BucketType + " group=" + value.GroupIndex
                    + " frame=" + value.Frame + " slot=" + value.FrameLocalSlot
                    + " rate=" + value.Rate;

        private byte[] EncodeBody()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(SchemaVersion);
            WriteText(writer, AssemblyFingerprint);
            writer.Write(CanonicalGeneration.Value);
            writer.Write(LayoutEpoch);
            writer.Write(_registrations.Length);
            foreach (NativeLayoutRegistration registration in _registrations)
            {
                writer.Write(registration.GlobalOrder);
                writer.Write((int)registration.ObservationKind);
                WriteText(writer, registration.StableKey);
                WriteText(writer, registration.BucketType);
                WriteText(writer, registration.Name);
                writer.Write(registration.Rate);
                writer.Write(registration.GroupIndex);
                writer.Write(registration.Frame);
                writer.Write(registration.FrameLocalSlot);
            }
            writer.Flush();
            return stream.ToArray();
        }

        internal static NativeLayoutManifest DecodeCanonical(
            ImmutablePayload payload,
            NativeLayoutCursorState cursorState)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (cursorState == null) throw new ArgumentNullException(nameof(cursorState));
            using var stream = new MemoryStream(payload.ToArray(), false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            if (reader.ReadInt32() != SchemaVersion)
                throw new InvalidDataException("native layout manifest schema is unsupported.");
            string fingerprint = ReadText(reader);
            var generation = new CanonicalEpochGeneration(reader.ReadInt64());
            long epoch = reader.ReadInt64();
            int count = reader.ReadInt32();
            if (count <= 0 || count > 1_000_000)
                throw new InvalidDataException("native layout registration count is malformed.");
            var registrations = new List<NativeLayoutRegistration>(count);
            for (int index = 0; index < count; index++)
            {
                int globalOrder = reader.ReadInt32();
                var observationKind =
                    (NativeLayoutObservationKind)reader.ReadInt32();
                registrations.Add(NativeLayoutRegistration.Decode(
                    globalOrder, observationKind, ReadText(reader), ReadText(reader), ReadText(reader),
                    reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(),
                    reader.ReadInt32()));
            }
            if (stream.Position != stream.Length)
                throw new InvalidDataException("native layout manifest has trailing bytes.");
            return new NativeLayoutManifest(
                fingerprint, generation, epoch, registrations,
                cursorState);
        }

        private static void WriteText(BinaryWriter writer, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            if (bytes.Length > 1_048_576) throw new InvalidDataException("Native layout text is too large.");
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadText(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length < 0 || length > 1_048_576)
                throw new InvalidDataException("Native layout text length is malformed.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new InvalidDataException("Native layout text is truncated.");
            return Encoding.UTF8.GetString(bytes);
        }
    }

    internal static class NativeLayoutSnapshotCodec
    {
        private const int SchemaVersion = 2;

        internal static ImmutablePayload Encode(
            NativeLayoutManifest manifest,
            NativeLayoutCursorState cursors)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            if (cursors == null) throw new ArgumentNullException(nameof(cursors));
            if (!manifest.CursorState.HasSameShape(cursors))
                throw new InvalidOperationException("Live Native cursor shape differs from sealed layout.");
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(SchemaVersion);
            byte[] manifestBytes = manifest.CanonicalBody.ToArray();
            byte[] cursorBytes = cursors.Payload.ToArray();
            writer.Write(manifestBytes.Length);
            writer.Write(manifestBytes);
            writer.Write(cursorBytes.Length);
            writer.Write(cursorBytes);
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        internal static void Decode(
            ImmutablePayload payload,
            out NativeLayoutManifest manifest,
            out NativeLayoutCursorState cursors)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            using var stream = new MemoryStream(payload.ToArray(), false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            if (reader.ReadInt32() != SchemaVersion)
                throw new InvalidDataException("native layout snapshot schema is unsupported.");
            int manifestLength = reader.ReadInt32();
            if (manifestLength <= 0 || manifestLength > stream.Length - stream.Position)
                throw new InvalidDataException("native layout snapshot manifest is malformed.");
            byte[] manifestBytes = reader.ReadBytes(manifestLength);
            if (manifestBytes.Length != manifestLength)
                throw new InvalidDataException("native layout snapshot manifest is truncated.");
            int cursorLength = reader.ReadInt32();
            if (cursorLength <= 0 || cursorLength > stream.Length - stream.Position)
                throw new InvalidDataException("native layout snapshot cursor is malformed.");
            cursors = NativeLayoutCursorState.Decode(
                new ImmutablePayload(reader.ReadBytes(cursorLength)));
            manifest = NativeLayoutManifest.DecodeCanonical(
                new ImmutablePayload(manifestBytes), cursors);
            if (stream.Position != stream.Length || !manifest.CursorState.HasSameShape(cursors))
                throw new InvalidDataException("native layout snapshot cursor shape is invalid.");
        }

        internal static void DecodeNativeStateLayout(
            ImmutablePayload nativeStatePayload,
            out NativeLayoutManifest manifest,
            out NativeLayoutCursorState cursors)
        {
            if (nativeStatePayload == null)
                throw new ArgumentNullException(nameof(nativeStatePayload));
            using var stream = new MemoryStream(nativeStatePayload.ToArray(), false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            reader.ReadSingle();
            reader.ReadInt32();
            int firstTick = reader.ReadByte();
            if (firstTick > 1)
                throw new InvalidDataException("native state first-tick flag is malformed.");
            int gameplayPaused = reader.ReadByte();
            if (gameplayPaused > 1)
                throw new InvalidDataException("native state gameplay pause flag is malformed.");
            reader.ReadInt32();
            reader.ReadSingle();
            int layoutLength = reader.ReadInt32();
            if (layoutLength <= 0 || layoutLength > stream.Length - stream.Position)
                throw new InvalidDataException("native state layout envelope is malformed.");
            Decode(new ImmutablePayload(reader.ReadBytes(layoutLength)), out manifest, out cursors);
            if (stream.Position != stream.Length)
                throw new InvalidDataException("native state has trailing bytes.");
        }
    }
}
