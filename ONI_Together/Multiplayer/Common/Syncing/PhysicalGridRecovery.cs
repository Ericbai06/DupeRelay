using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Common.Syncing
{
    public readonly struct GridSealIdentity : IEquatable<GridSealIdentity>
    {
        public CanonicalEpochGeneration Generation { get; }
        public long Tick { get; }
        public long Sequence { get; }
        public StateHashSealPhase Phase { get; }
        public GridSealIdentity(CanonicalEpochGeneration generation, long tick, long sequence, StateHashSealPhase phase)
        {
            if (generation.Value <= 0 || tick < 0 || sequence < 0 || !Enum.IsDefined(typeof(StateHashSealPhase), phase))
                throw new ArgumentOutOfRangeException(nameof(tick));
            Generation = generation; Tick = tick; Sequence = sequence; Phase = phase;
        }
        public bool Equals(GridSealIdentity other) => Generation == other.Generation && Tick == other.Tick && Sequence == other.Sequence && Phase == other.Phase;
        public override bool Equals(object obj) => obj is GridSealIdentity other && Equals(other);
        public override int GetHashCode() => Generation.GetHashCode() ^ Tick.GetHashCode() ^ Sequence.GetHashCode() ^ (int)Phase;
    }

    public sealed class PhysicalGridManifest
    {
        public GridSealIdentity Identity { get; }
        public int Width { get; }
        public int Height { get; }
        public IReadOnlyList<ImmutableDigest> Chunks { get; }
        public PhysicalGridManifest(GridSealIdentity identity, int width, int height, IEnumerable<ImmutableDigest> chunks)
        {
            PhysicalGridSnapshot.ValidateDimensions(width, height);
            var values = chunks?.ToArray() ?? throw new ArgumentNullException(nameof(chunks));
            if (values.Length != PhysicalGridSnapshot.ChunkCount(width, height) || values.Any(x => x == null))
                throw new ArgumentException("Invalid chunk manifest.", nameof(chunks));
            Identity = identity; Width = width; Height = height; Chunks = Array.AsReadOnly(values);
        }
        public int[] DifferentChunks(PhysicalGridManifest other)
        {
            if (other == null || !Identity.Equals(other.Identity) || Width != other.Width || Height != other.Height)
                throw new InvalidOperationException("Grid seals do not identify the same boundary and dimensions.");
            return Enumerable.Range(0, Chunks.Count).Where(i => !Chunks[i].Equals(other.Chunks[i])).ToArray();
        }
    }

    public sealed class GridChunkPatch
    {
        public GridSealIdentity Identity { get; }
        public int Index { get; }
        public ImmutablePayload Cells { get; }
        public GridChunkPatch(GridSealIdentity identity, int index, ImmutablePayload cells)
        {
            if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
            Identity = identity; Index = index; Cells = cells ?? throw new ArgumentNullException(nameof(cells));
        }
    }

    // Interleaved little-endian bytes: element u16, mass f32 bits, temperature f32 bits,
    // disease u8, disease count i32. No conversion through floating point.
    public sealed class PhysicalGridSnapshot
    {
        public const int BytesPerCell = 15;
        public const int ChunkSize = 32;
        private readonly byte[] _cells;
        public int Width { get; }
        public int Height { get; }
        public PhysicalGridSnapshot(int width, int height, byte[] cells)
        {
            ValidateDimensions(width, height);
            if (cells == null || cells.Length != checked(width * height * BytesPerCell))
                throw new ArgumentException("Grid byte count does not match dimensions.", nameof(cells));
            Width = width; Height = height; _cells = (byte[])cells.Clone();
        }
        internal static void ValidateDimensions(int width, int height)
        {
            if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue / BytesPerCell)
                throw new ArgumentOutOfRangeException(nameof(width));
        }
        public static int ChunkCount(int width, int height) { ValidateDimensions(width, height); return checked(((width + 31) / 32) * ((height + 31) / 32)); }
        public byte[] ToArray() => (byte[])_cells.Clone();
        public unsafe ImmutablePayload CaptureLegacyCanonicalState()
        {
            byte[] canonical = new byte[checked(12 + _cells.Length)];
            Buffer.BlockCopy(BitConverter.GetBytes(1), 0, canonical, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(Width), 0, canonical, 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(Height), 0, canonical, 8, 4);
            int count = Width * Height;
            fixed (byte* source = _cells)
            fixed (byte* destination = canonical)
            {
                byte* output = destination + 12;
                for (int cell = 0; cell < count; cell++) { *(ushort*)output = *(ushort*)(source + cell * 15); output += 2; }
                for (int cell = 0; cell < count; cell++) { *(uint*)output = *(uint*)(source + cell * 15 + 2); output += 4; }
                for (int cell = 0; cell < count; cell++) { *(uint*)output = *(uint*)(source + cell * 15 + 6); output += 4; }
                for (int cell = 0; cell < count; cell++) *output++ = source[cell * 15 + 10];
                for (int cell = 0; cell < count; cell++) { *(uint*)output = *(uint*)(source + cell * 15 + 11); output += 4; }
            }
            return new ImmutablePayload(StableDigest.Sha256(canonical).ToArray());
        }
        public GridChunkPatch GetChunk(GridSealIdentity identity, int index)
        {
            if (index < 0 || index >= ChunkCount(Width, Height)) throw new ArgumentOutOfRangeException(nameof(index));
            int columns = (Width + 31) / 32, x = index % columns * 32, y = index / columns * 32;
            int w = Math.Min(32, Width - x), h = Math.Min(32, Height - y);
            byte[] bytes = new byte[w * h * BytesPerCell];
            for (int row = 0; row < h; row++) Buffer.BlockCopy(_cells, ((y + row) * Width + x) * BytesPerCell, bytes, row * w * BytesPerCell, w * BytesPerCell);
            return new GridChunkPatch(identity, index, new ImmutablePayload(bytes));
        }
        private static void WriteInt(byte[] bytes, int offset, int value)
        {
            bytes[offset] = (byte)value; bytes[offset + 1] = (byte)(value >> 8);
            bytes[offset + 2] = (byte)(value >> 16); bytes[offset + 3] = (byte)(value >> 24);
        }
        private static int WriteChunkHeader(byte[] bytes, int width, int height, int index)
        {
            int columns = (width + 31) / 32, x = index % columns * 32, y = index / columns * 32;
            int w = Math.Min(32, width - x), h = Math.Min(32, height - y);
            WriteInt(bytes, 0, 1); WriteInt(bytes, 4, width); WriteInt(bytes, 8, height); WriteInt(bytes, 12, index);
            WriteInt(bytes, 16, x); WriteInt(bytes, 20, y); WriteInt(bytes, 24, w); WriteInt(bytes, 28, h);
            return w * h * BytesPerCell;
        }
        public static ImmutableDigest HashChunk(int width, int height, GridChunkPatch patch)
        {
            if (patch == null) throw new ArgumentNullException(nameof(patch));
            if (patch.Index >= ChunkCount(width, height)) throw new ArgumentOutOfRangeException(nameof(patch));
            byte[] canonical = new byte[checked(32 + patch.Cells.Length)];
            int length = WriteChunkHeader(canonical, width, height, patch.Index);
            if (patch.Cells.Length != length) throw new ArgumentException("Invalid edge chunk size.", nameof(patch));
            patch.Cells.CopyTo(canonical, 32);
            return StableDigest.Sha256(canonical);
        }
        public PhysicalGridManifest Manifest(GridSealIdentity identity)
        {
            int count = ChunkCount(Width, Height), columns = (Width + 31) / 32;
            var hashes = new ImmutableDigest[count];
            // One small scratch buffer for the entire manifest. Do not construct
            // network payloads, clone each chunk or hash its bytes a second time.
            byte[] canonical = new byte[32 + ChunkSize * ChunkSize * BytesPerCell];
            using var hash = SHA256.Create();
            for (int index = 0; index < count; index++)
            {
                int length = WriteChunkHeader(canonical, Width, Height, index);
                int x = index % columns * 32, y = index / columns * 32;
                int w = Math.Min(32, Width - x), h = Math.Min(32, Height - y);
                for (int row = 0; row < h; row++)
                    Buffer.BlockCopy(_cells, ((y + row) * Width + x) * BytesPerCell, canonical, 32 + row * w * BytesPerCell, w * BytesPerCell);
                hashes[index] = new ImmutableDigest(hash.ComputeHash(canonical, 0, 32 + length));
            }
            return new PhysicalGridManifest(identity, Width, Height, hashes);
        }

    }

    public sealed class PhysicalGridSealStore
    {
        private int _capacity;
        private readonly object _gate = new object();
        private readonly List<KeyValuePair<GridSealIdentity, PhysicalGridSnapshot>> _snapshots = new();
        public PhysicalGridSealStore(int capacity = 8) { if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity)); _capacity = capacity; }
        public void ConfigureCapacity(int capacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            lock (_gate)
            {
                _capacity = capacity;
                if (_snapshots.Count > capacity) _snapshots.RemoveRange(0, _snapshots.Count - capacity);
            }
        }
        public void Retain(GridSealIdentity identity, PhysicalGridSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            lock (_gate)
            {
                if (_snapshots.Count > 0 && _snapshots[0].Key.Generation != identity.Generation) _snapshots.Clear();
                _snapshots.RemoveAll(x => x.Key.Equals(identity));
                _snapshots.Add(new KeyValuePair<GridSealIdentity, PhysicalGridSnapshot>(identity, snapshot));
                if (_snapshots.Count > _capacity) _snapshots.RemoveAt(0);
            }
        }
        public bool TryGet(GridSealIdentity identity, out PhysicalGridSnapshot snapshot)
        {
            lock (_gate) { snapshot = _snapshots.FirstOrDefault(x => x.Key.Equals(identity)).Value; return snapshot != null; }
        }
        public bool TryCreatePatches(GridSealIdentity identity, IEnumerable<int> indices, out IReadOnlyList<GridChunkPatch> patches)
        {
            patches = Array.Empty<GridChunkPatch>();
            if (!TryGet(identity, out var snapshot)) return false;
            int[] requested = indices?.ToArray() ?? throw new ArgumentNullException(nameof(indices));
            if (requested.Length == 0 || requested.Distinct().Count() != requested.Length || requested.Any(i => i < 0 || i >= PhysicalGridSnapshot.ChunkCount(snapshot.Width, snapshot.Height))) return false;
            patches = Array.AsReadOnly(requested.Select(i => snapshot.GetChunk(identity, i)).ToArray()); return true;
        }
    }

    public interface IPhysicalGridSnapshotContributor : IReadOnlyStateHashContributor { PhysicalGridSnapshot CapturePhysicalGrid(); }
    public interface IPhysicalGridCorrectionPort
    {
        bool TryApplyAtBoundary(GridSealIdentity identity, IReadOnlyList<GridChunkPatch> patches, out string reason);
        PhysicalGridSnapshot CaptureAtBoundary(GridSealIdentity identity);
    }
    public enum GridRecoveryStatus { Ready, AwaitingChunks, RequiresSnapshot, Failed }
    public sealed class PhysicalGridRecoveryCoordinator
    {
        private readonly IPhysicalGridCorrectionPort _port;
        private PhysicalGridManifest _authority;
        private int[] _requested = Array.Empty<int>();
        public GridRecoveryStatus Status { get; private set; } = GridRecoveryStatus.Ready;
        public bool CanAdvance => Status == GridRecoveryStatus.Ready;
        public IReadOnlyList<int> RequestedChunks => Array.AsReadOnly(_requested);
        public PhysicalGridRecoveryCoordinator(IPhysicalGridCorrectionPort port) { _port = port ?? throw new ArgumentNullException(nameof(port)); }
        public void Compare(PhysicalGridManifest local, PhysicalGridManifest authority)
        {
            if (!CanAdvance) throw new InvalidOperationException("A grid recovery is already pending.");
            if (authority == null || authority.Identity.Phase != StateHashSealPhase.PostExecution)
                throw new InvalidOperationException("Grid recovery requires a post-execution seal.");
            _requested = local.DifferentChunks(authority); _authority = authority;
            if (_requested.Length > 0) Status = GridRecoveryStatus.AwaitingChunks;
        }
        public void RequireSnapshot() { Status = GridRecoveryStatus.RequiresSnapshot; }
        public bool Apply(IReadOnlyList<GridChunkPatch> patches, out string reason)
        {
            reason = null;
            if (Status != GridRecoveryStatus.AwaitingChunks) { reason = "No pending recovery."; return false; }
            if (patches == null || patches.Count != _requested.Length || patches.Select(p => p.Index).Distinct().Count() != patches.Count || patches.Any(p => !p.Identity.Equals(_authority.Identity) || !_requested.Contains(p.Index)))
            { Status = GridRecoveryStatus.Failed; reason = "Patch set does not match the requested seal."; return false; }
            try
            {
                if (patches.Any(p => !PhysicalGridSnapshot.HashChunk(_authority.Width, _authority.Height, p).Equals(_authority.Chunks[p.Index])))
                { Status = GridRecoveryStatus.Failed; reason = "Patch digest mismatch."; return false; }
                if (!_port.TryApplyAtBoundary(_authority.Identity, patches, out reason)) { Status = GridRecoveryStatus.RequiresSnapshot; return false; }
                var repaired = _port.CaptureAtBoundary(_authority.Identity).Manifest(_authority.Identity);
                if (repaired.DifferentChunks(_authority).Length != 0) { Status = GridRecoveryStatus.Failed; reason = "Native readback did not match authority."; return false; }
                Status = GridRecoveryStatus.Ready; _requested = Array.Empty<int>(); return true;
            }
            catch (Exception ex) { Status = GridRecoveryStatus.Failed; reason = ex.Message; return false; }
        }
    }
}
