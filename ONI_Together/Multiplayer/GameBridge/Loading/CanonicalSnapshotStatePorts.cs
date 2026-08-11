using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Loading
{
    public interface ISemanticSnapshotSealSource
    {
        ImmutablePayload CaptureSemanticSeals();
    }

    public interface IReadOnlyWorldSnapshotStatePort :
        IReadOnlyStateHashContributor
    {
        ImmutableDigest GridDigest { get; }
    }

    public interface IPendingCommandSnapshotPort
    {
        ImmutablePayload CapturePendingCommands();
        void ValidatePendingCommands(ImmutablePayload payload);
        void RestorePendingCommands(ImmutablePayload payload);
    }

    public interface ICanonicalNativeSimulationSnapshotPort :
        IReadOnlyStateHashContributor
    {
        /// <summary>
        /// False on a joiner that has not executed a native step yet. Capturing
        /// native state requires a completed step plan, and a world that has
        /// never stepped has none -- so it also has no native state worth
        /// rolling back to.
        /// </summary>
        bool HasCompletedNativeStepPlan { get; }
        NativeSimulationState CaptureNativeSimulationState();
        void ValidateNativeSimulationState(NativeSimulationState state);
        void RestoreNativeSimulationState(NativeSimulationState state);
    }

    public interface ICanonicalDeterministicStatePort
    {
        CanonicalDeterministicSnapshotState Capture();
        void Restore(CanonicalDeterministicSnapshotState state);
        CanonicalSnapshotStateObservation Observe();
    }

    public interface ICanonicalNativeSaveObservationSource
    {
        ImmutableDigest ObserveNativeSaveDigest();
    }

    public sealed class CanonicalSnapshotStateObservation
    {
        public ImmutableDigest SchedulerStateDigest { get; }
        public ImmutableDigest RandomStateDigest { get; }
        public ImmutableDigest EntityAllocatorStateDigest { get; }
        public ImmutableDigest LifecycleStateDigest { get; }
        public int NativeSimulationStateSchemaVersion { get; }
        public ImmutableDigest NativeSimulationStateDigest { get; }
        public ImmutableDigest SemanticSealsDigest { get; }
        public ImmutableDigest PendingCommandsDigest { get; }

        public CanonicalSnapshotStateObservation(
            CanonicalDeterministicSnapshotState state)
        {
            if (state == null)
                throw new ArgumentNullException(nameof(state));
            SchedulerStateDigest = state.SchedulerState.Digest;
            RandomStateDigest = state.RandomState.Digest;
            EntityAllocatorStateDigest = state.EntityAllocatorState.Digest;
            LifecycleStateDigest = state.LifecycleState.Digest;
            NativeSimulationStateSchemaVersion =
                state.NativeSimulationState.SchemaVersion;
            NativeSimulationStateDigest = state.NativeSimulationState.Payload.Digest;
            SemanticSealsDigest = state.SemanticSeals.Digest;
            PendingCommandsDigest = state.PendingCommands.Digest;
        }

        public bool Matches(CanonicalSnapshotManifest manifest)
            => manifest != null
                && SchedulerStateDigest.Equals(manifest.SchedulerStateDigest)
                && RandomStateDigest.Equals(manifest.RandomStateDigest)
                && EntityAllocatorStateDigest.Equals(
                    manifest.EntityAllocatorStateDigest)
                && LifecycleStateDigest.Equals(manifest.LifecycleStateDigest)
                && NativeSimulationStateSchemaVersion
                    == manifest.NativeSimulationStateSchemaVersion
                && NativeSimulationStateDigest.Equals(
                    manifest.NativeSimulationStateDigest)
                && SemanticSealsDigest.Equals(manifest.SemanticSealsDigest)
                && PendingCommandsDigest.Equals(manifest.PendingCommandsDigest);
    }

    public sealed class CanonicalSnapshotCaptureSource
        : ICanonicalSnapshotCaptureSource
    {
        private readonly ISnapshotArtifactPort _artifacts;
        private readonly ICanonicalDeterministicStatePort _state;

        public CanonicalSnapshotCaptureSource(
            ISnapshotArtifactPort artifacts,
            ICanonicalDeterministicStatePort state)
        {
            _artifacts = artifacts ?? throw new ArgumentNullException(nameof(artifacts));
            _state = state ?? throw new ArgumentNullException(nameof(state));
        }

        public CanonicalSnapshotCaptureSections Capture(
            CanonicalSnapshotCaptureRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            SnapshotArtifact artifact = _artifacts.Capture(
                new SnapshotCaptureRequest(
                    request.SnapshotId,
                    request.PrefixAnchor.CanonicalGeneration));
            if (artifact == null
                || artifact.Identity.ArtifactId != request.SnapshotId
                || !artifact.Identity.CanonicalGeneration.Equals(
                    request.PrefixAnchor.CanonicalGeneration))
            {
                throw new InvalidOperationException(
                    "Snapshot artifact source returned a different capture identity.");
            }
            CanonicalDeterministicSnapshotState state = _state.Capture();
            return new CanonicalSnapshotCaptureSections(
                new ImmutablePayload(artifact.ToArray()), state);
        }
    }
}
