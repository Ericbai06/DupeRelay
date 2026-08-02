using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Client
{
    public interface IClientCommandPlane
    {
        bool TryReceiveAuthorityEnvelope(
            CanonicalAuthorityEnvelope envelope,
            ImmutablePayload exactEnvelopeBytes,
            AuthorityReceiveBinding binding);
        bool TryReceiveReadyCommitted(
            AuthorityReceiveBinding binding,
            ImmutablePayload canonicalMessageBytes);
        ClientStepResult PrepareReady();
        void EnterTerminal(string detail);
    }
}
