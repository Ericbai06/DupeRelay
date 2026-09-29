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

        /// <summary>
        /// The native step's scalars as a separate state-hash contributor, so a
        /// mismatch names which half of native state moved.
        /// </summary>
        IReadOnlyStateHashContributor SimStepContributor { get; }

        /// <summary>
        /// Native state split to field granularity for desync attribution.
        /// </summary>
        System.Collections.Generic.IReadOnlyList<IReadOnlyStateHashContributor>
            SplitContributors { get; }

        /// <summary>
        /// Recorded on every seal but excluded from the determinism verdict.
        /// </summary>
        System.Collections.Generic.IReadOnlyList<IReadOnlyStateHashContributor>
            ObservationContributors { get; }

        NativeSimulationState CaptureNativeSimulationState();
        void ValidateNativeSimulationState(NativeSimulationState state);
        void RestoreNativeSimulationState(NativeSimulationState state);

        /// <summary>
        /// Releases a plan armed for a tick that a world load is about to make
        /// unreachable, and returns it so the caller can arm it again.
        /// </summary>
        /// <remarks>
        /// A restore refuses over an armed plan. On a joiner that never binds:
        /// nothing has armed before its first world load. On a host taking a
        /// join point it always binds, because the host retains one plan object
        /// and re-arms it after every native step, so a plan is armed between
        /// every pair of ticks -- including the one the reload happens in.
        /// That plan is armed against a Game the reload destroys, so carrying
        /// it across the swap is meaningless as well as fatal.
        ///
        /// Returning the plan rather than discarding it is the whole contract:
        /// with no plan armed, the host's tick loop skips every tick in
        /// silence, which is the failure shape this project has already paid
        /// for twice. Whoever abandons must arm again.
        ///
        /// Refuses, loudly, while a lease is executing. An abandon there would
        /// be a plan taken out from under a tick that is running on it, which
        /// is a different and more serious defect than the one this exists for.
        /// </remarks>
        CanonicalNativeStepPlan AbandonArmedPlanForWorldLoad();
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
                && PendingCommandsDigest.Equals(manifest.PendingCommandsDigest);

        // Deliberately not compared above: SemanticSealsDigest. It is one hash
        // over every contributor's seal, the world grid included, and the grid
        // moves during the frames a joiner waits for its bucket graph to
        // settle. The seals are verified contributor by contributor in
        // CanonicalPostNativeDeterministicRestorePort, which is both stricter
        // -- it names what moved -- and correct about which contributors the
        // restore is actually responsible for. Comparing the rolled-up hash
        // here as well only reintroduced the drift as an opaque failure.

        /// <summary>
        /// Names the digests that differ. "Deterministic state digests do not
        /// match" covers seven separate quantities and says which of them
        /// disagreed only by omission.
        /// </summary>
        public string DescribeMismatch(CanonicalSnapshotManifest manifest)
        {
            if (manifest == null) return "the manifest is absent.";
            var differences = new System.Collections.Generic.List<string>();
            if (!SchedulerStateDigest.Equals(manifest.SchedulerStateDigest))
                differences.Add("scheduler");
            if (!RandomStateDigest.Equals(manifest.RandomStateDigest))
                differences.Add("random");
            if (!EntityAllocatorStateDigest.Equals(
                    manifest.EntityAllocatorStateDigest))
                differences.Add("entity-allocator");
            if (!LifecycleStateDigest.Equals(manifest.LifecycleStateDigest))
                differences.Add("lifecycle");
            if (NativeSimulationStateSchemaVersion
                != manifest.NativeSimulationStateSchemaVersion)
                differences.Add("native-simulation-schema");
            if (!NativeSimulationStateDigest.Equals(
                    manifest.NativeSimulationStateDigest))
                differences.Add("native-simulation");
            if (!PendingCommandsDigest.Equals(manifest.PendingCommandsDigest))
                differences.Add("pending-commands");
            return differences.Count == 0
                ? "every compared digest matches."
                : "differing: " + string.Join(", ", differences) + ".";
        }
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
