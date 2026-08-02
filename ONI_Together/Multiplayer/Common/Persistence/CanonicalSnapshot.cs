using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Persistence
{
    public sealed class CommandPrefixAnchor : IEquatable<CommandPrefixAnchor>
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long CutTick { get; }
        public long CutSequence { get; }
        public long MarkerOrdinal { get; }
        public JournalPrefixCommitment PrefixCommitment { get; }

        public CommandPrefixAnchor(
            CanonicalEpochGeneration canonicalGeneration,
            long cutTick,
            long cutSequence,
            long markerOrdinal,
            JournalPrefixCommitment prefixCommitment)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (cutTick < 0) throw new ArgumentOutOfRangeException(nameof(cutTick));
            if (cutSequence <= 0) throw new ArgumentOutOfRangeException(nameof(cutSequence));
            if (markerOrdinal <= 0) throw new ArgumentOutOfRangeException(nameof(markerOrdinal));
            if (prefixCommitment == null
                || prefixCommitment.CanonicalGeneration != canonicalGeneration
                || prefixCommitment.FrameOrdinal != markerOrdinal
                || prefixCommitment.LastPublishedCommandSequence != cutSequence)
                throw new ArgumentException(
                    "Prefix commitment must identify the exact P13 cut marker.",
                    nameof(prefixCommitment));
            CanonicalGeneration = canonicalGeneration;
            CutTick = cutTick;
            CutSequence = cutSequence;
            MarkerOrdinal = markerOrdinal;
            PrefixCommitment = prefixCommitment;
        }

        public bool Equals(CommandPrefixAnchor other)
            => other != null
                && CanonicalGeneration == other.CanonicalGeneration
                && CutTick == other.CutTick
                && CutSequence == other.CutSequence
                && MarkerOrdinal == other.MarkerOrdinal
                && PrefixCommitment.Equals(other.PrefixCommitment);
        public override bool Equals(object obj) => Equals(obj as CommandPrefixAnchor);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = CanonicalGeneration.GetHashCode();
                hash = hash * 397 ^ CutTick.GetHashCode();
                hash = hash * 397 ^ CutSequence.GetHashCode();
                hash = hash * 397 ^ MarkerOrdinal.GetHashCode();
                return hash * 397 ^ PrefixCommitment.GetHashCode();
            }
        }
    }

    public sealed class CanonicalDeterministicSnapshotState
    {
        public ImmutablePayload SchedulerState { get; }
        public ImmutablePayload RandomState { get; }
        public ImmutablePayload EntityAllocatorState { get; }
        public ImmutablePayload LifecycleState { get; }
        public NativeSimulationState NativeSimulationState { get; }
        public ImmutablePayload SemanticSeals { get; }
        public ImmutablePayload PendingCommands { get; }

        public CanonicalDeterministicSnapshotState(
            ImmutablePayload schedulerState,
            ImmutablePayload randomState,
            ImmutablePayload entityAllocatorState,
            ImmutablePayload lifecycleState,
            NativeSimulationState nativeSimulationState,
            ImmutablePayload semanticSeals,
            ImmutablePayload pendingCommands)
        {
            SchedulerState = CopyRequired(schedulerState, nameof(schedulerState));
            RandomState = CopyRequired(randomState, nameof(randomState));
            EntityAllocatorState = CopyRequired(entityAllocatorState, nameof(entityAllocatorState));
            LifecycleState = CopyRequired(lifecycleState, nameof(lifecycleState));
            NativeSimulationState = nativeSimulationState
                ?? throw new ArgumentNullException(nameof(nativeSimulationState));
            SemanticSeals = CopyRequired(semanticSeals, nameof(semanticSeals));
            PendingCommands = CopyRequired(pendingCommands, nameof(pendingCommands));
        }

        private static ImmutablePayload CopyRequired(
            ImmutablePayload payload,
            string parameterName)
        {
            if (payload == null || payload.Length == 0)
                throw new ArgumentException(
                    "Every deterministic snapshot state section is required.",
                    parameterName);
            return new ImmutablePayload(payload.ToArray());
        }
    }

    public sealed class NativeSimulationState
    {
        public int SchemaVersion { get; }
        public ImmutablePayload Payload { get; }

        public NativeSimulationState(int schemaVersion, ImmutablePayload payload)
        {
            if (schemaVersion <= 0)
                throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (payload == null || payload.Length == 0)
                throw new ArgumentException(
                    "Native simulation snapshot payload is required.",
                    nameof(payload));
            SchemaVersion = schemaVersion;
            Payload = new ImmutablePayload(payload.ToArray());
        }
    }

    public sealed class CanonicalSnapshotCaptureRequest
    {
        public string SnapshotId { get; }
        public string GameBuildId { get; }
        public CommandPrefixAnchor PrefixAnchor { get; }
        public ProposalRegistryFingerprint ProposalRegistryFingerprint { get; }
        public SyncRegistryFingerprint RegistryFingerprint { get; }

        public CanonicalSnapshotCaptureRequest(
            string snapshotId,
            string gameBuildId,
            CommandPrefixAnchor prefixAnchor,
            ProposalRegistryFingerprint proposalRegistryFingerprint,
            SyncRegistryFingerprint registryFingerprint)
        {
            SnapshotId = RequireIdentity(snapshotId, nameof(snapshotId));
            GameBuildId = RequireIdentity(gameBuildId, nameof(gameBuildId));
            PrefixAnchor = prefixAnchor ?? throw new ArgumentNullException(nameof(prefixAnchor));
            ProposalRegistryFingerprint = proposalRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(proposalRegistryFingerprint));
            RegistryFingerprint = registryFingerprint
                ?? throw new ArgumentNullException(nameof(registryFingerprint));
        }

        internal static string RequireIdentity(string value, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 256)
                throw new ArgumentException("A canonical snapshot identity is required.", parameterName);
            return value;
        }
    }

    public sealed class CanonicalSnapshotCaptureSections
    {
        public ImmutablePayload NativeSaveArtifact { get; }
        public CanonicalDeterministicSnapshotState DeterministicState { get; }

        public CanonicalSnapshotCaptureSections(
            ImmutablePayload nativeSaveArtifact,
            CanonicalDeterministicSnapshotState deterministicState)
        {
            if (nativeSaveArtifact == null || nativeSaveArtifact.Length == 0)
                throw new ArgumentException("Native save artifact is required.", nameof(nativeSaveArtifact));
            NativeSaveArtifact = new ImmutablePayload(nativeSaveArtifact.ToArray());
            DeterministicState = deterministicState
                ?? throw new ArgumentNullException(nameof(deterministicState));
        }
    }

    public interface ICanonicalSnapshotCaptureSource
    {
        CanonicalSnapshotCaptureSections Capture(
            CanonicalSnapshotCaptureRequest request);
    }

    public sealed class CanonicalSnapshotManifest
    {
        public string SnapshotId { get; }
        public int ProtocolVersion { get; }
        public string GameBuildId { get; }
        public ImmutableDigest NativeSaveDigest { get; }
        public CommandPrefixAnchor PrefixAnchor { get; }
        public ProposalRegistryFingerprint ProposalRegistryFingerprint { get; }
        public SyncRegistryFingerprint RegistryFingerprint { get; }
        public ImmutableDigest SchedulerStateDigest { get; }
        public ImmutableDigest RandomStateDigest { get; }
        public ImmutableDigest EntityAllocatorStateDigest { get; }
        public ImmutableDigest LifecycleStateDigest { get; }
        public int NativeSimulationStateSchemaVersion { get; }
        public ImmutableDigest NativeSimulationStateDigest { get; }
        public ImmutableDigest SemanticSealsDigest { get; }
        public ImmutableDigest PendingCommandsDigest { get; }

        public CanonicalSnapshotManifest(
            string snapshotId,
            int protocolVersion,
            string gameBuildId,
            ImmutableDigest nativeSaveDigest,
            CommandPrefixAnchor prefixAnchor,
            ProposalRegistryFingerprint proposalRegistryFingerprint,
            SyncRegistryFingerprint registryFingerprint,
            ImmutableDigest schedulerStateDigest,
            ImmutableDigest randomStateDigest,
            ImmutableDigest entityAllocatorStateDigest,
            ImmutableDigest lifecycleStateDigest,
            int nativeSimulationStateSchemaVersion,
            ImmutableDigest nativeSimulationStateDigest,
            ImmutableDigest semanticSealsDigest,
            ImmutableDigest pendingCommandsDigest)
        {
            SnapshotId = CanonicalSnapshotCaptureRequest.RequireIdentity(snapshotId, nameof(snapshotId));
            if (protocolVersion != ProtocolCompatibility.Current)
                throw new ArgumentOutOfRangeException(
                    nameof(protocolVersion), "Snapshot manifest requires Protocol 13.");
            ProtocolVersion = protocolVersion;
            GameBuildId = CanonicalSnapshotCaptureRequest.RequireIdentity(gameBuildId, nameof(gameBuildId));
            NativeSaveDigest = nativeSaveDigest ?? throw new ArgumentNullException(nameof(nativeSaveDigest));
            PrefixAnchor = prefixAnchor ?? throw new ArgumentNullException(nameof(prefixAnchor));
            ProposalRegistryFingerprint = proposalRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(proposalRegistryFingerprint));
            RegistryFingerprint = registryFingerprint ?? throw new ArgumentNullException(nameof(registryFingerprint));
            SchedulerStateDigest = schedulerStateDigest ?? throw new ArgumentNullException(nameof(schedulerStateDigest));
            RandomStateDigest = randomStateDigest ?? throw new ArgumentNullException(nameof(randomStateDigest));
            EntityAllocatorStateDigest = entityAllocatorStateDigest ?? throw new ArgumentNullException(nameof(entityAllocatorStateDigest));
            LifecycleStateDigest = lifecycleStateDigest ?? throw new ArgumentNullException(nameof(lifecycleStateDigest));
            if (nativeSimulationStateSchemaVersion <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(nativeSimulationStateSchemaVersion));
            NativeSimulationStateSchemaVersion = nativeSimulationStateSchemaVersion;
            NativeSimulationStateDigest = nativeSimulationStateDigest
                ?? throw new ArgumentNullException(nameof(nativeSimulationStateDigest));
            SemanticSealsDigest = semanticSealsDigest ?? throw new ArgumentNullException(nameof(semanticSealsDigest));
            PendingCommandsDigest = pendingCommandsDigest ?? throw new ArgumentNullException(nameof(pendingCommandsDigest));
        }

    }

    public sealed class CanonicalSnapshot
    {
        public CanonicalSnapshotManifest Manifest { get; }
        public ImmutablePayload NativeSaveArtifact { get; }
        public CanonicalDeterministicSnapshotState DeterministicState { get; }

        public CanonicalSnapshot(
            CanonicalSnapshotManifest manifest,
            ImmutablePayload nativeSaveArtifact,
            CanonicalDeterministicSnapshotState deterministicState)
        {
            Manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
            if (nativeSaveArtifact == null || nativeSaveArtifact.Length == 0)
                throw new ArgumentException("Native save artifact is required.", nameof(nativeSaveArtifact));
            DeterministicState = deterministicState
                ?? throw new ArgumentNullException(nameof(deterministicState));
            if (!manifest.NativeSaveDigest.Equals(nativeSaveArtifact.Digest)
                || !manifest.SchedulerStateDigest.Equals(deterministicState.SchedulerState.Digest)
                || !manifest.RandomStateDigest.Equals(deterministicState.RandomState.Digest)
                || !manifest.EntityAllocatorStateDigest.Equals(deterministicState.EntityAllocatorState.Digest)
                || !manifest.LifecycleStateDigest.Equals(deterministicState.LifecycleState.Digest)
                || manifest.NativeSimulationStateSchemaVersion
                    != deterministicState.NativeSimulationState.SchemaVersion
                || !manifest.NativeSimulationStateDigest.Equals(
                    deterministicState.NativeSimulationState.Payload.Digest)
                || !manifest.SemanticSealsDigest.Equals(deterministicState.SemanticSeals.Digest)
                || !manifest.PendingCommandsDigest.Equals(deterministicState.PendingCommands.Digest))
                throw new ArgumentException(
                    "Snapshot bytes do not match their P13 manifest digests.");
            NativeSaveArtifact = new ImmutablePayload(nativeSaveArtifact.ToArray());
        }

        public static CanonicalSnapshot Create(
            CanonicalSnapshotCaptureRequest request,
            CanonicalSnapshotCaptureSections sections)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (sections == null) throw new ArgumentNullException(nameof(sections));
            ImmutablePayload nativeSaveArtifact = sections.NativeSaveArtifact;
            CanonicalDeterministicSnapshotState deterministicState = sections.DeterministicState;
            var manifest = new CanonicalSnapshotManifest(
                request.SnapshotId, ProtocolCompatibility.Current, request.GameBuildId,
                nativeSaveArtifact.Digest, request.PrefixAnchor,
                request.ProposalRegistryFingerprint, request.RegistryFingerprint,
                deterministicState.SchedulerState.Digest,
                deterministicState.RandomState.Digest,
                deterministicState.EntityAllocatorState.Digest,
                deterministicState.LifecycleState.Digest,
                deterministicState.NativeSimulationState.SchemaVersion,
                deterministicState.NativeSimulationState.Payload.Digest,
                deterministicState.SemanticSeals.Digest,
                deterministicState.PendingCommands.Digest);
            return new CanonicalSnapshot(manifest, nativeSaveArtifact, deterministicState);
        }
    }
}
