using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    /// <summary>
    /// The read-only query surface the agent-control CLI exposes as
    /// <c>query replay</c>.
    /// </summary>
    /// <remarks>
    /// It answered <c>runtime_unavailable</c> for the whole life of the project
    /// because nothing implemented the port and nothing installed one. That left
    /// the two numbers a join argues about -- where each side's applied receipt
    /// sits, and where the host's journal head sits -- readable only by grepping
    /// Player.log for prose. They are the same numbers the Ready proof compares,
    /// so a join that stalls is diagnosed by reading them off both machines.
    /// </remarks>
    public sealed partial class MultiplayerPersistentRoot : IReadOnlyQueryPort
    {
        public SessionStatus GetSessionStatus()
        {
            ONI_Together.Multiplayer.Client.ClientRuntimeStatus client =
                _planes.ClientStatus.ReadStatus();
            CanonicalEpochGeneration? generation = client?.CanonicalGeneration;
            return generation.HasValue
                ? new SessionStatus(
                    ReadOnlyQueryAvailability.Available,
                    generation,
                    client.ConnectionGeneration,
                    "client generation is bound.")
                : new SessionStatus(
                    ReadOnlyQueryAvailability.Unavailable,
                    null,
                    null,
                    "no client generation is bound.");
        }

        public ReplayStatus GetReplayStatus()
        {
            AppliedSimulationReceipt receipt = ReadAppliedReceiptForQuery(
                out string detail);
            return receipt == null
                ? new ReplayStatus(
                    ReadOnlyQueryAvailability.Unavailable,
                    null, 0, 0, null, detail)
                : new ReplayStatus(
                    ReadOnlyQueryAvailability.Available,
                    receipt.CanonicalGeneration,
                    receipt.CompletedTick,
                    receipt.LastExecutedSequence,
                    receipt.StateHash,
                    detail);
        }

        public CandidateStatus GetCandidateStatus(LogicalPeerId candidate)
            => new CandidateStatus(
                ReadOnlyQueryAvailability.Unavailable,
                candidate,
                null,
                "candidate status is not projected by this runtime.");

        /// <summary>
        /// Whichever side this process is playing, plus the host's journal head
        /// when it has one -- the receipt alone cannot show the one-frame gap
        /// between an anchor and a head that a stalled join turns on.
        /// </summary>
        private AppliedSimulationReceipt ReadAppliedReceiptForQuery(
            out string detail)
        {
            detail = string.Empty;
            if (_roles.TryGet(out MultiplayerRuntimeRole role))
            {
                if (role == MultiplayerRuntimeRole.Host)
                {
                    Host.HostAuthorityCoordinator host = _planes.Host.ReadCoordinator();
                    if (host == null)
                    {
                        detail = "the host authority is not bound.";
                        return null;
                    }
                    AppliedSimulationReceipt hostReceipt = host.ReadAppliedReceipt();
                    JournalPrefixCommitment head = host.ReadJournalHead();
                    detail = "role=host"
                        + " required=" + Describe(
                            hostReceipt?.RequiredJournalCommitment)
                        + " head=" + Describe(head);
                    return hostReceipt;
                }
                AppliedSimulationReceipt clientReceipt =
                    _planes.ClientStatus.ReadAppliedReceipt();
                if (clientReceipt == null)
                {
                    detail = "the client session is not bound.";
                    return null;
                }
                detail = "role=client"
                    + " required=" + Describe(clientReceipt.RequiredJournalCommitment)
                    + " received=" + Describe(_planes.ClientStatus.ReadReceivedCommitment());
                return clientReceipt;
            }
            detail = "no multiplayer role is bound.";
            return null;
        }

        private static string Describe(JournalPrefixCommitment commitment)
            => commitment == null
                ? "<none>"
                : "gen" + commitment.CanonicalGeneration.Value
                    + "/frame" + commitment.FrameOrdinal
                    + "/seq" + commitment.LastPublishedCommandSequence;
    }
}
