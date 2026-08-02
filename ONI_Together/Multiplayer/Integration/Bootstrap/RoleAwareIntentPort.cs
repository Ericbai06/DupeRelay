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
            if (!_roles.TryGet(out MultiplayerRuntimeRole role))
                throw new InvalidOperationException("No authenticated multiplayer session role is bound.");
            if (role == MultiplayerRuntimeRole.Client)
            {
                return _client.Submit(intent);
            }
            TrustedProposalIdentity identity = _identity.Capture()
                ?? throw new InvalidOperationException("Local proposal identity source returned no identity.");
            GateDispatchStatus status = _dispatch.DispatchProposal(
                new TrustedProposalIngress(identity, intent));
            return CreateHostOutcome(intent, status);
        }

        private static IntentSubmissionOutcome CreateHostOutcome(
            ClientIntent intent,
            GateDispatchStatus status)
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
                "Host-local canonical proposal was not queued: " + status + ".");
        }
    }
}
