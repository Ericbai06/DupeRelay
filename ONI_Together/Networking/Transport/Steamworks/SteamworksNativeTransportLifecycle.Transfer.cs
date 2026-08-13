using System;
using System.Collections.Generic;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Steam
{
    /// <summary>
    /// Frames one canonical native wire message for Steam Networking Sockets.
    /// </summary>
    public static class SteamWireTransfer
    {
        internal const int MaximumMessageBytes = 512 * 1024;
        private const int HeaderBytes = 29;
        private const int MaximumChunkBytes = MaximumMessageBytes - HeaderBytes - 1;
        private const uint Magic = 0x46545753;
        private const byte Version = 1;

        public static IReadOnlyList<byte[]> Fragment(
            byte[] canonicalWire,
            ulong transferId)
        {
            Validate(canonicalWire, transferId);
            int count = checked(
                (canonicalWire.Length + MaximumChunkBytes - 1) / MaximumChunkBytes);
            var frames = new byte[count][];
            int offset = 0;
            for (int index = 0; index < count; index++)
            {
                int length = Math.Min(MaximumChunkBytes, canonicalWire.Length - offset);
                frames[index] = CreateFrame(
                    canonicalWire, offset, length, transferId, index, count);
                offset += length;
            }
            return Array.AsReadOnly(frames);
        }

        internal static bool HasMagic(byte[] message)
            => message != null
                && message.Length >= HeaderBytes
                && ReadUInt32(message, 0) == Magic;

        internal static bool TryRead(
            byte[] message,
            out SteamWireFragment fragment)
        {
            fragment = default;
            if (!HasMagic(message) || message[4] != Version)
                return false;
            ulong transferId = ReadUInt64(message, 5);
            int totalLength = ReadInt32(message, 13);
            int index = ReadInt32(message, 17);
            int count = ReadInt32(message, 21);
            int chunkLength = ReadInt32(message, 25);
            if (!IsValidMetadata(
                    message, transferId, totalLength, index, count, chunkLength))
                return false;
            fragment = new SteamWireFragment(
                transferId, totalLength, index, count, message, HeaderBytes, chunkLength);
            return true;
        }

        private static byte[] CreateFrame(
            byte[] source,
            int offset,
            int length,
            ulong transferId,
            int index,
            int count)
        {
            var frame = new byte[HeaderBytes + length];
            WriteUInt32(frame, 0, Magic);
            frame[4] = Version;
            WriteUInt64(frame, 5, transferId);
            WriteInt32(frame, 13, source.Length);
            WriteInt32(frame, 17, index);
            WriteInt32(frame, 21, count);
            WriteInt32(frame, 25, length);
            Buffer.BlockCopy(source, offset, frame, HeaderBytes, length);
            return frame;
        }

        private static void Validate(byte[] canonicalWire, ulong transferId)
        {
            if (canonicalWire == null || canonicalWire.Length == 0
                || canonicalWire.Length > WirePayload.MaximumPayloadBytes)
                throw new ArgumentException(
                    "A bounded canonical Steam wire message is required.",
                    nameof(canonicalWire));
            if (transferId == 0)
                throw new ArgumentOutOfRangeException(nameof(transferId));
        }

        private static bool IsValidMetadata(
            byte[] message,
            ulong transferId,
            int totalLength,
            int index,
            int count,
            int chunkLength)
        {
            return transferId != 0
                && totalLength > 0
                && totalLength <= WirePayload.MaximumPayloadBytes
                && count > 0
                && count == (totalLength + MaximumChunkBytes - 1) / MaximumChunkBytes
                && index >= 0
                && index < count
                && chunkLength > 0
                && chunkLength <= MaximumChunkBytes
                && message.Length == HeaderBytes + chunkLength
                && message.Length < MaximumMessageBytes;
        }

        private static int ReadInt32(byte[] bytes, int offset)
            => unchecked((int)ReadUInt32(bytes, offset));

        private static uint ReadUInt32(byte[] bytes, int offset)
            => (uint)bytes[offset]
                | ((uint)bytes[offset + 1] << 8)
                | ((uint)bytes[offset + 2] << 16)
                | ((uint)bytes[offset + 3] << 24);

        private static ulong ReadUInt64(byte[] bytes, int offset)
            => ReadUInt32(bytes, offset)
                | ((ulong)ReadUInt32(bytes, offset + sizeof(uint)) << 32);

        private static void WriteInt32(byte[] bytes, int offset, int value)
            => WriteUInt32(bytes, offset, unchecked((uint)value));

        private static void WriteUInt32(byte[] bytes, int offset, uint value)
        {
            bytes[offset] = (byte)value;
            bytes[offset + 1] = (byte)(value >> 8);
            bytes[offset + 2] = (byte)(value >> 16);
            bytes[offset + 3] = (byte)(value >> 24);
        }

        private static void WriteUInt64(byte[] bytes, int offset, ulong value)
        {
            WriteUInt32(bytes, offset, (uint)value);
            WriteUInt32(bytes, offset + sizeof(uint), (uint)(value >> 32));
        }
    }

    public sealed class SteamWireReassembler
    {
        private ulong _transferId;
        private int _fragmentCount;
        private int _nextIndex;
        private int _written;
        private byte[] _buffer;

        internal bool IsPending => _buffer != null;

        public bool TryAccept(byte[] message, out byte[] canonicalWire)
        {
            canonicalWire = null;
            if (!SteamWireTransfer.TryRead(message, out SteamWireFragment fragment))
            {
                Reset();
                return false;
            }
            // A new first frame replaces an incomplete earlier transfer. This
            // is how a later admission can retry after a partial native send.
            if (fragment.Index == 0)
            {
                Reset();
                Begin(fragment);
            }
            if (!Matches(fragment))
            {
                Reset();
                return false;
            }
            Buffer.BlockCopy(
                fragment.Source, fragment.Offset, _buffer, _written, fragment.Length);
            _written += fragment.Length;
            _nextIndex++;
            if (_nextIndex != _fragmentCount)
                return false;
            if (_written != _buffer.Length)
            {
                Reset();
                return false;
            }
            canonicalWire = _buffer;
            Reset();
            return true;
        }

        public void Reset()
        {
            _transferId = 0;
            _fragmentCount = 0;
            _nextIndex = 0;
            _written = 0;
            _buffer = null;
        }

        private void Begin(SteamWireFragment fragment)
        {
            _transferId = fragment.TransferId;
            _fragmentCount = fragment.Count;
            _buffer = new byte[fragment.TotalLength];
        }

        private bool Matches(SteamWireFragment fragment)
        {
            return _buffer != null
                && fragment.TransferId == _transferId
                && fragment.TotalLength == _buffer.Length
                && fragment.Count == _fragmentCount
                && fragment.Index == _nextIndex
                && fragment.Length <= _buffer.Length - _written;
        }
    }

    internal readonly struct SteamWireFragment
    {
        internal ulong TransferId { get; }
        internal int TotalLength { get; }
        internal int Index { get; }
        internal int Count { get; }
        internal byte[] Source { get; }
        internal int Offset { get; }
        internal int Length { get; }

        internal SteamWireFragment(
            ulong transferId,
            int totalLength,
            int index,
            int count,
            byte[] source,
            int offset,
            int length)
        {
            TransferId = transferId;
            TotalLength = totalLength;
            Index = index;
            Count = count;
            Source = source;
            Offset = offset;
            Length = length;
        }
    }
}
