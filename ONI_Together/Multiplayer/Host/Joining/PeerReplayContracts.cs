using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public sealed class PeerReplayState
    {
        public LogicalPeerId Peer { get; }
        public ConnectionBinding Binding { get; }
        public TailAcceptedCursor TailAccepted { get; }
        public AppliedSimulationReceipt Applied { get; }

        public PeerReplayState(
            ConnectionBinding binding,
            TailAcceptedCursor tailAccepted,
            AppliedSimulationReceipt applied)
        {
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            TailAccepted = tailAccepted ?? throw new ArgumentNullException(nameof(tailAccepted));
            Applied = applied ?? throw new ArgumentNullException(nameof(applied));
            Peer = tailAccepted.Peer;
            if (!Peer.Equals(applied.Peer)
                || tailAccepted.Commitment.CanonicalGeneration != applied.CanonicalGeneration
                || applied.RequiredJournalCommitment.FrameOrdinal > tailAccepted.Commitment.FrameOrdinal)
                throw new ArgumentException("Replay state identities or cursor bounds conflict.");
        }
    }
}
