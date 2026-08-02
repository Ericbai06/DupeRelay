using System;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class TrustedTransportIdentity
    {
        public ulong AuthenticatedSenderId { get; }
        public bool SenderIsHost { get; }
        public long ConnectionGeneration { get; }
        public long SessionEpoch { get; }

        public TrustedTransportIdentity(
            ulong authenticatedSenderId,
            bool senderIsHost,
            long connectionGeneration,
            long sessionEpoch)
        {
            if (authenticatedSenderId == 0)
                throw new ArgumentOutOfRangeException(nameof(authenticatedSenderId));
            if (connectionGeneration <= 0)
                throw new ArgumentOutOfRangeException(nameof(connectionGeneration));
            if (sessionEpoch < 0)
                throw new ArgumentOutOfRangeException(nameof(sessionEpoch));
            AuthenticatedSenderId = authenticatedSenderId;
            SenderIsHost = senderIsHost;
            ConnectionGeneration = connectionGeneration;
            SessionEpoch = sessionEpoch;
        }
    }

    public sealed class AuthorityPeerTarget
    {
        public ulong PeerId { get; }
        public long ConnectionGeneration { get; }

        public AuthorityPeerTarget(ulong peerId, long connectionGeneration)
        {
            if (peerId == 0)
                throw new ArgumentOutOfRangeException(nameof(peerId));
            if (connectionGeneration <= 0)
                throw new ArgumentOutOfRangeException(nameof(connectionGeneration));
            PeerId = peerId;
            ConnectionGeneration = connectionGeneration;
        }
    }

    public interface IAuthorityTransportPort
    {
        bool TrySend(AuthorityPeerTarget target, byte[] canonicalEnvelopeBytes);
    }

}
