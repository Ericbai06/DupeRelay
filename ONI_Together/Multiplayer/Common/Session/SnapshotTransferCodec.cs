using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Session
{
    public sealed class SnapshotTransferEnvelope
    {
        private readonly ImmutablePayload[] _journalBacklog;

        public string TransferId { get; }
        public ImmutableDigest TransferDigest { get; }
        public CanonicalSnapshot Snapshot { get; }

        /// <summary>
        /// The exact canonical authority-envelope bytes of every journal frame
        /// the host published after this snapshot's prefix anchor, in order.
        /// A joiner is handed a world frozen at the anchor but is told to replay
        /// to the host's current head, and a peer still in the Loading stage is
        /// excluded from live egress, so these frames are the only way it can
        /// ever cover that distance. They travel with the snapshot rather than
        /// as separate sends because the client cannot route authority frames
        /// until its session runtime exists -- minutes later, after the world
        /// has loaded.
        /// </summary>
        public IReadOnlyList<ImmutablePayload> JournalBacklog
            => Array.AsReadOnly(_journalBacklog);

        internal SnapshotTransferEnvelope(
            string transferId,
            ImmutableDigest transferDigest,
            CanonicalSnapshot snapshot,
            ImmutablePayload[] journalBacklog)
        {
            TransferId = SessionControlValues.RequireIdentity(
                transferId, nameof(transferId));
            TransferDigest = transferDigest
                ?? throw new ArgumentNullException(nameof(transferDigest));
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            _journalBacklog = journalBacklog
                ?? throw new ArgumentNullException(nameof(journalBacklog));
        }
    }

    public sealed class SnapshotTransferCodec
    {
        public const int MaximumTransferBytes = 16 * 1024 * 1024;
        /// <summary>
        /// Bounded by what the joiner can actually hold, not by the wire.
        /// </summary>
        /// <remarks>
        /// Backlog frames queue in the client's pending-tick ledger, which caps
        /// at 512 ticks. In the worst case every frame is a tick start or its
        /// completion, so 1024 frames is exactly that ledger full. A larger
        /// backlog would be accepted here and then refused mid-replay with
        /// "Pending client tick ledger capacity was exceeded" -- which is the
        /// same join failure, discovered minutes later and further from its
        /// cause.
        /// </remarks>
        public const int MaximumBacklogFrames = 1024;
        private const int MaximumSnapshotBytes = MaximumTransferBytes - 1024;
        private const int MaximumSectionBytes = MaximumSnapshotBytes - 1;
        private const int MaximumBacklogFrameBytes = 1024 * 1024;
        private const uint Magic = 0x54534e50;
        // The outer transfer header and the snapshot section version separately.
        // Adding the backlog changed the transfer framing, not the snapshot
        // encoding, and folding one version into the other would have made an
        // unrelated snapshot codec reject its own bytes.
        // 3 since the world grid stopped being a carried section. It was
        // carried on the reading that a save round trip could not reproduce the
        // grid; two peers were then measured holding bit-identical grids at the
        // joiner's first shared canonical tick, and the write-back -- a quarter
        // of a million Replace messages landing several ticks after the state
        // they described -- was measured diverging them. The version moves
        // forward rather than back so a version-2 artifact cannot be read as if
        // its trailing section were absent.
        private const int SnapshotSchemaVersion = 3;
        private const int TransferSchemaVersion = 2;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly ImmutablePayload[] NoBacklog =
            Array.Empty<ImmutablePayload>();
        internal static CanonicalSnapshotCodec CreateSnapshotCodec()
            => new CanonicalSnapshotCodec(
                SnapshotSchemaVersion, MaximumSnapshotBytes, MaximumSectionBytes);
        private readonly CanonicalSnapshotCodec _snapshots = CreateSnapshotCodec();

        public ImmutablePayload Encode(
            SnapshotTransferIdentity transfer,
            CanonicalSnapshot snapshot,
            IReadOnlyList<ImmutablePayload> journalBacklog)
        {
            if (transfer == null) throw new ArgumentNullException(nameof(transfer));
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (journalBacklog == null)
                throw new ArgumentNullException(nameof(journalBacklog));
            if (journalBacklog.Count > MaximumBacklogFrames)
                throw new ArgumentException(
                    "Snapshot transfer journal backlog exceeds its frame limit.",
                    nameof(journalBacklog));
            byte[] snapshotBytes = _snapshots.Encode(snapshot).ToArray();
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Utf8, true);
            writer.Write(Magic);
            writer.Write(TransferSchemaVersion);
            WriteString(writer, transfer.TransferId);
            writer.Write(transfer.TransferDigest.ToArray());
            writer.Write(snapshotBytes.Length);
            writer.Write(snapshotBytes);
            writer.Write(journalBacklog.Count);
            foreach (ImmutablePayload frame in journalBacklog)
            {
                if (frame == null || frame.Length <= 0
                    || frame.Length > MaximumBacklogFrameBytes)
                    throw new ArgumentException(
                        "Snapshot transfer journal backlog frame is absent or oversized.",
                        nameof(journalBacklog));
                writer.Write(frame.Length);
                writer.Write(frame.ToArray());
            }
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
                    || reader.ReadInt32() != TransferSchemaVersion)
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
                if (!decoded)
                    throw new InvalidDataException(
                        string.IsNullOrEmpty(reason)
                            ? "Snapshot transfer snapshot is invalid."
                            : reason);
                ImmutablePayload[] backlog = ReadBacklog(reader);
                if (stream.Position != stream.Length)
                    throw new InvalidDataException(
                        "Snapshot transfer carries trailing bytes.");
                envelope = new SnapshotTransferEnvelope(
                    transferId, digest, snapshot, backlog);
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
            => bytes != null && bytes.StartsWith(Magic);

        private static void WriteString(BinaryWriter writer, string value)
        {
            byte[] bytes = Utf8.GetBytes(value);
            if (bytes.Length == 0 || bytes.Length > 1024)
                throw new ArgumentException("Snapshot transfer identity is invalid.");
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static ImmutablePayload[] ReadBacklog(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > MaximumBacklogFrames)
                throw new InvalidDataException(
                    "Snapshot transfer journal backlog count is invalid.");
            if (count == 0) return NoBacklog;
            var frames = new ImmutablePayload[count];
            for (int index = 0; index < count; index++)
            {
                int length = reader.ReadInt32();
                if (length <= 0 || length > MaximumBacklogFrameBytes)
                    throw new InvalidDataException(
                        "Snapshot transfer journal backlog frame length is invalid.");
                frames[index] = new ImmutablePayload(ReadExact(reader, length));
            }
            return frames;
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
