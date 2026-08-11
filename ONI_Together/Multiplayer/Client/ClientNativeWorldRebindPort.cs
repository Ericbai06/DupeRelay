using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Persistence;

namespace ONI_Together.Multiplayer.Client
{
    /// <summary>
    /// Resumes the joiner's own world once its join has completed.
    /// </summary>
    /// <remarks>
    /// ONI pauses a world at the end of every spawn, and a joiner has no player
    /// pressing play: it reached Gameplay and then sat at the tick its snapshot
    /// was taken on while the host ran away from it, because a paused world
    /// never calls SimEveryTick and the client's simulation loop hangs off that.
    /// </remarks>
    public interface IClientLocalWorldResumePort
    {
        void ResumeAfterJoin();
    }

    public interface IClientNativeWorldRebindPort
    {
        void ValidateExistingWorld(ClientNativeWorldRebindRequest request);
    }

    public sealed class ClientNativeWorldRebindRequest
    {
        public ClientEpochBinding Binding { get; }
        public CanonicalSnapshot Snapshot { get; }
        public ClientAppliedCheckpoint Checkpoint { get; }

        public ClientNativeWorldRebindRequest(
            ClientEpochBinding binding,
            CanonicalSnapshot snapshot,
            ClientAppliedCheckpoint checkpoint)
        {
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            Checkpoint = checkpoint
                ?? throw new ArgumentNullException(nameof(checkpoint));
            if (!Binding.Matches(Snapshot.Manifest)
                || Binding.CanonicalGeneration
                    != Checkpoint.Identity.CanonicalGeneration
                || !string.Equals(
                    Binding.SnapshotId,
                    Checkpoint.Identity.SnapshotId,
                    StringComparison.Ordinal)
                || !ClientAppliedCheckpointIdentity.CommitmentsEqual(
                    Binding.SnapshotCommitment,
                    Checkpoint.Identity.SnapshotCommitment))
            {
                throw new ArgumentException(
                    "Existing-world rebind requires one exact epoch, snapshot, and checkpoint identity.");
            }
        }
    }
}
