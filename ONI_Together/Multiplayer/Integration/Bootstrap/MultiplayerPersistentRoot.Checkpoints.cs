using System;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Recovery;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public sealed partial class MultiplayerPersistentRoot
    {
        private const long RecoveryCheckpointIntervalTicks = 300;
        private CanonicalEpochGeneration? _periodicCheckpointGeneration;
        private long _lastPeriodicCheckpointTick;

        /// <summary>
        /// Called on the game thread from Update, after native tick leases have
        /// unwound. A failed save leaves the prior checkpoint and admission
        /// artifact intact and is retried after another checkpoint interval.
        /// </summary>
        private void CapturePeriodicHostCheckpoint()
        {
            if (SharedWorldReloadStatus.BlocksActions || SessionRecovery.IsHoldingWorld
                || !_roles.TryGet(out MultiplayerRuntimeRole role)
                || role != MultiplayerRuntimeRole.Host)
                return;
            HostAuthorityCoordinator coordinator = _planes.Host.ReadCoordinator();
            if (coordinator == null
                || !_sessionArtifacts.TryReadPublished(out SealedCanonicalArtifact published))
                return;
            CanonicalEpochGeneration generation = published.PrefixAnchor.CanonicalGeneration;
            if (_periodicCheckpointGeneration != generation)
            {
                _periodicCheckpointGeneration = generation;
                _lastPeriodicCheckpointTick = published.PrefixAnchor.CutTick;
            }
            HostSnapshotRefreshPoint point = coordinator.ReadRecoveryCheckpointPoint(
                _lastPeriodicCheckpointTick + RecoveryCheckpointIntervalTicks);
            if (point == null) return;
            _lastPeriodicCheckpointTick = point.PrefixAnchor.CutTick;
            try
            {
                var request = new CanonicalSnapshotCaptureRequest(
                    "recovery-" + generation.Value + "-" + point.PrefixAnchor.CutTick,
                    published.Manifest.GameBuildId, point.PrefixAnchor,
                    published.Manifest.ProposalRegistryFingerprint,
                    published.Manifest.RegistryFingerprint);
                CanonicalSnapshotCaptureSections sections = _snapshotCapture.Capture(request);
                if (sections == null) return;
                CanonicalSnapshot snapshot = CanonicalSnapshot.Create(request, sections);
                HostSnapshotRefreshPoint after = coordinator.ReadRecoveryCheckpointPoint(
                    point.PrefixAnchor.CutTick);
                if (after == null
                    || after.PrefixAnchor.CutTick != point.PrefixAnchor.CutTick
                    || !after.PrefixAnchor.PrefixCommitment.Equals(point.PrefixAnchor.PrefixCommitment)
                    || !after.StateHash.Equals(point.StateHash))
                    throw new InvalidOperationException("The host moved beyond the verified checkpoint boundary during capture.");
                _sessionArtifacts.RetainRecoveryCheckpoint(snapshot,
                    _sessionArtifacts.NextSnapshotGeneration);
                ProductionLog.Log("[checkpoint] retained full host checkpoint at completed sealed tick "
                    + point.PrefixAnchor.CutTick + "; admission artifact remains current.");
            }
            catch (Exception error)
            {
                ProductionLog.LogWarning("[checkpoint] capture failed; keeping the previous trusted checkpoint: "
                    + error.Message);
            }
        }
    }
}
