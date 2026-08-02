using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public interface IReconnectClaimValidator
    {
        bool IsValid(ReconnectClaim claim);
    }

    public sealed class ReconnectReceipt
    {
        public LogicalPeerId Peer { get; }
        public ConnectionBinding Binding { get; }

        internal ReconnectReceipt(
            LogicalPeerId peer,
            ConnectionBinding binding)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
        }
    }

    internal sealed class ReconnectTransaction
    {
        private readonly PeerReplayLedger _peerLedger;
        private readonly IReconnectClaimValidator _claimValidator;

        internal ReconnectTransaction(
            PeerReplayLedger peerLedger,
            IReconnectClaimValidator claimValidator)
        {
            _peerLedger = peerLedger ?? throw new ArgumentNullException(nameof(peerLedger));
            _claimValidator = claimValidator
                ?? throw new ArgumentNullException(nameof(claimValidator));
        }

        internal ReconnectReceipt Rotate(ReconnectClaim claim)
        {
            if (claim == null) throw new ArgumentNullException(nameof(claim));
            if (!_claimValidator.IsValid(claim))
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.BindingConflict,
                    "Reconnect claim is invalid.");
            PeerReplayState state = _peerLedger.Rotate(
                claim.Peer,
                claim.PreviousBinding,
                claim.ReplacementBinding);
            return new ReconnectReceipt(state.Peer, state.Binding);
        }
    }
}
