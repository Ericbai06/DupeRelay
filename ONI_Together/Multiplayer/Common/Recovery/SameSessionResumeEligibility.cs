using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Recovery
{
    public enum SameSessionResumeRefusal
    {
        None,
        SimulationNotFrozen,
        PeerIdentityChanged,
        CarrierNotAuthenticated,
        CarrierNotFresh,
        CanonicalGenerationChanged,
        FrontierChanged,
        JournalPrefixChanged,
        StateHashChanged,
        IncompleteStateCoverage,
        JournalTailUnavailable,
        PendingCommandsChanged,
        UnresolvedLocalProposals
    }

    /// <summary>
    /// A prospective resume proof, assembled from local retained state and the
    /// newly authenticated carrier. This is not a wire claim or an activation
    /// receipt. Callers must establish authentication and journal validation
    /// independently; a remote peer cannot grant either by sending a boolean.
    /// </summary>
    public sealed class SameSessionResumeEvidence
    {
        public LogicalPeerId RetainedPeer { get; }
        public LogicalPeerId AuthenticatedPeer { get; }
        public ConnectionBinding RetiredConnection { get; }
        public ConnectionBinding FreshConnection { get; }
        public TickCompletionFrame RetainedFrontier { get; }
        public TickCompletionFrame AuthorityFrontier { get; }
        public bool SimulationFrozen { get; }
        public bool FreshCarrierAuthenticated { get; }
        public bool CompleteSimulationStateCovered { get; }
        public bool RetainedTailChainValidated { get; }
        public JournalPrefixCommitment RetainedTailBase { get; }
        public JournalPrefixCommitment RetainedTailHead { get; }
        public JournalPrefixCommitment AuthorityHead { get; }
        public ImmutableDigest RetainedPendingCommands { get; }
        public ImmutableDigest AuthorityPendingCommands { get; }
        public bool HasUnresolvedLocalProposals { get; }

        public SameSessionResumeEvidence(LogicalPeerId retainedPeer,
            LogicalPeerId authenticatedPeer, ConnectionBinding retiredConnection,
            ConnectionBinding freshConnection, TickCompletionFrame retainedFrontier,
            TickCompletionFrame authorityFrontier, bool simulationFrozen,
            bool freshCarrierAuthenticated, bool completeSimulationStateCovered,
            bool retainedTailChainValidated, JournalPrefixCommitment retainedTailBase,
            JournalPrefixCommitment retainedTailHead, JournalPrefixCommitment authorityHead,
            ImmutableDigest retainedPendingCommands, ImmutableDigest authorityPendingCommands,
            bool hasUnresolvedLocalProposals)
        {
            RetainedPeer = retainedPeer ?? throw new ArgumentNullException(nameof(retainedPeer));
            AuthenticatedPeer = authenticatedPeer ?? throw new ArgumentNullException(nameof(authenticatedPeer));
            RetiredConnection = retiredConnection ?? throw new ArgumentNullException(nameof(retiredConnection));
            FreshConnection = freshConnection ?? throw new ArgumentNullException(nameof(freshConnection));
            RetainedFrontier = retainedFrontier ?? throw new ArgumentNullException(nameof(retainedFrontier));
            AuthorityFrontier = authorityFrontier ?? throw new ArgumentNullException(nameof(authorityFrontier));
            SimulationFrozen = simulationFrozen;
            FreshCarrierAuthenticated = freshCarrierAuthenticated;
            CompleteSimulationStateCovered = completeSimulationStateCovered;
            RetainedTailChainValidated = retainedTailChainValidated;
            RetainedTailBase = retainedTailBase ?? throw new ArgumentNullException(nameof(retainedTailBase));
            RetainedTailHead = retainedTailHead ?? throw new ArgumentNullException(nameof(retainedTailHead));
            AuthorityHead = authorityHead ?? throw new ArgumentNullException(nameof(authorityHead));
            RetainedPendingCommands = retainedPendingCommands ?? throw new ArgumentNullException(nameof(retainedPendingCommands));
            AuthorityPendingCommands = authorityPendingCommands ?? throw new ArgumentNullException(nameof(authorityPendingCommands));
            HasUnresolvedLocalProposals = hasUnresolvedLocalProposals;
        }
    }

    /// <summary>
    /// Fail-closed eligibility for a future same-world resume handshake. None
    /// means the preconditions hold, not that Ready or activation may be skipped.
    /// Production currently has no complete behavior-state coverage proof, so
    /// it must not supply CompleteSimulationStateCovered=true from aggregate
    /// hash equality alone. This policy performs no world or transport mutation.
    /// </summary>
    public static class SameSessionResumeEligibility
    {
        public static SameSessionResumeRefusal Evaluate(SameSessionResumeEvidence evidence)
        {
            if (evidence == null) throw new ArgumentNullException(nameof(evidence));
            if (!evidence.SimulationFrozen) return SameSessionResumeRefusal.SimulationNotFrozen;
            if (!evidence.RetainedPeer.Equals(evidence.AuthenticatedPeer)
                || !StringComparer.Ordinal.Equals(evidence.RetiredConnection.AuthenticatedSenderId,
                    evidence.FreshConnection.AuthenticatedSenderId))
                return SameSessionResumeRefusal.PeerIdentityChanged;
            if (!evidence.FreshCarrierAuthenticated) return SameSessionResumeRefusal.CarrierNotAuthenticated;
            if (evidence.FreshConnection.ConnectionGeneration.Value <= evidence.RetiredConnection.ConnectionGeneration.Value
                || StringComparer.Ordinal.Equals(evidence.FreshConnection.BindingId, evidence.RetiredConnection.BindingId)
                || StringComparer.Ordinal.Equals(evidence.FreshConnection.ConnectionId, evidence.RetiredConnection.ConnectionId))
                return SameSessionResumeRefusal.CarrierNotFresh;
            var retained = evidence.RetainedFrontier;
            var authority = evidence.AuthorityFrontier;
            if (retained.CanonicalGeneration != authority.CanonicalGeneration)
                return SameSessionResumeRefusal.CanonicalGenerationChanged;
            if (retained.Tick != authority.Tick || retained.LastExecutedSequence != authority.LastExecutedSequence
                || retained.SchedulerVersion != authority.SchedulerVersion
                || retained.RandomAlgorithmVersion != authority.RandomAlgorithmVersion)
                return SameSessionResumeRefusal.FrontierChanged;
            if (!retained.RequiredJournalCommitment.Equals(authority.RequiredJournalCommitment))
                return SameSessionResumeRefusal.JournalPrefixChanged;
            if (!retained.StateHash.Equals(authority.StateHash)) return SameSessionResumeRefusal.StateHashChanged;
            if (!evidence.CompleteSimulationStateCovered) return SameSessionResumeRefusal.IncompleteStateCoverage;
            if (!evidence.RetainedTailChainValidated
                || !evidence.RetainedTailBase.Equals(retained.RequiredJournalCommitment)
                || !evidence.RetainedTailHead.Equals(evidence.AuthorityHead)
                || evidence.AuthorityHead.CanonicalGeneration != retained.CanonicalGeneration
                || evidence.AuthorityHead.FrameOrdinal < evidence.RetainedTailBase.FrameOrdinal
                || evidence.AuthorityHead.LastPublishedCommandSequence < evidence.RetainedTailBase.LastPublishedCommandSequence)
                return SameSessionResumeRefusal.JournalTailUnavailable;
            if (!evidence.RetainedPendingCommands.Equals(evidence.AuthorityPendingCommands))
                return SameSessionResumeRefusal.PendingCommandsChanged;
            if (evidence.HasUnresolvedLocalProposals) return SameSessionResumeRefusal.UnresolvedLocalProposals;
            return SameSessionResumeRefusal.None;
        }
    }
}
