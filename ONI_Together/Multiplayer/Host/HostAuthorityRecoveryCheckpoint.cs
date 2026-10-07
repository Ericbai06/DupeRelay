using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Host
{
    public sealed partial class HostAuthorityCoordinator
    {
        /// <summary>
        /// Returns a host-verified completed boundary for a recovery capture.
        /// This certifies host execution; it does not claim remote agreement.
        /// </summary>
        internal HostSnapshotRefreshPoint ReadRecoveryCheckpointPoint(long minimumTick)
        {
            lock (_gate.SyncRoot)
            {
                AppliedSimulationReceipt receipt = _hostAppliedReceipt;
                if (_terminal || _terminalFence.IsTripped || !_cut.IsLive
                    || _activeTick != null || _activeTickHandle != null
                    || _leases.JoiningPeers.Count != 0
                    || receipt == null || receipt.CompletedTick < minimumTick
                    || !StateHashCadence.ShouldSeal(receipt.CompletedTick)
                    || receipt.StateHash.Equals(StateHashCadence.Unsealed))
                    return null;
                JournalPrefixCommitment required = receipt.RequiredJournalCommitment;
                // An admission can publish future commands between completion
                // and Update. Their planned lifecycle effects must not enter a
                // checkpoint whose new generation intentionally omits that tail.
                if (required.LastPublishedCommandSequence != receipt.LastExecutedSequence
                    || _scheduler.CapturePendingCommands().Count != 0
                    || _journal.Head.LastCommandSequence != receipt.LastExecutedSequence)
                    return null;
                return new HostSnapshotRefreshPoint(
                    new CommandPrefixAnchor(receipt.CanonicalGeneration,
                        receipt.CompletedTick, receipt.LastExecutedSequence,
                        required.FrameOrdinal, required), receipt.StateHash);
            }
        }
    }
}
