#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ONI_Together.DebugTools.AgentControl
{
    internal sealed class AgentDesyncCaptureStoredFrame
    {
        internal string GridFile, BaseGridFile, Metadata;
        internal long CaptureIndex, DiskBytes, MetadataBytes;
    }

    // Bounded persistent tail. Dependants are evicted with their full keyframe,
    // so every surviving XOR chain can be reconstructed from listed files alone.
    internal sealed class AgentDesyncCaptureStorage
    {
        internal readonly List<AgentDesyncCaptureStoredFrame> Frames = new List<AgentDesyncCaptureStoredFrame>();
        internal long DiskBytes, MetadataBytes, EvictedFrames, EvictedBytes;
        private readonly string _directory;
        private readonly long _maxDiskBytes, _maxMetadataBytes;
        private readonly int _maxFrames, _keyframeInterval;
        private byte[] _previous;
        private long _generation, _lastIndex;
        private int _width, _height, _chainLength;

        internal AgentDesyncCaptureStorage(string directory, long maxDiskBytes, long maxMetadataBytes,
            int maxFrames, int keyframeInterval = 32)
        {
            if (maxDiskBytes <= 0 || maxMetadataBytes <= 0 || maxFrames < 1 || keyframeInterval < 1)
                throw new ArgumentOutOfRangeException();
            _directory = directory; _maxDiskBytes = maxDiskBytes; _maxMetadataBytes = maxMetadataBytes;
            _maxFrames = maxFrames; _keyframeInterval = keyframeInterval;
        }

        internal void Add(AgentDesyncCaptureFrame frame, string metadata)
        {
            // Freeze can revisit the retained in-memory tail after an export retry.
            if (frame.CaptureIndex <= _lastIndex) return;
            long metadataBytes = Encoding.UTF8.GetByteCount(metadata) + 256;
            if (metadataBytes > _maxMetadataBytes) throw new IOException("One frame exceeds persistent metadata budget.");
            bool full = Frames.Count == 0 || _previous == null || _generation != frame.Generation || _width != frame.Width
                || _height != frame.Height || _chainLength >= _keyframeInterval;
            byte[] compressed = Compress(full ? frame.Grid : Xor(frame.Grid, _previous));
            if (compressed.LongLength > _maxDiskBytes)
                throw new IOException("One compressed frame exceeds persistent grid budget.");
            while (Frames.Count + 1 > _maxFrames || DiskBytes + compressed.LongLength > _maxDiskBytes
                || MetadataBytes + metadataBytes > _maxMetadataBytes)
            {
                // If this is the only chain, the new frame must become independent
                // before that chain is evicted. This keeps the latest frame forever usable.
                bool onlyChain = Frames.Count > 0;
                for (int i = 1; i < Frames.Count; i++) if (Frames[i].BaseGridFile == null) { onlyChain = false; break; }
                if (onlyChain && !full)
                {
                    full = true; compressed = Compress(frame.Grid);
                    if (compressed.LongLength > _maxDiskBytes)
                        throw new IOException("One full keyframe exceeds persistent grid budget.");
                }
                EvictOldestGroup();
            }
            string name = "grid-" + frame.CaptureIndex.ToString("D8") + ".bin.gz";
            string path = Path.Combine(_directory, name);
            using (var file = new FileStream(path + ".partial", FileMode.Create, FileAccess.Write, FileShare.None))
                file.Write(compressed, 0, compressed.Length);
            File.Move(path + ".partial", path);
            Frames.Add(new AgentDesyncCaptureStoredFrame
            {
                GridFile = name, BaseGridFile = full ? null : Frames[Frames.Count - 1].GridFile,
                CaptureIndex = frame.CaptureIndex, DiskBytes = compressed.LongLength,
                MetadataBytes = metadataBytes, Metadata = metadata,
            });
            DiskBytes += compressed.LongLength; MetadataBytes += metadataBytes;
            _previous = frame.Grid; _generation = frame.Generation; _width = frame.Width; _height = frame.Height;
            _lastIndex = frame.CaptureIndex; _chainLength = full ? 1 : _chainLength + 1;
        }

        private void EvictOldestGroup()
        {
            if (Frames.Count == 0) throw new IOException("Capture budget cannot retain the incoming frame.");
            int count = 1;
            while (count < Frames.Count && Frames[count].BaseGridFile != null) count++;
            var removed = Frames.GetRange(0, count);
            Frames.RemoveRange(0, count);
            foreach (var frame in removed)
            {
                DiskBytes -= frame.DiskBytes; MetadataBytes -= frame.MetadataBytes;
                EvictedFrames++; EvictedBytes += frame.DiskBytes;
            }
            Exception deleteError = null;
            foreach (var frame in removed)
            {
                try { File.Delete(Path.Combine(_directory, frame.GridFile)); }
                catch (Exception error) { deleteError = error; }
            }
            if (deleteError != null) throw new IOException("Failed to delete an evicted capture file; directory may contain unlisted orphan files.", deleteError);
        }

        internal static unsafe byte[] Xor(byte[] current, byte[] previous)
        {
            if (current.Length != previous.Length) throw new ArgumentException("XOR grid lengths differ.");
            var output = new byte[current.Length];
            fixed (byte* a = current, b = previous, c = output)
            {
                int words = current.Length / 8;
                for (int i = 0; i < words; i++) ((ulong*)c)[i] = ((ulong*)a)[i] ^ ((ulong*)b)[i];
                for (int i = words * 8; i < current.Length; i++) c[i] = (byte)(a[i] ^ b[i]);
            }
            return output;
        }

        private static byte[] Compress(byte[] bytes)
        {
            using (var memory = new MemoryStream())
            {
                using (var gzip = new GZipStream(memory, System.IO.Compression.CompressionLevel.Fastest, true))
                    gzip.Write(bytes, 0, bytes.Length);
                return memory.ToArray();
            }
        }
    }
}
#endif
