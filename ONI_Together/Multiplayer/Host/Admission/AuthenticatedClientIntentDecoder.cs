using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Host.Admission
{
    public sealed class AuthenticatedClientIntentDecoder
    {
        private readonly ClientIntentEnvelopeCodec _codec;

        public AuthenticatedClientIntentDecoder(ClientIntentEnvelopeCodec codec)
        {
            _codec = codec ?? throw new ArgumentNullException(nameof(codec));
        }

        public bool TryDecode(
            TrustedProposalIdentity authenticatedIdentity,
            byte[] canonicalEnvelope,
            out TrustedProposalIngress ingress,
            out CommandRejection rejection)
        {
            ingress = null;
            if (authenticatedIdentity == null)
                throw new ArgumentNullException(nameof(authenticatedIdentity));
            if (!_codec.TryDecode(
                    new ImmutablePayload(canonicalEnvelope),
                    out ClientIntentEnvelope envelope,
                    out string failure))
            {
                rejection = new CommandRejection(CommandRejectionCode.InvalidPayload,
                    string.IsNullOrWhiteSpace(failure)
                        ? "Canonical client intent envelope was rejected."
                        : failure);
                return false;
            }
            ingress = new TrustedProposalIngress(authenticatedIdentity, envelope.ToIntent());
            rejection = null;
            return true;
        }
    }
}
