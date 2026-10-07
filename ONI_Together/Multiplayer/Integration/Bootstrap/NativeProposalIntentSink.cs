using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    internal sealed class NativeProposalIntentSink : IProductionNativeProposalSink
    {
        private readonly IIntentPort _intentPort;

        internal NativeProposalIntentSink(IIntentPort intentPort)
        {
            _intentPort = intentPort
                ?? throw new ArgumentNullException(nameof(intentPort));
        }

        public void Submit(
            IProposalRegistration registration,
            ProductionNativeProposal proposal)
        {
            if (registration == null)
                throw new ArgumentNullException(nameof(registration));
            if (proposal == null)
                throw new ArgumentNullException(nameof(proposal));
            if (!registration.Id.Equals(proposal.ProposalId))
                throw new InvalidOperationException(
                    "Native proposal id conflicts with its frozen registration.");
            IntentSubmissionOutcome outcome = _intentPort.Submit(new ClientIntent(
                proposal.ProposalId,
                proposal.CausalKey,
                proposal.Payload));
            if (outcome == null)
            {
                throw new InvalidOperationException(
                    "Native proposal received no submission outcome.");
            }
            if (!outcome.ProposalId.Equals(proposal.ProposalId)
                || !string.Equals(outcome.CausalKey, proposal.CausalKey,
                    StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Native proposal submission outcome names another request.");
            if (outcome.Disposition != IntentSubmissionDisposition.Queued)
            {
                // The intent route has not committed this action. A normal
                // refusal (or a reload/transport wait) must not escape the
                // Harmony boundary as a world execution failure.
                ProposalRefusalLedger.RecordLocalSubmission(outcome);
                return;
            }
            // Presentation records submission only; the authority may still
            // refuse a remote proposal. This never changes canonical payloads.
            Presentation.PlayerActionLabels.RecordSubmitted(proposal);
        }
    }
}
