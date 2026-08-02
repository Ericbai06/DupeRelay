using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Client
{
    public sealed class ClientProposalIntentPort : IIntentPort
    {
        private readonly ClientIntentEnvelopeCodec _codec;
        private readonly IClientProposalTransportPort _transport;

        public ClientProposalIntentPort(
            ClientIntentEnvelopeCodec codec,
            IClientProposalTransportPort transport)
        {
            _codec = codec ?? throw new ArgumentNullException(nameof(codec));
            _transport = transport
                ?? throw new ArgumentNullException(nameof(transport));
        }

        public IntentSubmissionRole Role
            => IntentSubmissionRole.RemoteClientTransport;

        public IntentSubmissionOutcome Submit(ClientIntent intent)
        {
            if (intent == null)
                throw new ArgumentNullException(nameof(intent));
            ImmutablePayload canonicalEnvelopeBytes = _codec.Encode(
                ClientIntentEnvelope.FromIntent(intent));
            if (_transport.TrySend(canonicalEnvelopeBytes))
            {
                return new IntentSubmissionOutcome(
                    intent.ProposalId,
                    intent.CausalKey,
                    IntentSubmissionDisposition.Queued,
                    IntentSubmissionFailureCode.None,
                    "Canonical P13 client intent was queued for transport.");
            }
            return new IntentSubmissionOutcome(
                intent.ProposalId,
                intent.CausalKey,
                IntentSubmissionDisposition.Unavailable,
                IntentSubmissionFailureCode.TransportUnavailable,
                "Canonical P13 client proposal transport is unavailable.");
        }
    }
}
