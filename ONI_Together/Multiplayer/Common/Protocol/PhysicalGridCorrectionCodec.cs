using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Common.Protocol
{
    public sealed class PhysicalGridCorrectionMessage
    {
        public bool IsRequest { get; }
        public GridSealIdentity Identity { get; }
        public IReadOnlyList<int> Indices { get; }
        public IReadOnlyList<GridChunkPatch> Patches { get; }
        public bool Available { get; }
        public PhysicalGridCorrectionMessage(GridSealIdentity identity, IEnumerable<int> indices)
        { Identity = identity; IsRequest = true; Indices = Array.AsReadOnly(indices.ToArray()); Patches = Array.Empty<GridChunkPatch>(); }
        public PhysicalGridCorrectionMessage(GridSealIdentity identity, bool available, IEnumerable<GridChunkPatch> patches)
        { Identity = identity; Available = available; Patches = Array.AsReadOnly(patches.ToArray()); Indices = Array.Empty<int>(); }
    }

    public static class PhysicalGridCorrectionCodec
    {
        public const uint Magic = 0x52474950;
        public const int MaximumChunks = 4096;
        public const int MaximumBytes = 16 * 1024 * 1024 - 16;
        public static bool HasMagic(ImmutablePayload bytes)
            => bytes != null && bytes.TryReadUInt32LittleEndian(0, out uint magic) && magic == Magic;
        public static ImmutablePayload Encode(PhysicalGridCorrectionMessage message)
        {
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(Magic); writer.Write(ProtocolCompatibility.Current); writer.Write(1); writer.Write(message.IsRequest ? 1 : 2);
            WriteIdentity(writer, message.Identity);
            if (message.IsRequest)
            {
                ValidateIndices(message.Indices); writer.Write(message.Indices.Count);
                foreach (int i in message.Indices) writer.Write(i);
            }
            else
            {
                writer.Write(message.Available); writer.Write(message.Patches.Count);
                if (!message.Available && message.Patches.Count != 0) throw new ArgumentException("Unavailable response contains patches.");
                ValidateIndices(message.Patches.Select(x => x.Index).ToArray(), allowEmpty: !message.Available);
                foreach (var patch in message.Patches)
                {
                    if (!patch.Identity.Equals(message.Identity) || patch.Cells.Length == 0 || patch.Cells.Length > 32 * 32 * 15) throw new ArgumentException("Invalid patch.");
                    writer.Write(patch.Index); writer.Write(patch.Cells.Length); writer.Write(patch.Cells.ToArray());
                }
            }
            writer.Flush(); if (stream.Length > MaximumBytes) throw new ArgumentException("Correction message is oversized.");
            return new ImmutablePayload(stream.ToArray());
        }
        public static bool TryDecode(ImmutablePayload bytes, out PhysicalGridCorrectionMessage message)
        {
            message = null;
            try
            {
                if (bytes == null || bytes.Length == 0 || bytes.Length > MaximumBytes) return false;
                using var stream = new MemoryStream(bytes.ToArray()); using var reader = new BinaryReader(stream, Encoding.UTF8, true);
                if (reader.ReadUInt32() != Magic || reader.ReadInt32() != ProtocolCompatibility.Current || reader.ReadInt32() != 1) return false;
                int kind = reader.ReadInt32(); var identity = ReadIdentity(reader);
                if (kind == 1)
                {
                    int count = ReadCount(reader, MaximumChunks); var indices = new int[count]; for (int i = 0; i < count; i++) indices[i] = reader.ReadInt32();
                    ValidateIndices(indices); message = new PhysicalGridCorrectionMessage(identity, indices);
                }
                else if (kind == 2)
                {
                    byte flag = reader.ReadByte(); if (flag > 1) return false; bool available = flag == 1;
                    int count = ReadCount(reader, MaximumChunks); var patches = new GridChunkPatch[count];
                    for (int i = 0; i < count; i++)
                    {
                        int index = reader.ReadInt32(), length = ReadCount(reader, 32 * 32 * 15);
                        if (length == 0) return false;
                        patches[i] = new GridChunkPatch(identity, index, new ImmutablePayload(ReadExact(reader, length)));
                    }
                    ValidateIndices(patches.Select(x => x.Index).ToArray(), !available);
                    if (!available && count != 0) return false;
                    message = new PhysicalGridCorrectionMessage(identity, available, patches);
                }
                else return false;
                return stream.Position == stream.Length;
            }
            catch (Exception e) when (e is IOException || e is ArgumentException || e is OverflowException) { message = null; return false; }
        }
        internal static void WriteSeal(BinaryWriter writer, StateHashSeal seal)
        {
            writer.Write(seal != null);
            if (seal == null) return;
            ValidateCombined(seal.Entries, seal.CombinedDigest);
            if (seal.Entries.Count > 128) throw new ArgumentException("Too many state domains.");
            writer.Write(seal.Entries.Count);
            foreach (var entry in seal.Entries)
            {
                byte[] id = Encoding.UTF8.GetBytes(entry.ContributorId); if (id.Length > 512) throw new ArgumentException("Domain name is oversized.");
                writer.Write(id.Length); writer.Write(id); writer.Write(entry.Digest.ToArray());
            }
            var manifest = seal.PhysicalGridManifest; writer.Write(manifest != null);
            if (manifest == null) return;
            writer.Write(manifest.Width); writer.Write(manifest.Height); writer.Write(manifest.Chunks.Count);
            if (manifest.Chunks.Count > MaximumChunks) throw new ArgumentException("Grid manifest is oversized.");
            foreach (var digest in manifest.Chunks) writer.Write(digest.ToArray());
        }
        internal static StateHashSeal ReadSeal(BinaryReader reader, CanonicalEpochGeneration generation, long tick, long sequence, ImmutableDigest combined)
        {
            byte present = reader.ReadByte(); if (present > 1) throw new InvalidDataException("Invalid seal flag."); if (present == 0) return null;
            int count = ReadCount(reader, 128); var entries = new StateHashEntry[count]; var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                string id = new UTF8Encoding(false, true).GetString(ReadExact(reader, ReadCount(reader, 512)));
                if (!names.Add(id)) throw new InvalidDataException("Duplicate domain.");
                entries[i] = new StateHashEntry(id, new ImmutableDigest(ReadExact(reader, 32)));
            }
            ValidateCombined(entries, combined);
            var seal = new StateHashSeal(generation, tick, sequence, StateHashSealPhase.PostExecution, combined, entries);
            byte grid = reader.ReadByte(); if (grid > 1) throw new InvalidDataException("Invalid grid flag.");
            if (grid == 1)
            {
                int width = reader.ReadInt32(), height = reader.ReadInt32(); int chunks = ReadCount(reader, MaximumChunks);
                var digests = new ImmutableDigest[chunks]; for (int i = 0; i < chunks; i++) digests[i] = new ImmutableDigest(ReadExact(reader, 32));
                seal.PhysicalGridManifest = new PhysicalGridManifest(new GridSealIdentity(generation, tick, sequence, StateHashSealPhase.PostExecution), width, height, digests);
            }
            return seal;
        }
        private static void ValidateCombined(IReadOnlyList<StateHashEntry> entries, ImmutableDigest combined)
        {
            if (entries.Count == 0) throw new InvalidDataException("Correction seal has no state domains.");
            var canonical = new List<byte>(); string previous = null;
            foreach (var entry in entries)
            {
                if (previous != null && StringComparer.Ordinal.Compare(previous, entry.ContributorId) >= 0)
                    throw new InvalidDataException("State domains are not in canonical order.");
                previous = entry.ContributorId; byte[] id = Encoding.UTF8.GetBytes(entry.ContributorId);
                canonical.Add((byte)(id.Length >> 24)); canonical.Add((byte)(id.Length >> 16));
                canonical.Add((byte)(id.Length >> 8)); canonical.Add((byte)id.Length);
                canonical.AddRange(id); canonical.AddRange(entry.Digest.ToArray());
            }
            if (!StableDigest.Sha256(canonical.ToArray()).Equals(combined))
                throw new InvalidDataException("Correction domain digests do not reproduce the combined seal.");
        }
        private static void ValidateIndices(IReadOnlyList<int> indices, bool allowEmpty = false)
        { if ((!allowEmpty && indices.Count == 0) || indices.Count > MaximumChunks || indices.Any(x => x < 0 || x >= MaximumChunks) || indices.Distinct().Count() != indices.Count) throw new ArgumentException("Invalid chunk set."); }
        private static int ReadCount(BinaryReader reader, int max) { int count = reader.ReadInt32(); if (count < 0 || count > max) throw new InvalidDataException("Count is out of bounds."); return count; }
        private static byte[] ReadExact(BinaryReader reader, int count) { var bytes = reader.ReadBytes(count); if (bytes.Length != count) throw new EndOfStreamException(); return bytes; }
        private static void WriteIdentity(BinaryWriter writer, GridSealIdentity identity) { writer.Write(identity.Generation.Value); writer.Write(identity.Tick); writer.Write(identity.Sequence); writer.Write((int)identity.Phase); }
        private static GridSealIdentity ReadIdentity(BinaryReader reader) => new GridSealIdentity(new CanonicalEpochGeneration(reader.ReadInt64()), reader.ReadInt64(), reader.ReadInt64(), (StateHashSealPhase)reader.ReadInt32());
    }
}
