using System;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Session
{
    public sealed class SnapshotTransferEnvelope
    {
        public string TransferId { get; }
        public ImmutableDigest TransferDigest { get; }
        public CanonicalSnapshot Snapshot { get; }

        internal SnapshotTransferEnvelope(
            string transferId,
            ImmutableDigest transferDigest,
            CanonicalSnapshot snapshot)
        {
            TransferId = SessionControlValues.RequireIdentity(
                transferId, nameof(transferId));
            TransferDigest = transferDigest
                ?? throw new ArgumentNullException(nameof(transferDigest));
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        }
    }

    public sealed class SnapshotTransferCodec
    {
        public const int MaximumTransferBytes = 16 * 1024 * 1024;
        private const int MaximumSnapshotBytes = MaximumTransferBytes - 1024;
        private const int MaximumSectionBytes = MaximumSnapshotBytes - 1;
        private const uint Magic = 0x54534e50;
        private const int SchemaVersion = 1;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly CanonicalSnapshotCodec _snapshots =
            new CanonicalSnapshotCodec(
                SchemaVersion, MaximumSnapshotBytes, MaximumSectionBytes);

        public ImmutablePayload Encode(
            SnapshotTransferIdentity transfer,
            CanonicalSnapshot snapshot)
        {
            if (transfer == null) throw new ArgumentNullException(nameof(transfer));
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            byte[] snapshotBytes = _snapshots.Encode(snapshot).ToArray();
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Utf8, true);
            writer.Write(Magic);
            writer.Write(SchemaVersion);
            WriteString(writer, transfer.TransferId);
            writer.Write(transfer.TransferDigest.ToArray());
            writer.Write(snapshotBytes.Length);
            writer.Write(snapshotBytes);
            writer.Flush();
            if (stream.Length > MaximumTransferBytes)
                throw new ArgumentException("Snapshot transfer exceeds its limit.");
            return new ImmutablePayload(stream.ToArray());
        }

        public bool TryDecode(
            ImmutablePayload bytes,
            out SnapshotTransferEnvelope envelope,
            out string failure)
        {
            envelope = null;
            failure = string.Empty;
            try
            {
                if (bytes == null || bytes.Length == 0
                    || bytes.Length > MaximumTransferBytes)
                    throw new InvalidDataException("Snapshot transfer is absent or oversized.");
                using var stream = new MemoryStream(bytes.ToArray(), false);
                using var reader = new BinaryReader(stream, Utf8, true);
                if (reader.ReadUInt32() != Magic
                    || reader.ReadInt32() != SchemaVersion)
                    throw new InvalidDataException("Snapshot transfer header is unsupported.");
                string transferId = ReadString(reader);
                ImmutableDigest digest = new ImmutableDigest(
                    ReadExact(reader, ImmutableDigest.Sha256Length));
                int snapshotLength = reader.ReadInt32();
                if (snapshotLength <= 0 || snapshotLength > MaximumSnapshotBytes)
                    throw new InvalidDataException("Snapshot transfer length is invalid.");
                ImmutablePayload snapshotBytes = new ImmutablePayload(
                    ReadExact(reader, snapshotLength));
                CanonicalSnapshot snapshot;
                string reason;
                bool decoded = _snapshots.TryDecode(
                    snapshotBytes, out snapshot, out reason);
                if (stream.Position != stream.Length || !decoded)
                    throw new InvalidDataException(
                        string.IsNullOrEmpty(reason)
                            ? "Snapshot transfer snapshot is invalid."
                            : reason);
                envelope = new SnapshotTransferEnvelope(transferId, digest, snapshot);
                return true;
            }
            catch (Exception exception) when (
                exception is InvalidDataException
                || exception is IOException
                || exception is ArgumentException)
            {
                failure = exception.Message;
                return false;
            }
        }

        public static bool HasMagic(ImmutablePayload bytes)
        {
            if (bytes == null || bytes.Length < sizeof(uint)) return false;
            byte[] value = bytes.ToArray();
            return value[0] == unchecked((byte)Magic)
                && value[1] == unchecked((byte)(Magic >> 8))
                && value[2] == unchecked((byte)(Magic >> 16))
                && value[3] == unchecked((byte)(Magic >> 24));
        }

        private static void WriteString(BinaryWriter writer, string value)
        {
            byte[] bytes = Utf8.GetBytes(value);
            if (bytes.Length == 0 || bytes.Length > 1024)
                throw new ArgumentException("Snapshot transfer identity is invalid.");
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadString(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length <= 0 || length > 1024)
                throw new InvalidDataException("Snapshot transfer identity is invalid.");
            return Utf8.GetString(ReadExact(reader, length));
        }

        private static byte[] ReadExact(BinaryReader reader, int length)
        {
            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (length <= 0 || length > remaining)
                throw new InvalidDataException("Snapshot transfer is truncated.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException("Snapshot transfer is truncated.");
            return bytes;
        }
    }
}
