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

    /// <summary>
    /// Why this process is loading a world: to open a session, or to take a
    /// canonical join point inside one that is already running.
    /// </summary>
    /// <remarks>
    /// Deliberately not a <see cref="WorldLoadLifecycleRole"/>, and deliberately
    /// not read off one. HostCanonicalReload is the genesis role -- it is what
    /// HostWorldReloadFence.Begin passes, what
    /// HostAuthorityCoordinator.ScheduleRestoreAfterCompletedReload requires,
    /// and what arms the genesis pump in
    /// ProductionSessionActivationOwner.OnHostWorldSpawned. Diverting
    /// completions away from those on the strength of the role would leave
    /// nothing armed and the host in HostLoading for good, which is the exact
    /// stall this project has already paid for twice. A mid-session reload is
    /// the same role doing the same thing to the same kind of bytes; what
    /// differs is what the process owes afterwards, and that is what this says.
    ///
    /// Two arming sites read it, and both are one-shot-per-process facts about
    /// a session's first world:
    ///
    /// - NativeWorldLifecycleAdapter.GameOnSpawnPostfix arms
    ///   NativePreGenerationNativeTickFactsSource, whose Arm requires the
    ///   Unarmed state and whose first non-zero-delta frame seals and calls
    ///   NativeCanonicalSimulationStatePort.SeedCompletedPlan -- which throws
    ///   whenever a plan already exists, and mid-session one always does. The
    ///   throw escapes through Commit, which latches Terminal on the way out.
    /// - BootstrapWorldLifecycleEventSink.Advance captures the fresh-host
    ///   random state for a genesis nobody will claim mid-session.
    /// </remarks>
    public enum NativeWorldLoadPurpose
    {
        Genesis = 1,
        JoinPoint = 2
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
        public NativeWorldLoadPurpose Purpose { get; }
        public SnapshotArtifactIdentity Artifact { get; }

        public NativeWorldLoadRequest(
            WorldLoadCapability capability,
            NativeWorldLoadKind kind,
            SnapshotArtifactIdentity artifact = null,
            NativeWorldLoadPurpose purpose = NativeWorldLoadPurpose.Genesis)
        {
            Capability = capability
                ?? throw new ArgumentNullException(nameof(capability));
            if (!Enum.IsDefined(typeof(NativeWorldLoadKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (!Enum.IsDefined(typeof(NativeWorldLoadPurpose), purpose))
                throw new ArgumentOutOfRangeException(nameof(purpose));
            if ((kind == NativeWorldLoadKind.SnapshotArtifact) != (artifact != null))
                throw new ArgumentException(
                    "Snapshot loads require exactly one artifact identity.", nameof(artifact));
            // A join point is by definition a round trip of one sealed save, so
            // there is no such thing as one over a generated world. Refused at
            // construction rather than discovered at the arming site.
            if (purpose == NativeWorldLoadPurpose.JoinPoint
                && kind != NativeWorldLoadKind.SnapshotArtifact)
                throw new ArgumentException(
                    "A join-point world load must load a snapshot artifact.",
                    nameof(purpose));
            ValidateCapability(capability, kind, artifact);
            Kind = kind;
            Purpose = purpose;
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
        public NativeWorldLoadPurpose Purpose => Request.Purpose;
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
