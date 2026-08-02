using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.GameBridge.U59.Simulation
{
    public sealed class U59NativeLayoutBucketGroupCursor : IEquatable<U59NativeLayoutBucketGroupCursor>
    {
        public int GroupIndex { get; }
        public int NextUpdateIndex { get; }
        public int NextBucketFrame { get; }
        public int FrameCount { get; }

        public U59NativeLayoutBucketGroupCursor(
            int groupIndex,
            int nextUpdateIndex,
            int nextBucketFrame,
            int frameCount)
        {
            if (groupIndex < 0) throw new ArgumentOutOfRangeException(nameof(groupIndex));
            if (nextUpdateIndex < 0) throw new ArgumentOutOfRangeException(nameof(nextUpdateIndex));
            if (nextBucketFrame < 0) throw new ArgumentOutOfRangeException(nameof(nextBucketFrame));
            if (frameCount <= 0) throw new ArgumentOutOfRangeException(nameof(frameCount));
            if (nextBucketFrame >= frameCount)
                throw new ArgumentOutOfRangeException(nameof(nextBucketFrame));
            GroupIndex = groupIndex;
            NextUpdateIndex = nextUpdateIndex;
            NextBucketFrame = nextBucketFrame;
            FrameCount = frameCount;
        }

        public bool Equals(U59NativeLayoutBucketGroupCursor other)
            => other != null
                && GroupIndex == other.GroupIndex
                && NextUpdateIndex == other.NextUpdateIndex
                && NextBucketFrame == other.NextBucketFrame
                && FrameCount == other.FrameCount;

        public override bool Equals(object obj) => Equals(obj as U59NativeLayoutBucketGroupCursor);
        public override int GetHashCode()
            => ((GroupIndex * 397) ^ NextUpdateIndex) * 397
                ^ NextBucketFrame * 397 ^ FrameCount;
    }

    public sealed class U59NativeLayoutCursorState : IEquatable<U59NativeLayoutCursorState>
    {
        public const int SchemaVersion = 3;
        private readonly U59NativeLayoutBucketGroupCursor[] _groups;
        public IReadOnlyList<U59NativeLayoutBucketGroupCursor> Groups
            => Array.AsReadOnly(_groups);
        public ImmutablePayload Payload { get; }

        public U59NativeLayoutCursorState(
            IEnumerable<U59NativeLayoutBucketGroupCursor> groups)
        {
            if (groups == null) throw new ArgumentNullException(nameof(groups));
            _groups = groups.ToArray();
            if (_groups.Length == 0)
                throw new ArgumentException("At least one simulation bucket group is required.", nameof(groups));
            for (int index = 0; index < _groups.Length; index++)
            {
                U59NativeLayoutBucketGroupCursor group = _groups[index]
                    ?? throw new ArgumentException("A cursor group is required.", nameof(groups));
                if (group.GroupIndex != index)
                    throw new ArgumentException("Cursor groups must use producer-owned global order.", nameof(groups));
            }
            Payload = new ImmutablePayload(Encode(_groups));
        }

        public static U59NativeLayoutCursorState Decode(ImmutablePayload payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            using var stream = new MemoryStream(payload.ToArray(), false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            if (reader.ReadInt32() != SchemaVersion)
                throw new InvalidDataException("U59 native layout cursor schema is unsupported.");
            int count = reader.ReadInt32();
            if (count <= 0 || count > 4096)
                throw new InvalidDataException("U59 native layout cursor group count is malformed.");
            var groups = new List<U59NativeLayoutBucketGroupCursor>(count);
            for (int index = 0; index < count; index++)
                groups.Add(new U59NativeLayoutBucketGroupCursor(
                    reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(),
                    reader.ReadInt32()));
            if (stream.Position != stream.Length)
                throw new InvalidDataException("U59 native layout cursor payload has trailing bytes.");
            return new U59NativeLayoutCursorState(groups);
        }

        public bool HasSameShape(U59NativeLayoutCursorState other)
        {
            if (other == null || _groups.Length != other._groups.Length)
                return false;
            for (int index = 0; index < _groups.Length; index++)
            {
                U59NativeLayoutBucketGroupCursor left = _groups[index];
                U59NativeLayoutBucketGroupCursor right = other._groups[index];
                if (left.FrameCount != right.FrameCount)
                    return false;
            }
            return true;
        }

        public bool Equals(U59NativeLayoutCursorState other)
            => other != null && Payload.Equals(other.Payload);
        public override bool Equals(object obj) => Equals(obj as U59NativeLayoutCursorState);
        public override int GetHashCode() => Payload.GetHashCode();

        private static byte[] Encode(IReadOnlyList<U59NativeLayoutBucketGroupCursor> groups)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(SchemaVersion);
            writer.Write(groups.Count);
            foreach (U59NativeLayoutBucketGroupCursor group in groups)
            {
                writer.Write(group.GroupIndex);
                writer.Write(group.NextUpdateIndex);
                writer.Write(group.NextBucketFrame);
                writer.Write(group.FrameCount);
            }
            writer.Flush();
            return stream.ToArray();
        }
    }

    public sealed class U59NativeLayoutRegistration : IEquatable<U59NativeLayoutRegistration>
    {
        public int GlobalOrder { get; }
        public U59NativeLayoutObservationKind ObservationKind { get; }
        public string StableKey { get; }
        public string BucketType { get; }
        public string Name { get; }
        public int Rate { get; }
        public int GroupIndex { get; }
        public int Frame { get; }
        public int FrameLocalSlot { get; }

        internal U59NativeLayoutRegistration(
            int globalOrder,
            U59NativeLayoutProducerContext context,
            int groupIndex,
            int frame,
            int frameLocalSlot)
        {
            if (globalOrder < 0) throw new ArgumentOutOfRangeException(nameof(globalOrder));
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (!context.IsSimulationRate)
                throw new InvalidOperationException("Render or unknown-rate registration cannot enter a canonical layout.");
            if (groupIndex < 0) throw new ArgumentOutOfRangeException(nameof(groupIndex));
            if (frame < 0) throw new ArgumentOutOfRangeException(nameof(frame));
            if (frameLocalSlot < 0) throw new ArgumentOutOfRangeException(nameof(frameLocalSlot));
            GlobalOrder = globalOrder;
            ObservationKind = context.ObservationKind;
            StableKey = BuildLayoutStableKey(
                context.StableKey, groupIndex, frame, frameLocalSlot);
            BucketType = context.BucketType;
            Name = context.Name;
            Rate = context.Rate;
            GroupIndex = groupIndex;
            Frame = frame;
            FrameLocalSlot = frameLocalSlot;
        }

        private static string BuildLayoutStableKey(
            string producerStableKey,
            int groupIndex,
            int frame,
            int frameLocalSlot)
            => string.Join(
                "|",
                producerStableKey,
                groupIndex.ToString(System.Globalization.CultureInfo.InvariantCulture),
                frame.ToString(System.Globalization.CultureInfo.InvariantCulture),
                frameLocalSlot.ToString(System.Globalization.CultureInfo.InvariantCulture));

        private U59NativeLayoutRegistration(
            int globalOrder,
            U59NativeLayoutObservationKind observationKind,
            string stableKey,
            string bucketType,
            string name,
            int rate,
            int groupIndex,
            int frame,
            int frameLocalSlot)
        {
            if (globalOrder < 0 || groupIndex < 0 || frame < 0 || frameLocalSlot < 0)
                throw new InvalidDataException("Serialized U59 layout registration index is malformed.");
            if (rate < 3 || rate > 7)
                throw new InvalidDataException("Serialized U59 layout registration rate is malformed.");
            ObservationKind = observationKind;
            if (observationKind != U59NativeLayoutObservationKind.BucketRegistration)
                throw new InvalidDataException(
                    "Serialized U59 layout observation kind is unknown.");
            GlobalOrder = globalOrder;
            StableKey = RequireSerializedText(stableKey);
            BucketType = RequireSerializedText(bucketType);
            Name = RequireSerializedText(name);
            Rate = rate;
            GroupIndex = groupIndex;
            Frame = frame;
            FrameLocalSlot = frameLocalSlot;
        }

        internal static U59NativeLayoutRegistration Decode(
            int globalOrder,
            U59NativeLayoutObservationKind observationKind,
            string stableKey,
            string bucketType,
            string name,
            int rate,
            int groupIndex,
            int frame,
            int frameLocalSlot)
            => new U59NativeLayoutRegistration(
                globalOrder, observationKind, stableKey,
                bucketType, name, rate,
                groupIndex, frame, frameLocalSlot);

        public bool Equals(U59NativeLayoutRegistration other)
            => other != null && CanonicalKey() == other.CanonicalKey();
        public override bool Equals(object obj) => Equals(obj as U59NativeLayoutRegistration);
        public override int GetHashCode() => CanonicalKey().GetHashCode();

        internal string CanonicalKey()
            => string.Join("|", GlobalOrder, ObservationKind, StableKey,
                BucketType, Name, Rate, GroupIndex,
                Frame, FrameLocalSlot);

        private static string RequireSerializedText(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 1_048_576)
                throw new InvalidDataException("Serialized U59 layout registration text is malformed.");
            return value;
        }
    }

    public sealed class U59NativeLayoutManifest : IEquatable<U59NativeLayoutManifest>
    {
        public const int SchemaVersion = 2;
        private readonly U59NativeLayoutRegistration[] _registrations;
        public string AssemblyFingerprint { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long LayoutEpoch { get; }
        public IReadOnlyList<U59NativeLayoutRegistration> Registrations
            => Array.AsReadOnly(_registrations);
        public U59NativeLayoutCursorState CursorState { get; }
        public ImmutablePayload CanonicalBody { get; }
        public ImmutableDigest Digest => CanonicalBody.Digest;

        internal U59NativeLayoutManifest(
            string assemblyFingerprint,
            CanonicalEpochGeneration canonicalGeneration,
            long layoutEpoch,
            IEnumerable<U59NativeLayoutRegistration> registrations,
            U59NativeLayoutCursorState cursorState)
        {
            if (string.IsNullOrWhiteSpace(assemblyFingerprint))
                throw new ArgumentException("U59 assembly fingerprint is required.", nameof(assemblyFingerprint));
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
                U59NativeLayoutRegistration registration = _registrations[index]
                    ?? throw new ArgumentException("A layout registration is required.", nameof(registrations));
                if (registration.GlobalOrder != index)
                    throw new ArgumentException("Layout registrations must be in producer-owned global order.", nameof(registrations));
                if (_registrations.Take(index).Any(previous => previous.StableKey == registration.StableKey))
                    throw new InvalidOperationException("Duplicate U59 native layout stable key is terminal.");
            }
            AssemblyFingerprint = assemblyFingerprint;
            CanonicalGeneration = canonicalGeneration;
            LayoutEpoch = layoutEpoch;
            CursorState = cursorState;
            CanonicalBody = new ImmutablePayload(EncodeBody());
        }

        public bool Equals(U59NativeLayoutManifest other)
            => other != null && CanonicalBody.Equals(other.CanonicalBody);
        public override bool Equals(object obj) => Equals(obj as U59NativeLayoutManifest);
        public override int GetHashCode() => CanonicalBody.GetHashCode();

        public void RequireSameIdentity(U59NativeLayoutManifest other)
        {
            if (!Equals(other))
                throw new InvalidOperationException("U59 native layout manifest identity mismatch.");
        }

        private byte[] EncodeBody()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(SchemaVersion);
            WriteText(writer, AssemblyFingerprint);
            writer.Write(CanonicalGeneration.Value);
            writer.Write(LayoutEpoch);
            writer.Write(_registrations.Length);
            foreach (U59NativeLayoutRegistration registration in _registrations)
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
            byte[] cursors = CursorState.Payload.ToArray();
            writer.Write(cursors.Length);
            writer.Write(cursors);
            writer.Flush();
            return stream.ToArray();
        }

        internal static U59NativeLayoutManifest DecodeCanonical(ImmutablePayload payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            using var stream = new MemoryStream(payload.ToArray(), false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            if (reader.ReadInt32() != SchemaVersion)
                throw new InvalidDataException("U59 native layout manifest schema is unsupported.");
            string fingerprint = ReadText(reader);
            var generation = new CanonicalEpochGeneration(reader.ReadInt64());
            long epoch = reader.ReadInt64();
            int count = reader.ReadInt32();
            if (count <= 0 || count > 1_000_000)
                throw new InvalidDataException("U59 native layout registration count is malformed.");
            var registrations = new List<U59NativeLayoutRegistration>(count);
            for (int index = 0; index < count; index++)
            {
                int globalOrder = reader.ReadInt32();
                var observationKind =
                    (U59NativeLayoutObservationKind)reader.ReadInt32();
                registrations.Add(U59NativeLayoutRegistration.Decode(
                    globalOrder, observationKind, ReadText(reader), ReadText(reader), ReadText(reader),
                    reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(),
                    reader.ReadInt32()));
            }
            int cursorLength = reader.ReadInt32();
            if (cursorLength <= 0 || cursorLength > stream.Length - stream.Position)
                throw new InvalidDataException("U59 native layout cursor payload is malformed.");
            var cursorPayload = new ImmutablePayload(reader.ReadBytes(cursorLength));
            if (stream.Position != stream.Length)
                throw new InvalidDataException("U59 native layout manifest has trailing bytes.");
            return new U59NativeLayoutManifest(
                fingerprint, generation, epoch, registrations,
                U59NativeLayoutCursorState.Decode(cursorPayload));
        }

        private static void WriteText(BinaryWriter writer, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            if (bytes.Length > 1_048_576) throw new InvalidDataException("U59 layout text is too large.");
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadText(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length < 0 || length > 1_048_576)
                throw new InvalidDataException("U59 layout text length is malformed.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new InvalidDataException("U59 layout text is truncated.");
            return Encoding.UTF8.GetString(bytes);
        }
    }

    internal static class U59NativeLayoutSnapshotCodec
    {
        private const int SchemaVersion = 1;

        internal static ImmutablePayload Encode(
            U59NativeLayoutManifest manifest,
            U59NativeLayoutCursorState cursors)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            if (cursors == null) throw new ArgumentNullException(nameof(cursors));
            if (!manifest.CursorState.HasSameShape(cursors))
                throw new InvalidOperationException("Live U59 cursor shape differs from sealed layout.");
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
            out U59NativeLayoutManifest manifest,
            out U59NativeLayoutCursorState cursors)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            using var stream = new MemoryStream(payload.ToArray(), false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            if (reader.ReadInt32() != SchemaVersion)
                throw new InvalidDataException("U59 native layout snapshot schema is unsupported.");
            int manifestLength = reader.ReadInt32();
            if (manifestLength <= 0 || manifestLength > stream.Length - stream.Position)
                throw new InvalidDataException("U59 native layout snapshot manifest is malformed.");
            manifest = U59NativeLayoutManifest.DecodeCanonical(
                new ImmutablePayload(reader.ReadBytes(manifestLength)));
            int cursorLength = reader.ReadInt32();
            if (cursorLength <= 0 || cursorLength > stream.Length - stream.Position)
                throw new InvalidDataException("U59 native layout snapshot cursor is malformed.");
            cursors = U59NativeLayoutCursorState.Decode(
                new ImmutablePayload(reader.ReadBytes(cursorLength)));
            if (stream.Position != stream.Length || !manifest.CursorState.HasSameShape(cursors))
                throw new InvalidDataException("U59 native layout snapshot cursor shape is invalid.");
        }

        internal static void DecodeNativeStateLayout(
            ImmutablePayload nativeStatePayload,
            out U59NativeLayoutManifest manifest,
            out U59NativeLayoutCursorState cursors)
        {
            if (nativeStatePayload == null)
                throw new ArgumentNullException(nameof(nativeStatePayload));
            using var stream = new MemoryStream(nativeStatePayload.ToArray(), false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            reader.ReadSingle();
            reader.ReadInt32();
            int firstTick = reader.ReadByte();
            if (firstTick > 1)
                throw new InvalidDataException("U59 native state first-tick flag is malformed.");
            reader.ReadInt32();
            reader.ReadSingle();
            int layoutLength = reader.ReadInt32();
            if (layoutLength <= 0 || layoutLength > stream.Length - stream.Position)
                throw new InvalidDataException("U59 native state layout envelope is malformed.");
            Decode(new ImmutablePayload(reader.ReadBytes(layoutLength)), out manifest, out cursors);
            if (stream.Position != stream.Length)
                throw new InvalidDataException("U59 native state has trailing bytes.");
        }
    }
}
