using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    internal sealed class NativePhysicalGridStateContributor : IReadOnlyStateHashContributor
    {
        private readonly object _gate = new object();
#if !OS_MAC
        private readonly byte[] _buffer = new byte[65536];
#endif
        public string ContributorId => "native.physical-grid/v1";

        public unsafe ImmutablePayload CaptureCanonicalState()
        {
            lock (_gate)
            {
                int width = Grid.WidthInCells, height = Grid.HeightInCells;
                if (!BitConverter.IsLittleEndian || width <= 0 || height <= 0)
                    throw new InvalidOperationException("Physical grid dimensions or byte order are unavailable.");
                int cells = checked(width * height);
#if OS_MAC
                using var hash = new MacNativeSha256();
#else
                using var hash = SHA256.Create();
#endif
                byte[] header = new byte[12];
                Buffer.BlockCopy(BitConverter.GetBytes(1), 0, header, 0, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(width), 0, header, 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(height), 0, header, 8, 4);
                fixed (byte* headerBytes = header)
                    Append(hash, (IntPtr)headerBytes, header.Length);
                // Dense game readback arrays, not the padded native worker's
                // mutable buffers. Preserve every float bit and disease value.
                Append(hash, (IntPtr)Grid.elementIdx, checked(cells * 2));
                Append(hash, (IntPtr)Grid.mass, checked(cells * 4));
                Append(hash, (IntPtr)Grid.temperature, checked(cells * 4));
                Append(hash, (IntPtr)Grid.diseaseIdx, cells);
                Append(hash, (IntPtr)Grid.diseaseCount, checked(cells * 4));
#if OS_MAC
                return new ImmutablePayload(hash.Finish());
#else
                hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return new ImmutablePayload(hash.Hash);
#endif
            }
        }

#if OS_MAC
        private static void Append(MacNativeSha256 hash, IntPtr source, int bytes)
        {
            if (source == IntPtr.Zero)
                throw new InvalidOperationException("Physical grid readback buffer is unavailable.");
            hash.Append(source, bytes);
        }
#else
        private void Append(HashAlgorithm hash, IntPtr source, int bytes)
        {
            if (source == IntPtr.Zero)
                throw new InvalidOperationException("Physical grid readback buffer is unavailable.");
            for (int offset = 0; offset < bytes;)
            {
                int count = Math.Min(_buffer.Length, bytes - offset);
                Marshal.Copy(IntPtr.Add(source, offset), _buffer, 0, count);
                hash.TransformBlock(_buffer, 0, count, _buffer, 0);
                offset += count;
            }
        }
#endif
    }
}
