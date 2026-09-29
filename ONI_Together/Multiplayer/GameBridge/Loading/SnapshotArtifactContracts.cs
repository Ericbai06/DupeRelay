using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.GameBridge.Loading
{
    public sealed class SnapshotCaptureRequest
    {
        public string ArtifactId { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }

        public SnapshotCaptureRequest(
            string artifactId,
            CanonicalEpochGeneration canonicalGeneration)
        {
            if (string.IsNullOrWhiteSpace(artifactId))
                throw new ArgumentException("Artifact id is required.", nameof(artifactId));
            if (canonicalGeneration.Equals(default(CanonicalEpochGeneration)))
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            ArtifactId = artifactId;
            CanonicalGeneration = canonicalGeneration;
        }
    }

    public sealed class SnapshotArtifact
    {
        private readonly byte[] _bytes;

        public SnapshotArtifactIdentity Identity { get; }
        public int Length => _bytes.Length;

        public SnapshotArtifact(
            SnapshotArtifactIdentity identity,
            byte[] bytes)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            _bytes = bytes == null
                ? throw new ArgumentNullException(nameof(bytes))
                : (byte[])bytes.Clone();
            if (!StableDigest.Sha256(_bytes).Equals(identity.Digest))
                throw new ArgumentException(
                    "Snapshot bytes do not match the artifact digest.", nameof(bytes));
        }

        public byte[] ToArray() => (byte[])_bytes.Clone();
    }

    /// <summary>
    /// Reads the world the local game currently has open.
    /// </summary>
    /// <remarks>
    /// This used to also carry <c>ResolveDownloadedArtifactPath</c>, which
    /// resolved a name into the player's cloud-synced save library and had no
    /// caller anywhere in the tree. It was removed rather than corrected: a
    /// zero-caller way to name a file inside the save library is a defect
    /// waiting for its first caller, and a joiner's world does not belong
    /// there at all.
    /// </remarks>
    public interface ISnapshotArtifactPort
    {
        string ActiveArtifactId { get; }
        bool TryDescribeActiveArtifact(out string artifactId);
        SnapshotArtifact Capture(SnapshotCaptureRequest request);
    }
}
