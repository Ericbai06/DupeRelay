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

        bool TryReceiveReadyPrepared(
            ONI_Together.Multiplayer.Client.Syncing.AuthorityReceiveBinding binding,
            ONI_Together.Multiplayer.Common.Control.ReadyPreparedMessage message);
        void EnterTerminal(string detail);
    }
}
