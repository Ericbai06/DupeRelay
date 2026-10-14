using System;
using System.IO;
using System.Text;
using System.Threading;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Protocol
{
    public sealed class CanonicalAuthorityEnvelope
    {
        private ImmutablePayload _canonicalBytes;
        private JournalPrefixCommitment _commitment;
        public int ProtocolVersion { get; }
        public int SchemaVersion { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long FrameOrdinal { get; }
        public AuthorityFrameKind Kind { get; }
        public JournalPrefixCommitment PriorJournalCommitment { get; }
        public long LastPublishedCommandSequence { get; }
        public ImmutablePayload Body { get; }
        public AuthorityFrameIdentity Identity
            => new AuthorityFrameIdentity(
                ProtocolVersion, SchemaVersion, CanonicalGeneration, FrameOrdinal, Kind);

        public CanonicalAuthorityEnvelope(
            int protocolVersion,
            int schemaVersion,
            CanonicalEpochGeneration canonicalGeneration,
            long frameOrdinal,
            AuthorityFrameKind kind,
            JournalPrefixCommitment priorJournalCommitment,
            long lastPublishedCommandSequence,
            ImmutablePayload body)
        {
            if (protocolVersion != ProtocolCompatibility.Current)
                throw new ArgumentOutOfRangeException(nameof(protocolVersion));
            if (schemaVersion <= 0) throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (frameOrdinal <= 0) throw new ArgumentOutOfRangeException(nameof(frameOrdinal));
            if (!Enum.IsDefined(typeof(AuthorityFrameKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (priorJournalCommitment == null
                || priorJournalCommitment.CanonicalGeneration != canonicalGeneration
                || priorJournalCommitment.FrameOrdinal + 1 != frameOrdinal)
                throw new ArgumentException(
                    "Prior journal commitment must immediately precede this envelope.",
                    nameof(priorJournalCommitment));
            if (lastPublishedCommandSequence < priorJournalCommitment.LastPublishedCommandSequence)
                throw new ArgumentOutOfRangeException(nameof(lastPublishedCommandSequence));
            if (body == null || body.Length == 0)
                throw new ArgumentException("Canonical authority body is required.", nameof(body));
            ProtocolVersion = protocolVersion;
            SchemaVersion = schemaVersion;
            CanonicalGeneration = canonicalGeneration;
            FrameOrdinal = frameOrdinal;
            Kind = kind;
            PriorJournalCommitment = priorJournalCommitment;
            LastPublishedCommandSequence = lastPublishedCommandSequence;
            Body = body;
        }

        // This sealed envelope and its payload/commitments expose only immutable
        // values. Cache only encodings produced from these fields, never an
        // unverified caller-provided encoding or commitment.
        internal ImmutablePayload GetCanonicalBytes()
        {
            ImmutablePayload bytes = Volatile.Read(ref _canonicalBytes);
            if (bytes != null) return bytes;
            bytes = new ImmutablePayload(AuthorityFrameEnvelopeCodec.EncodeUnchecked(
                Identity, PriorJournalCommitment, LastPublishedCommandSequence, Body));
            return Interlocked.CompareExchange(ref _canonicalBytes, bytes, null) ?? bytes;
        }

        internal JournalPrefixCommitment GetCommitment()
        {
            JournalPrefixCommitment commitment = Volatile.Read(ref _commitment);
            if (commitment != null) return commitment;
            commitment = PriorJournalCommitment.AdvanceFromCanonicalEnvelope(
                FrameOrdinal, LastPublishedCommandSequence, GetCanonicalBytes().ToArray());
            return Interlocked.CompareExchange(ref _commitment, commitment, null) ?? commitment;
        }

        public void RequireExactPrior(JournalPrefixCommitment expectedPrior)
            => PriorJournalCommitment.RequireExactIdentity(expectedPrior);

    }

    public sealed class AuthorityFrameIdentity : IEquatable<AuthorityFrameIdentity>
    {
        public int ProtocolVersion { get; }
        public int SchemaVersion { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long FrameOrdinal { get; }
        public AuthorityFrameKind Kind { get; }

        public AuthorityFrameIdentity(
            int protocolVersion,
            int schemaVersion,
            CanonicalEpochGeneration canonicalGeneration,
            long frameOrdinal,
            AuthorityFrameKind kind)
        {
            if (protocolVersion != ProtocolCompatibility.Current)
                throw new ArgumentOutOfRangeException(nameof(protocolVersion));
            if (schemaVersion <= 0) throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (frameOrdinal <= 0) throw new ArgumentOutOfRangeException(nameof(frameOrdinal));
            if (!Enum.IsDefined(typeof(AuthorityFrameKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            ProtocolVersion = protocolVersion;
            SchemaVersion = schemaVersion;
            CanonicalGeneration = canonicalGeneration;
            FrameOrdinal = frameOrdinal;
            Kind = kind;
        }

        public bool Equals(AuthorityFrameIdentity other)
            => other != null
                && ProtocolVersion == other.ProtocolVersion
                && SchemaVersion == other.SchemaVersion
                && CanonicalGeneration == other.CanonicalGeneration
                && FrameOrdinal == other.FrameOrdinal
                && Kind == other.Kind;

        public override bool Equals(object obj) => Equals(obj as AuthorityFrameIdentity);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = ProtocolVersion;
                hash = hash * 397 ^ SchemaVersion;
                hash = hash * 397 ^ CanonicalGeneration.GetHashCode();
                hash = hash * 397 ^ FrameOrdinal.GetHashCode();
                return hash * 397 ^ (int)Kind;
            }
        }
    }

    public static class JournalCommitmentCodec
    {
        public static JournalPrefixCommitment Append(CanonicalAuthorityEnvelope envelope)
        {
            if (envelope == null) throw new ArgumentNullException(nameof(envelope));
            return envelope.GetCommitment();
        }

        public static JournalPrefixCommitment Append(
            JournalPrefixCommitment prior,
            AuthorityFrameIdentity authenticatedFrameIdentity,
            ImmutablePayload exactBodyBytes,
            long resultingLastPublishedCommandSequence)
        {
            if (prior == null) throw new ArgumentNullException(nameof(prior));
            if (authenticatedFrameIdentity == null)
                throw new ArgumentNullException(nameof(authenticatedFrameIdentity));
            if (exactBodyBytes == null || exactBodyBytes.Length == 0)
                throw new ArgumentException("Exact authority frame body is required.", nameof(exactBodyBytes));
            if (authenticatedFrameIdentity.CanonicalGeneration != prior.CanonicalGeneration
                || authenticatedFrameIdentity.FrameOrdinal != prior.FrameOrdinal + 1)
                throw new ArgumentException(
                    "Authority frame identity must immediately follow the exact prior prefix.",
                    nameof(authenticatedFrameIdentity));
            if (resultingLastPublishedCommandSequence
                < prior.LastPublishedCommandSequence)
                throw new ArgumentOutOfRangeException(
                    nameof(resultingLastPublishedCommandSequence));

            byte[] canonicalEnvelopeBytes = AuthorityFrameEnvelopeCodec.EncodeUnchecked(
                authenticatedFrameIdentity,
                prior,
                resultingLastPublishedCommandSequence,
                exactBodyBytes);
            return prior.AdvanceFromCanonicalEnvelope(
                authenticatedFrameIdentity.FrameOrdinal,
                resultingLastPublishedCommandSequence,
                canonicalEnvelopeBytes);
        }
    }

    public sealed class AuthorityFrameEnvelopeCodec
    {
        private const uint Magic = 0x46494e4f;

        public int SchemaVersion { get; }
        public int MaximumFrameBytes { get; }

        public AuthorityFrameEnvelopeCodec(int schemaVersion, int maximumFrameBytes)
        {
            if (schemaVersion <= 0) throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (maximumFrameBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumFrameBytes));
            SchemaVersion = schemaVersion;
            MaximumFrameBytes = maximumFrameBytes;
        }

        public ImmutablePayload Encode(CanonicalAuthorityEnvelope envelope)
        {
            if (envelope == null) throw new ArgumentNullException(nameof(envelope));
            if (envelope.ProtocolVersion != ProtocolCompatibility.Current
                || envelope.SchemaVersion != SchemaVersion)
                throw new ArgumentException(
                    "Canonical envelope protocol or schema does not match this codec.",
                    nameof(envelope));
            ImmutablePayload bytes = envelope.GetCanonicalBytes();
            if (bytes.Length > MaximumFrameBytes)
                throw new ArgumentException(
                    "Canonical authority frame exceeds its limit.", nameof(envelope));
            return bytes;
        }

        public bool TryDecode(
            ImmutablePayload canonicalBytes,
            out CanonicalAuthorityEnvelope envelope,
            out string failure)
        {
            envelope = null;
            failure = string.Empty;
            try
            {
                if (canonicalBytes == null || canonicalBytes.Length == 0
                    || canonicalBytes.Length > MaximumFrameBytes)
                    throw new InvalidDataException(
                        "Canonical authority frame is absent or oversized.");
                using (MemoryStream stream = CanonicalCodecInput.Open(canonicalBytes.ToArray()))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true))
                {
                    CanonicalCodecInput.ReadHeader(
                        reader, Magic, ProtocolCompatibility.Current, SchemaVersion);
                    var generation = new CanonicalEpochGeneration(reader.ReadInt64());
                    long ordinal = reader.ReadInt64();
                    AuthorityFrameKind kind = CanonicalCodecInput.ReadFrameKind(reader);
                    var priorGeneration = new CanonicalEpochGeneration(reader.ReadInt64());
                    long priorOrdinal = reader.ReadInt64();
                    long priorSequence = reader.ReadInt64();
                    ImmutableDigest priorDigest = new ImmutableDigest(
                        CanonicalCodecInput.ReadExact(reader, ImmutableDigest.Sha256Length));
                    long lastSequence = reader.ReadInt64();
                    int length = reader.ReadInt32();
                    ImmutablePayload body = new ImmutablePayload(
                        CanonicalCodecInput.ReadExact(reader, length));
                    CanonicalCodecInput.RequireEnd(stream);
                    JournalPrefixCommitment prior = new JournalPrefixCommitment(
                        priorGeneration, priorOrdinal, priorSequence, priorDigest);
                    envelope = new CanonicalAuthorityEnvelope(
                        ProtocolCompatibility.Current,
                        SchemaVersion,
                        generation,
                        ordinal,
                        kind,
                        prior,
                        lastSequence,
                        body);
                    return true;
                }
            }
            catch (Exception exception) when (CanonicalCodecInput.IsWireFailure(exception))
            {
                failure = exception.Message;
                return false;
            }
        }

        internal static byte[] EncodeUnchecked(
            AuthorityFrameIdentity identity,
            JournalPrefixCommitment prior,
            long resultingLastPublishedCommandSequence,
            ImmutablePayload body)
        {
            if (identity == null) throw new ArgumentNullException(nameof(identity));
            if (prior == null) throw new ArgumentNullException(nameof(prior));
            if (body == null || body.Length == 0)
                throw new ArgumentException("Canonical authority body is required.", nameof(body));
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Magic);
                writer.Write(identity.ProtocolVersion);
                writer.Write(identity.SchemaVersion);
                writer.Write(identity.CanonicalGeneration.Value);
                writer.Write(identity.FrameOrdinal);
                writer.Write((int)identity.Kind);
                writer.Write(prior.CanonicalGeneration.Value);
                writer.Write(prior.FrameOrdinal);
                writer.Write(prior.LastPublishedCommandSequence);
                writer.Write(prior.PrefixDigest.ToArray());
                writer.Write(resultingLastPublishedCommandSequence);
                byte[] bodyBytes = body.ToArray();
                writer.Write(bodyBytes.Length);
                writer.Write(bodyBytes);
                writer.Flush();
                return stream.ToArray();
            }
        }
    }

    public sealed class TickStartFrameCodec
    {
        private const uint Magic = 0x53544b54;
        public int SchemaVersion { get; }
        public int MaximumFrameBytes { get; }

        public TickStartFrameCodec(int schemaVersion, int maximumFrameBytes)
        {
            if (schemaVersion <= 0) throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (maximumFrameBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(maximumFrameBytes));
            SchemaVersion = schemaVersion;
            MaximumFrameBytes = maximumFrameBytes;
        }

        public ImmutablePayload Encode(TickStartFrame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Magic);
                writer.Write(ProtocolCompatibility.Current);
                writer.Write(SchemaVersion);
                writer.Write(frame.CanonicalGeneration.Value);
                writer.Write(frame.Tick);
                writer.Write(frame.ExecutableThroughSequence);
                writer.Write(frame.SchedulerVersion);
                writer.Write(frame.RandomAlgorithmVersion);
                writer.Write(frame.NativeStepPlan.SchemaVersion);
                writer.Write(frame.NativeStepPlan.DeltaTime);
                writer.Flush();
                if (stream.Length > MaximumFrameBytes)
                    throw new ArgumentException("Tick start frame exceeds its limit.", nameof(frame));
                return new ImmutablePayload(stream.ToArray());
            }
        }

        public bool TryDecode(
            ImmutablePayload canonicalBytes,
            out TickStartFrame frame,
            out string failure)
        {
            frame = null;
            failure = string.Empty;
            try
            {
                if (canonicalBytes == null || canonicalBytes.Length == 0
                    || canonicalBytes.Length > MaximumFrameBytes)
                    throw new InvalidDataException("Tick start frame is absent or oversized.");
                using (MemoryStream stream = CanonicalCodecInput.Open(canonicalBytes.ToArray()))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true))
                {
                    CanonicalCodecInput.ReadHeader(
                        reader, Magic, ProtocolCompatibility.Current, SchemaVersion);
                    frame = new TickStartFrame(
                        new CanonicalEpochGeneration(reader.ReadInt64()),
                        reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt32(), reader.ReadInt32(),
                        new CanonicalNativeStepPlan(reader.ReadInt32(), reader.ReadSingle()));
                    CanonicalCodecInput.RequireEnd(stream);
                    return true;
                }
            }
            catch (Exception exception) when (CanonicalCodecInput.IsWireFailure(exception))
            {
                failure = exception.Message;
                return false;
            }
        }
    }

    public sealed class TickCompletionFrameCodec
    {
        private const uint Magic = 0x434b5454;
        public int SchemaVersion { get; }
        public int MaximumFrameBytes { get; }

        public TickCompletionFrameCodec(int schemaVersion, int maximumFrameBytes)
        {
            if (schemaVersion <= 0) throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (maximumFrameBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(maximumFrameBytes));
            SchemaVersion = schemaVersion;
            MaximumFrameBytes = maximumFrameBytes;
        }

        public ImmutablePayload Encode(TickCompletionFrame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Magic);
                writer.Write(ProtocolCompatibility.Current);
                writer.Write(SchemaVersion);
                writer.Write(frame.CanonicalGeneration.Value);
                writer.Write(frame.Tick);
                writer.Write(frame.LastExecutedSequence);
                writer.Write(frame.StateHash.ToArray());
                writer.Write(frame.RequiredJournalCommitment.CanonicalGeneration.Value);
                writer.Write(frame.RequiredJournalCommitment.FrameOrdinal);
                writer.Write(frame.RequiredJournalCommitment.LastPublishedCommandSequence);
                writer.Write(frame.RequiredJournalCommitment.PrefixDigest.ToArray());
                writer.Write(frame.SchedulerVersion);
                writer.Write(frame.RandomAlgorithmVersion);
                PhysicalGridCorrectionCodec.WriteSeal(writer, frame.CorrectionSeal);
                writer.Flush();
                if (stream.Length > MaximumFrameBytes)
                    throw new ArgumentException("Tick completion frame exceeds its limit.", nameof(frame));
                return new ImmutablePayload(stream.ToArray());
            }
        }

        public bool TryDecode(
            ImmutablePayload canonicalBytes,
            out TickCompletionFrame frame,
            out string failure)
        {
            frame = null;
            failure = string.Empty;
            try
            {
                if (canonicalBytes == null || canonicalBytes.Length == 0
                    || canonicalBytes.Length > MaximumFrameBytes)
                    throw new InvalidDataException("Tick completion frame is absent or oversized.");
                using (MemoryStream stream = CanonicalCodecInput.Open(canonicalBytes.ToArray()))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true))
                {
                    CanonicalCodecInput.ReadHeader(
                        reader, Magic, ProtocolCompatibility.Current, SchemaVersion);
                    var generation = new CanonicalEpochGeneration(reader.ReadInt64());
                    long tick = reader.ReadInt64();
                    long lastExecutedSequence = reader.ReadInt64();
                    var stateHash = new ImmutableDigest(
                        CanonicalCodecInput.ReadExact(reader, ImmutableDigest.Sha256Length));
                    var requiredCommitment = new JournalPrefixCommitment(
                        new CanonicalEpochGeneration(reader.ReadInt64()),
                        reader.ReadInt64(),
                        reader.ReadInt64(),
                        new ImmutableDigest(CanonicalCodecInput.ReadExact(
                            reader, ImmutableDigest.Sha256Length)));
                    int scheduler = reader.ReadInt32(), random = reader.ReadInt32();
                    var correction = PhysicalGridCorrectionCodec.ReadSeal(reader, generation, tick, lastExecutedSequence, stateHash);
                    frame = new TickCompletionFrame(generation, tick, lastExecutedSequence,
                        stateHash, requiredCommitment, scheduler, random, correction);
                    CanonicalCodecInput.RequireEnd(stream);
                    return true;
                }
            }
            catch (Exception exception) when (CanonicalCodecInput.IsWireFailure(exception))
            {
                failure = exception.Message;
                return false;
            }
        }
    }

    internal static class CanonicalCodecInput
    {
        internal static MemoryStream Open(byte[] canonicalBytes)
        {
            if (canonicalBytes == null || canonicalBytes.Length == 0)
                throw new InvalidDataException("Canonical frame bytes are required.");
            return new MemoryStream(canonicalBytes, false);
        }

        internal static void ReadHeader(BinaryReader reader, uint magic, int schemaVersion)
        {
            if (reader.ReadUInt32() != magic)
                throw new InvalidDataException("Frame kind magic does not match.");
            if (reader.ReadInt32() != schemaVersion)
                throw new InvalidDataException("Frame schema is unsupported.");
        }

        internal static void ReadHeader(
            BinaryReader reader,
            uint magic,
            int protocolVersion,
            int schemaVersion)
        {
            if (reader.ReadUInt32() != magic)
                throw new InvalidDataException("Frame kind magic does not match.");
            if (reader.ReadInt32() != protocolVersion)
                throw new InvalidDataException("Frame protocol is unsupported.");
            if (reader.ReadInt32() != schemaVersion)
                throw new InvalidDataException("Frame schema is unsupported.");
        }

        internal static void RequireEnd(Stream stream)
        {
            if (stream.Position != stream.Length)
                throw new InvalidDataException("Canonical frame has trailing bytes.");
        }

        internal static AuthorityFrameKind ReadFrameKind(BinaryReader reader)
        {
            int value = reader.ReadInt32();
            if (!Enum.IsDefined(typeof(AuthorityFrameKind), value))
                throw new InvalidDataException("Authority frame kind is undefined.");
            return (AuthorityFrameKind)value;
        }

        internal static byte[] ReadExact(BinaryReader reader, int length)
        {
            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (length <= 0 || length > remaining)
                throw new InvalidDataException("Authority frame body is truncated.");
            byte[] body = reader.ReadBytes(length);
            if (body.Length != length)
                throw new EndOfStreamException("Authority frame body is truncated.");
            return body;
        }

        internal static bool IsWireFailure(Exception exception)
            => exception is InvalidDataException
                || exception is IOException
                || exception is ArgumentException
                || exception is EndOfStreamException;
    }
}
