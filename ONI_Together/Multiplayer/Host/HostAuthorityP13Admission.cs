using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;
using TrustedTransportIdentity = ONI_Together.Multiplayer.Integration.Transport.TrustedTransportIdentity;

namespace ONI_Together.Multiplayer.Host
{
    public sealed partial class HostAuthorityCoordinator
    {
        private readonly IP13SessionAdmissionPort _sessionAdmission;

        public IP13SessionAdmissionPort SessionAdmission => _sessionAdmission;

        private P13AdmissionAuthorityState ReadP13AdmissionState()
        {
            if (_cut.BlocksAdmissions)
                throw new InvalidOperationException(
                    "P13 admission is fenced while a canonical cut is active.");
            CanonicalSnapshot snapshot = _cut.Published;
            if (snapshot == null)
                throw new InvalidOperationException(
                    "P13 admission requires a published canonical snapshot.");
            return new P13AdmissionAuthorityState(snapshot, _journal.Head.Commitment);
        }

        private sealed class CoordinatorP13SessionAdmissionPort
            : IP13SessionAdmissionPort
        {
            private readonly HostAuthorityCoordinator _owner;
            private readonly P13SessionAdmissionService _service;

            internal CoordinatorP13SessionAdmissionPort(
                HostAuthorityCoordinator owner,
                P13SessionAdmissionService service)
            {
                _owner = owner ?? throw new ArgumentNullException(nameof(owner));
                _service = service ?? throw new ArgumentNullException(nameof(service));
            }

            public P13ClientAdmission Admit(
                P13ClientHello hello,
                TrustedTransportIdentity transport)
                => Execute(() => _service.Admit(hello, transport));

            public P13ClientAdmission Reconnect(
                P13ClientReconnect reconnect,
                TrustedTransportIdentity transport)
                => Execute(() => _service.Reconnect(reconnect, transport));

            private P13ClientAdmission Execute(
                Func<P13ClientAdmission> action)
            {
                try { return action(); }
                catch (HostAuthorityTerminalException exception)
                {
                    _owner.TerminalizeOutsideGate(exception);
                    throw;
                }
            }
        }
    }
}
