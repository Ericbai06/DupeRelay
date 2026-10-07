using System;
using System.Security.Cryptography;

namespace ONI_Together.Multiplayer.Common.Protocol
{
    public sealed class ImmutableDigest : IEquatable<ImmutableDigest>
    {
        public const int Sha256Length = 32;
        private readonly byte[] _bytes;

        public ImmutableDigest(byte[] bytes)
        {
            if (bytes == null)
                throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length != Sha256Length)
                throw new ArgumentException("A SHA-256 digest must contain exactly 32 bytes.", nameof(bytes));

            _bytes = (byte[])bytes.Clone();
        }

        public byte[] ToArray() => (byte[])_bytes.Clone();

        public string ToHex()
        {
            char[] result = new char[_bytes.Length * 2];
            const string alphabet = "0123456789abcdef";
            for (int index = 0; index < _bytes.Length; index++)
            {
                result[index * 2] = alphabet[_bytes[index] >> 4];
                result[index * 2 + 1] = alphabet[_bytes[index] & 0x0f];
            }
            return new string(result);
        }

        public bool Equals(ImmutableDigest other)
        {
            if (other == null)
                return false;
            byte[] otherBytes = other._bytes;
            int difference = 0;
            for (int index = 0; index < _bytes.Length; index++)
                difference |= _bytes[index] ^ otherBytes[index];
            return difference == 0;
        }

        public override bool Equals(object obj) => Equals(obj as ImmutableDigest);

        public override int GetHashCode() => BitConverter.ToInt32(_bytes, 0);

        public override string ToString() => ToHex();
    }

    public sealed class ImmutablePayload : IEquatable<ImmutablePayload>
    {
        private readonly byte[] _bytes;

        public int Length => _bytes.Length;
        public ImmutableDigest Digest { get; }

        public ImmutablePayload(byte[] bytes)
            : this(bytes, 0, bytes?.Length ?? 0)
        {
        }

        /// <summary>Copies the selected bytes once, retaining no caller-owned storage.</summary>
        public ImmutablePayload(byte[] bytes, int offset, int count)
        {
            if (bytes == null)
                throw new ArgumentNullException(nameof(bytes));
            if (offset < 0 || offset > bytes.Length)
                throw new ArgumentOutOfRangeException(nameof(offset));
            if (count < 0 || count > bytes.Length - offset)
                throw new ArgumentOutOfRangeException(nameof(count));

            _bytes = new byte[count];
            Buffer.BlockCopy(bytes, offset, _bytes, 0, count);
            Digest = StableDigest.Sha256(_bytes);
        }

        public byte[] ToArray() => (byte[])_bytes.Clone();

        /// <summary>Writes a defensive copy directly into the outgoing envelope.</summary>
        public void CopyTo(byte[] destination, int destinationOffset)
            => Buffer.BlockCopy(_bytes, 0, destination, destinationOffset, _bytes.Length);

        public bool TryReadUInt32LittleEndian(int offset, out uint value)
        {
            value = 0;
            if (offset < 0 || offset > _bytes.Length - sizeof(uint)) return false;
            value = (uint)_bytes[offset]
                | ((uint)_bytes[offset + 1] << 8)
                | ((uint)_bytes[offset + 2] << 16)
                | ((uint)_bytes[offset + 3] << 24);
            return true;
        }

        /// <summary>
        /// Reads the leading little-endian magic without copying the payload.
        /// Every inbound frame is probed for several magics before it is
        /// decoded, and ToArray clones the whole buffer -- megabytes, for a
        /// world snapshot -- to read four bytes.
        /// </summary>
        public bool StartsWith(uint magic)
            => _bytes.Length >= sizeof(uint)
                && _bytes[0] == unchecked((byte)magic)
                && _bytes[1] == unchecked((byte)(magic >> 8))
                && _bytes[2] == unchecked((byte)(magic >> 16))
                && _bytes[3] == unchecked((byte)(magic >> 24));

        public bool Equals(ImmutablePayload other)
        {
            if (other == null || Length != other.Length || !Digest.Equals(other.Digest))
                return false;
            for (int index = 0; index < _bytes.Length; index++)
            {
                if (_bytes[index] != other._bytes[index])
                    return false;
            }
            return true;
        }

        public override bool Equals(object obj) => Equals(obj as ImmutablePayload);

        public override int GetHashCode() => Digest.GetHashCode();
    }

    public static class StableDigest
    {
        public static ImmutableDigest Sha256(byte[] bytes)
        {
            if (bytes == null)
                throw new ArgumentNullException(nameof(bytes));
            using (SHA256 sha256 = SHA256.Create())
                return new ImmutableDigest(sha256.ComputeHash(bytes));
        }

        public static ImmutableDigest Extend(ImmutableDigest prefix, byte[] canonicalBytes)
        {
            if (prefix == null)
                throw new ArgumentNullException(nameof(prefix));
            if (canonicalBytes == null)
                throw new ArgumentNullException(nameof(canonicalBytes));

            byte[] prefixBytes = prefix.ToArray();
            byte[] combined = new byte[prefixBytes.Length + canonicalBytes.Length];
            Buffer.BlockCopy(prefixBytes, 0, combined, 0, prefixBytes.Length);
            Buffer.BlockCopy(canonicalBytes, 0, combined, prefixBytes.Length, canonicalBytes.Length);
            return Sha256(combined);
        }
    }
}
