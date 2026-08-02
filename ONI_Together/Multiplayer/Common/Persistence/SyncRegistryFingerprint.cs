using System;
using System.Collections.Generic;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Persistence
{
    public sealed class SyncRegistryFingerprint : IEquatable<SyncRegistryFingerprint>
    {
        public ImmutableDigest Digest { get; }
        public string Hex => Digest.ToHex();

        public SyncRegistryFingerprint(ImmutableDigest digest)
        {
            Digest = digest ?? throw new ArgumentNullException(nameof(digest));
        }

        public bool Equals(SyncRegistryFingerprint other)
            => other != null && Digest.Equals(other.Digest);

        public override bool Equals(object obj) => Equals(obj as SyncRegistryFingerprint);
        public override int GetHashCode() => Digest.GetHashCode();
        public override string ToString() => Hex;
    }

    public sealed class ProposalRegistryFingerprint : IEquatable<ProposalRegistryFingerprint>
    {
        public ImmutableDigest Digest { get; }
        public string Hex => Digest.ToHex();

        public ProposalRegistryFingerprint(ImmutableDigest digest)
        {
            Digest = digest ?? throw new ArgumentNullException(nameof(digest));
        }

        public bool Equals(ProposalRegistryFingerprint other)
            => other != null && Digest.Equals(other.Digest);
        public override bool Equals(object obj) => Equals(obj as ProposalRegistryFingerprint);
        public override int GetHashCode() => Digest.GetHashCode();
        public override string ToString() => Hex;
    }

    public static class StableFingerprint
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        public static ImmutableDigest FromOrderedValues(IEnumerable<string> values)
        {
            if (values == null)
                throw new ArgumentNullException(nameof(values));

            List<byte> canonical = new List<byte>();
            foreach (string value in values)
            {
                if (value == null)
                    throw new ArgumentException("Fingerprint values cannot contain null.", nameof(values));
                byte[] bytes = Utf8.GetBytes(value);
                canonical.Add((byte)bytes.Length);
                canonical.Add((byte)(bytes.Length >> 8));
                canonical.Add((byte)(bytes.Length >> 16));
                canonical.Add((byte)(bytes.Length >> 24));
                canonical.AddRange(bytes);
            }
            return StableDigest.Sha256(canonical.ToArray());
        }
    }
}
