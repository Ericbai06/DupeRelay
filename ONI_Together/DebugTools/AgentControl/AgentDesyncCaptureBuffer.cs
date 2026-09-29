#if DEBUG
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace ONI_Together.DebugTools.AgentControl
{
    internal sealed class AgentDesyncCaptureFrame
    {
        internal long Generation, Tick, Sequence, CaptureIndex;
        internal int Width, Height;
        internal string Phase, Diagnostics;
        internal double CaptureMilliseconds;
        internal byte[] Grid;
        internal long Bytes => Grid.LongLength + Encoding.UTF8.GetByteCount(Diagnostics ?? "") + 512;
    }

    // No Unity or JSON dependency: exercise retention and the exact wire bytes independently.
    internal sealed class AgentDesyncCaptureBuffer
    {
        internal readonly Queue<AgentDesyncCaptureFrame> Frames = new Queue<AgentDesyncCaptureFrame>();
        internal readonly int MaximumFrames;
        internal readonly long MaximumBytes;
        internal long Bytes, DroppedFrames, DroppedBytes;
        internal Func<AgentDesyncCaptureFrame, bool> Spill;

        internal AgentDesyncCaptureBuffer(int maximumFrames, long maximumBytes)
        {
            if (maximumFrames < 1 || maximumBytes < 1) throw new ArgumentOutOfRangeException();
            MaximumFrames = maximumFrames;
            MaximumBytes = maximumBytes;
        }

        internal void Add(AgentDesyncCaptureFrame frame)
        {
            if (frame.Bytes > MaximumBytes)
            {
                DroppedFrames++; DroppedBytes += frame.Bytes;
                throw new InvalidOperationException("One capture exceeds maxBytes; increase the budget or use a smaller world.");
            }
            while (Frames.Count >= MaximumFrames || Bytes + frame.Bytes > MaximumBytes)
            {
                var removed = Frames.Dequeue();
                Bytes -= removed.Bytes;
                if (Spill == null || !Spill(removed)) { DroppedBytes += removed.Bytes; DroppedFrames++; }
            }
            Frames.Enqueue(frame); Bytes += frame.Bytes;
        }

        internal static byte[] CopyGrid(int width, int height, IntPtr elements, IntPtr mass,
            IntPtr temperature, IntPtr diseaseIndices, IntPtr diseaseCounts)
        {
            if (!BitConverter.IsLittleEndian || width <= 0 || height <= 0)
                throw new InvalidOperationException("Grid dimensions or little-endian storage unavailable.");
            int cells = checked(width * height);
            var pointers = new[] { elements, mass, temperature, diseaseIndices, diseaseCounts };
            var strides = new[] { 2, 4, 4, 1, 4 };
            foreach (var pointer in pointers)
                if (pointer == IntPtr.Zero) throw new InvalidOperationException("A grid readback pointer is unavailable.");
            var result = new byte[checked(cells * 15)];
            int offset = 0;
            for (int i = 0; i < pointers.Length; i++)
            {
                int bytes = checked(cells * strides[i]);
                Marshal.Copy(pointers[i], result, offset, bytes);
                offset += bytes;
            }
            return result;
        }
    }
}
#endif
