using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.GameBridge.Loading
{
    public enum NativeWorldLoadKind
    {
        GeneratedWorld = 1,
        SnapshotArtifact = 2
    }

    public sealed class SnapshotArtifactIdentity
    {
        public string ArtifactId { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public ImmutableDigest Digest { get; }

        public SnapshotArtifactIdentity(
            string artifactId,
            CanonicalEpochGeneration canonicalGeneration,
            ImmutableDigest digest)
        {
            if (string.IsNullOrWhiteSpace(artifactId))
                throw new ArgumentException("Artifact id is required.", nameof(artifactId));
            if (canonicalGeneration.Equals(default(CanonicalEpochGeneration)))
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            ArtifactId = artifactId;
            CanonicalGeneration = canonicalGeneration;
            Digest = digest ?? throw new ArgumentNullException(nameof(digest));
        }
    }

    public interface ISnapshotArtifactReadPort
    {
        byte[] ReadAllBytes(SnapshotArtifactIdentity artifact);
    }

    public sealed class NativeWorldLoadRequest
    {
        public WorldLoadCapability Capability { get; }
        public WorldLoadOperationGeneration OperationGeneration
            => Capability.OperationGeneration;
        public NativeWorldLoadKind Kind { get; }
        public SnapshotArtifactIdentity Artifact { get; }

        public NativeWorldLoadRequest(
            WorldLoadCapability capability,
            NativeWorldLoadKind kind,
            SnapshotArtifactIdentity artifact = null)
        {
            Capability = capability
                ?? throw new ArgumentNullException(nameof(capability));
            if (!Enum.IsDefined(typeof(NativeWorldLoadKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if ((kind == NativeWorldLoadKind.SnapshotArtifact) != (artifact != null))
                throw new ArgumentException(
                    "Snapshot loads require exactly one artifact identity.", nameof(artifact));
            ValidateCapability(capability, kind, artifact);
            Kind = kind;
            Artifact = artifact;
        }

        private static void ValidateCapability(
            WorldLoadCapability capability,
            NativeWorldLoadKind kind,
            SnapshotArtifactIdentity artifact)
        {
            bool snapshotLoad = kind == NativeWorldLoadKind.SnapshotArtifact;
            if (snapshotLoad != capability.SnapshotGeneration.HasValue)
            {
                throw new ArgumentException(
                    "Native snapshot loads require the exact snapshot-bound capability.",
                    nameof(capability));
            }
            if (snapshotLoad && capability.Role != WorldLoadLifecycleRole.ClientSnapshot
                && capability.Role != WorldLoadLifecycleRole.ClientCanonicalReload
                && capability.Role != WorldLoadLifecycleRole.HostCanonicalReload)
            {
                throw new ArgumentException(
                    "Native snapshot load capability has the wrong lifecycle role.",
                    nameof(capability));
            }
            if (!snapshotLoad && capability.Role != WorldLoadLifecycleRole.HostBootstrap
                && capability.Role != WorldLoadLifecycleRole.Standalone)
            {
                throw new ArgumentException(
                    "Generated native world capability has the wrong lifecycle role.",
                    nameof(capability));
            }
        }
    }

    public sealed class NativeWorldLoadCompletion
    {
        public NativeWorldLoadRequest Request { get; }
        public WorldLoadCapability Capability => Request.Capability;
        public WorldLoadOperationGeneration OperationGeneration
            => Capability.OperationGeneration;

        internal NativeWorldLoadCompletion(NativeWorldLoadRequest request)
        {
            Request = request ?? throw new ArgumentNullException(nameof(request));
        }
    }

    public sealed class NativeWorldLoadResult
    {
        public bool Succeeded { get; }
        public string FailureDetail { get; }

        private NativeWorldLoadResult(bool succeeded, string failureDetail)
        {
            Succeeded = succeeded;
            FailureDetail = failureDetail ?? string.Empty;
        }

        public static NativeWorldLoadResult Success { get; }
            = new(true, string.Empty);

        public static NativeWorldLoadResult Failure(string detail)
            => new(false, detail);
    }

    public interface INativeWorldLoadPort
    {
        NativeWorldLoadResult Load(
            NativeWorldLoadRequest request,
            ISnapshotArtifactReadPort artifacts);
    }

    public interface IFreshHostNativeWorldLoadPort
    {
        void ArmFreshHost(WorldLoadCapability capability);
    }

    public interface INativeWorldLoadCompletionSink
    {
        void OnWorldSpawned(NativeWorldLoadCompletion completion);
    }

    public interface IUnclaimedWorldLoadCompletionSink
    {
        void OnUnclaimedWorldSpawned();
    }

    public interface IOriginalWorldLoadPort
    {
        bool TryLoad(SaveArtifactIdentity artifact);
    }
}
