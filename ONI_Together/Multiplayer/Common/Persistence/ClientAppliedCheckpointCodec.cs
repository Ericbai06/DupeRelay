using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Persistence
{
    public sealed class ClientAppliedCheckpointCodec
    {
        private const uint Magic = 0x4B504143;
        private const int DefaultSchemaVersion = 1;
        private const int DefaultMaximumCheckpointBytes = 16 * 1024 * 1024;
        private const int DefaultMaximumEnvelopeBytes = 1024 * 1024;
        private const int MaximumIdentityBytes = 1024;
        private const int MaximumEnvelopeCount = 1_000_000;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        private readonly int _schemaVersion;
        private readonly int _maximumCheckpointBytes;
        private readonly int _maximumEnvelopeBytes;

        public ClientAppliedCheckpointCodec()
            : this(
                DefaultSchemaVersion,
                DefaultMaximumCheckpointBytes,
                DefaultMaximumEnvelopeBytes)
        {
        }

        public ClientAppliedCheckpointCodec(
            int schemaVersion,
            int maximumCheckpointBytes,
            int maximumEnvelopeBytes)
        {
            if (schemaVersion <= 0)
                throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (maximumCheckpointBytes <= ImmutableDigest.Sha256Length)
                throw new ArgumentOutOfRangeException(nameof(maximumCheckpointBytes));
            if (maximumEnvelopeBytes <= 0
                || maximumEnvelopeBytes >= maximumCheckpointBytes)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumEnvelopeBytes));
            }
            _schemaVersion = schemaVersion;
            _maximumCheckpointBytes = maximumCheckpointBytes;
            _maximumEnvelopeBytes = maximumEnvelopeBytes;
        }

        public ImmutablePayload Encode(ClientAppliedCheckpoint checkpoint)
        {
            if (checkpoint == null)
                throw new ArgumentNullException(nameof(checkpoint));

            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Utf8, true))
            {
                writer.Write(Magic);
                writer.Write(ProtocolCompatibility.Current);
                writer.Write(_schemaVersion);
                writer.Write(checkpoint.Revision);
                WriteIdentity(writer, checkpoint.Identity);
                WriteReceipt(writer, checkpoint.AppliedReceipt);
                WriteCommitment(writer, checkpoint.ReceivedCommitment);
                WriteTail(writer, checkpoint.PendingJournalTail);
                writer.Flush();
            }

            if (stream.Length > _maximumCheckpointBytes - ImmutableDigest.Sha256Length)
            {
                throw new ArgumentException(
                    "Client checkpoint exceeds its configured byte limit.",
                    nameof(checkpoint));
            }

            byte[] body = stream.ToArray();
            byte[] digest = ComputeSha256(body);
            using (var output = new MemoryStream(body.Length + digest.Length))
            {
                output.Write(body, 0, body.Length);
                output.Write(digest, 0, digest.Length);
                if (output.Length > _maximumCheckpointBytes)
                {
                    throw new ArgumentException(
                        "Client checkpoint exceeds its configured byte limit.",
                        nameof(checkpoint));
                }
                return new ImmutablePayload(output.ToArray());
            }
        }

        public bool TryDecode(
            ImmutablePayload checkpointBytes,
            out ClientAppliedCheckpoint checkpoint,
            out string failure)
        {
            checkpoint = null;
            failure = string.Empty;
            try
            {
                if (checkpointBytes == null
                    || checkpointBytes.Length <= ImmutableDigest.Sha256Length
                    || checkpointBytes.Length > _maximumCheckpointBytes)
                {
                    throw new InvalidDataException(
                        "Client checkpoint is absent or oversized.");
                }

                byte[] allBytes = checkpointBytes.ToArray();
                int bodyLength = allBytes.Length - ImmutableDigest.Sha256Length;
                byte[] body = new byte[bodyLength];
                Buffer.BlockCopy(allBytes, 0, body, 0, bodyLength);
                byte[] suppliedDigest = new byte[ImmutableDigest.Sha256Length];
                Buffer.BlockCopy(
                    allBytes,
                    bodyLength,
                    suppliedDigest,
                    0,
                    suppliedDigest.Length);
                if (!new ImmutableDigest(ComputeSha256(body))
                    .Equals(new ImmutableDigest(suppliedDigest)))
                {
                    throw new InvalidDataException(
                        "Client checkpoint checksum does not match.");
                }

                using var stream = new MemoryStream(body, false);
                using var reader = new BinaryReader(stream, Utf8, true);
                if (reader.ReadUInt32() != Magic)
                    throw new InvalidDataException("Client checkpoint magic does not match.");
                if (reader.ReadInt32() != ProtocolCompatibility.Current)
                {
                    throw new InvalidDataException(
                        "Client checkpoint protocol is unsupported.");
                }
                if (reader.ReadInt32() != _schemaVersion)
                {
                    throw new InvalidDataException(
                        "Client checkpoint schema is unsupported.");
                }

                long revision = reader.ReadInt64();
                if (revision < 0)
                    throw new InvalidDataException("Client checkpoint revision is invalid.");
                ClientAppliedCheckpointIdentity identity = ReadIdentity(reader);
                AppliedSimulationReceipt receipt = ReadReceipt(reader);
                JournalPrefixCommitment received = ReadCommitment(reader);
                ClientPendingJournalTail tail = ReadTail(reader);
                if (stream.Position != stream.Length)
                    throw new InvalidDataException("Client checkpoint has trailing bytes.");

                checkpoint = new ClientAppliedCheckpoint(
                    identity,
                    receipt,
                    received,
                    tail,
                    revision);
                return true;
            }
            catch (Exception exception) when (
                exception is IOException
                || exception is ArgumentException
                || exception is InvalidDataException
                || exception is OverflowException)
            {
                failure = exception.Message;
                checkpoint = null;
                return false;
            }
        }

        public ClientAppliedCheckpoint Decode(ImmutablePayload checkpointBytes)
        {
            if (!TryDecode(checkpointBytes, out ClientAppliedCheckpoint checkpoint, out string failure))
                throw new InvalidDataException(failure);
            return checkpoint;
        }

        private void WriteIdentity(
            BinaryWriter writer,
            ClientAppliedCheckpointIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            WriteString(writer, identity.Peer.Value);
            writer.Write(identity.CanonicalGeneration.Value);
            WriteString(writer, identity.SnapshotId);
            WriteDigest(writer, identity.ProposalRegistryFingerprint.Digest);
            WriteDigest(writer, identity.RegistryFingerprint.Digest);
            WriteCommitment(writer, identity.SnapshotCommitment);
        }

        private static ClientAppliedCheckpointIdentity ReadIdentity(BinaryReader reader)
        {
            var peer = new LogicalPeerId(ReadString(reader));
            var generation = new CanonicalEpochGeneration(reader.ReadInt64());
            string snapshotId = ReadString(reader);
            var proposal = new ProposalRegistryFingerprint(ReadDigest(reader));
            var registry = new SyncRegistryFingerprint(ReadDigest(reader));
            JournalPrefixCommitment snapshotCommitment = ReadCommitment(reader);
            return new ClientAppliedCheckpointIdentity(
                peer,
                generation,
                snapshotId,
                proposal,
                registry,
                snapshotCommitment);
        }

        private static void WriteReceipt(
            BinaryWriter writer,
            AppliedSimulationReceipt receipt)
        {
            if (receipt == null)
                throw new ArgumentNullException(nameof(receipt));
            WriteString(writer, receipt.Peer.Value);
            writer.Write(receipt.CanonicalGeneration.Value);
            writer.Write(receipt.CompletedTick);
            writer.Write(receipt.LastExecutedSequence);
            WriteDigest(writer, receipt.StateHash);
            WriteCommitment(writer, receipt.RequiredJournalCommitment);
        }

        private static AppliedSimulationReceipt ReadReceipt(BinaryReader reader)
        {
            return new AppliedSimulationReceipt(
                new LogicalPeerId(ReadString(reader)),
                new CanonicalEpochGeneration(reader.ReadInt64()),
                reader.ReadInt64(),
                reader.ReadInt64(),
                ReadDigest(reader),
                ReadCommitment(reader));
        }

        private void WriteTail(
            BinaryWriter writer,
            ClientPendingJournalTail tail)
        {
            if (tail == null)
                throw new ArgumentNullException(nameof(tail));
            WriteCommitment(writer, tail.BaseCommitment);
            WriteCommitment(writer, tail.EndCommitment);
            if (tail.ExactEnvelopeBytes.Count > MaximumEnvelopeCount)
            {
                throw new ArgumentException(
                    "Client checkpoint journal tail contains too many envelopes.",
                    nameof(tail));
            }
            writer.Write(tail.ExactEnvelopeBytes.Count);
            for (int index = 0; index < tail.ExactEnvelopeBytes.Count; index++)
                WritePayload(writer, tail.ExactEnvelopeBytes[index]);
        }

        private ClientPendingJournalTail ReadTail(BinaryReader reader)
        {
            JournalPrefixCommitment baseCommitment = ReadCommitment(reader);
            JournalPrefixCommitment endCommitment = ReadCommitment(reader);
            int count = reader.ReadInt32();
            if (count < 0 || count > MaximumEnvelopeCount)
                throw new InvalidDataException("Client checkpoint journal tail count is invalid.");
            var bytes = new ImmutablePayload[count];
            for (int index = 0; index < count; index++)
                bytes[index] = ReadPayload(reader);
            return new ClientPendingJournalTail(baseCommitment, endCommitment, bytes);
        }

        private static void WriteCommitment(
            BinaryWriter writer,
            JournalPrefixCommitment commitment)
        {
            if (commitment == null)
                throw new ArgumentNullException(nameof(commitment));
            writer.Write(commitment.CanonicalGeneration.Value);
            writer.Write(commitment.FrameOrdinal);
            writer.Write(commitment.LastPublishedCommandSequence);
            WriteDigest(writer, commitment.PrefixDigest);
        }

        private static JournalPrefixCommitment ReadCommitment(BinaryReader reader)
        {
            return new JournalPrefixCommitment(
                new CanonicalEpochGeneration(reader.ReadInt64()),
                reader.ReadInt64(),
                reader.ReadInt64(),
                ReadDigest(reader));
        }

        private void WritePayload(BinaryWriter writer, ImmutablePayload payload)
        {
            if (payload == null
                || payload.Length == 0
                || payload.Length > _maximumEnvelopeBytes)
            {
                throw new ArgumentException(
                    "Client checkpoint envelope is absent or oversized.",
                    nameof(payload));
            }
            byte[] bytes = payload.ToArray();
            writer.Write(bytes.Length);
            writer.Write(bytes);
            WriteDigest(writer, payload.Digest);
        }

        private ImmutablePayload ReadPayload(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length <= 0 || length > _maximumEnvelopeBytes)
            {
                throw new InvalidDataException(
                    "Client checkpoint envelope length is invalid.");
            }
            byte[] bytes = ReadExact(reader, length);
            ImmutableDigest suppliedDigest = ReadDigest(reader);
            var payload = new ImmutablePayload(bytes);
            if (!payload.Digest.Equals(suppliedDigest))
                throw new InvalidDataException("Client checkpoint envelope digest does not match.");
            return payload;
        }

        private static void WriteDigest(BinaryWriter writer, ImmutableDigest digest)
        {
            if (digest == null)
                throw new ArgumentNullException(nameof(digest));
            writer.Write(digest.ToArray());
        }

        private static ImmutableDigest ReadDigest(BinaryReader reader)
            => new ImmutableDigest(ReadExact(reader, ImmutableDigest.Sha256Length));

        private static void WriteString(BinaryWriter writer, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Client checkpoint identity is required.", nameof(value));
            byte[] bytes = Utf8.GetBytes(value);
            if (bytes.Length == 0 || bytes.Length > MaximumIdentityBytes)
            {
                throw new ArgumentException(
                    "Client checkpoint identity is absent or oversized.",
                    nameof(value));
            }
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadString(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length <= 0 || length > MaximumIdentityBytes)
                throw new InvalidDataException("Client checkpoint identity length is invalid.");
            string value = Utf8.GetString(ReadExact(reader, length));
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidDataException("Client checkpoint identity is empty.");
            return value;
        }

        private static byte[] ReadExact(BinaryReader reader, int length)
        {
            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (length <= 0 || length > remaining)
                throw new InvalidDataException("Client checkpoint field is truncated.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException("Client checkpoint field is truncated.");
            return bytes;
        }

        private static byte[] ComputeSha256(byte[] bytes)
        {
            using (SHA256 sha256 = SHA256.Create())
                return sha256.ComputeHash(bytes);
        }
    }
}
