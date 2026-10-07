using System;
using ONI_Together.Multiplayer.Common.Control;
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
            if (outcome == null
                || outcome.Disposition != IntentSubmissionDisposition.Queued)
            {
                throw new InvalidOperationException(
                    "Native proposal did not enter the canonical intent route: "
                    + (outcome?.Detail ?? "no submission outcome"));
            }
            // Presentation records submission only; the authority may still
            // refuse a remote proposal. This never changes canonical payloads.
            Presentation.PlayerActionLabels.RecordSubmitted(proposal);
        }
    }
}
