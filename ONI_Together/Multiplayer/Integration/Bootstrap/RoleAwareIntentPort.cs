using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    internal sealed class RoleAwareIntentPort : IIntentPort
    {
        private readonly RuntimeRoleSlot _roles;
        private readonly ILocalProposalIdentitySource _identity;
        private readonly WorldLoadDispatchGate _dispatch;
        private readonly ClientProposalIntentPort _client;

        internal RoleAwareIntentPort(
            RuntimeRoleSlot roles,
            ILocalProposalIdentitySource identity,
            WorldLoadDispatchGate dispatch,
            ClientIntentEnvelopeCodec codec,
            IClientProposalTransportPort transport)
        {
            _roles = roles ?? throw new ArgumentNullException(nameof(roles));
            _identity = identity ?? throw new ArgumentNullException(nameof(identity));
            _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));
            _client = new ClientProposalIntentPort(
                codec ?? throw new ArgumentNullException(nameof(codec)),
                transport ?? throw new ArgumentNullException(nameof(transport)));
        }

        public IntentSubmissionRole Role
        {
            get
            {
                if (!_roles.TryGet(out MultiplayerRuntimeRole role))
                    throw new InvalidOperationException("No authenticated multiplayer session role is bound.");
                return role == MultiplayerRuntimeRole.Host
                    ? IntentSubmissionRole.HostAuthorityLocal
                    : IntentSubmissionRole.RemoteClientTransport;
            }
        }

        public IntentSubmissionOutcome Submit(ClientIntent intent)
        {
            if (intent == null) throw new ArgumentNullException(nameof(intent));
            // Nothing local may be proposed while this peer's world is gone.
            // A canonical join point swaps the scene under every peer at once,
            // and an intent raised from a tool against the world that is being
            // destroyed names cells and entities that will not exist on the
            // other side of the swap. This is our half of RWMT's reloading
            // flag; the ambience and tool-quiesce prefixes are the other half.
            //
            // The reload window and not CanonicalSessionWindow: the session
            // window is open for the whole session, and gating on something
            // that is true during a world load is the shape that has stalled
            // this project's host before.
            if (Runtime.SharedWorldReloadStatus.BlocksActions
                || Runtime.SessionRecovery.IsHoldingWorld
                || GameBridge.Native.NativeWorldReloadWindow.IsOpen)
            {
                return new IntentSubmissionOutcome(
                    intent.ProposalId,
                    intent.CausalKey,
                    IntentSubmissionDisposition.Unavailable,
                    IntentSubmissionFailureCode.TransportUnavailable,
                    "World synchronization is recovering; try this action after recovery completes.");
            }
            if (!_roles.TryGet(out MultiplayerRuntimeRole role))
                throw new InvalidOperationException("No authenticated multiplayer session role is bound.");
            if (role == MultiplayerRuntimeRole.Client)
            {
                return _client.Submit(intent);
            }
            TrustedProposalIdentity identity = _identity.Capture()
                ?? throw new InvalidOperationException("Local proposal identity source returned no identity.");
            GateDispatchStatus status = _dispatch.DispatchProposal(
                new TrustedProposalIngress(identity, intent),
                out string refusal);
            return CreateHostOutcome(intent, status, refusal);
        }

        /// <summary>
        /// The host's own submitter hears the authority's reason, not just the
        /// dispatch status.
        /// </summary>
        /// <remarks>
        /// This is the local half of the same rule the remote half follows: the
        /// authority's refusal is a domain outcome and belongs where the action
        /// came from. "Host-local canonical proposal was not queued: Rejected."
        /// named the outcome and withheld the only part a player could act on.
        /// </remarks>
        private static IntentSubmissionOutcome CreateHostOutcome(
            ClientIntent intent,
            GateDispatchStatus status,
            string refusal)
        {
            if (status == GateDispatchStatus.Applied)
            {
                return new IntentSubmissionOutcome(
                    intent.ProposalId,
                    intent.CausalKey,
                    IntentSubmissionDisposition.Queued,
                    IntentSubmissionFailureCode.None,
                    "Host-local canonical proposal was queued by authority.");
            }
            bool rejected = status == GateDispatchStatus.Rejected;
            return new IntentSubmissionOutcome(
                intent.ProposalId,
                intent.CausalKey,
                rejected
                    ? IntentSubmissionDisposition.Rejected
                    : IntentSubmissionDisposition.Unavailable,
                rejected
                    ? IntentSubmissionFailureCode.TransportRejected
                    : IntentSubmissionFailureCode.TransportUnavailable,
                "Host-local canonical proposal was not queued: " + status + "."
                    + (string.IsNullOrWhiteSpace(refusal)
                        ? string.Empty
                        : " " + refusal));
        }
    }
}
