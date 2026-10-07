using ONI_Together.Multiplayer.Common.Persistence;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public sealed partial class MultiplayerPersistentRoot
    {
        internal void PrepareRecoveryPresentation() => _roomChat?.BeginRecovery();

        internal bool TryReadRecoveryCheckpoint(out CanonicalSnapshot snapshot)
        {
            snapshot = null;
            if (!_sessionArtifacts.TryReadLatestTrustedCheckpoint(out var artifact)) return false;
            snapshot = artifact.Snapshot;
            return true;
        }

        internal CanonicalSnapshot[] ReadRecoveryCheckpoints()
        {
            var checkpoints = _sessionArtifacts.ReadTrustedCheckpoints();
            var snapshots = new CanonicalSnapshot[checkpoints.Count];
            for (int index = 0; index < snapshots.Length; index++)
                snapshots[index] = checkpoints[index].Snapshot;
            return snapshots;
        }

        internal void ResetRandomBindingForRecoveryGenesis() => _random.ResetSessionBinding();
    }
}
