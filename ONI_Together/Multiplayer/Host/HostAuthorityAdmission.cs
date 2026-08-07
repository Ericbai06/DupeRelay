using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;
using TrustedTransportIdentity = ONI_Together.Multiplayer.Integration.Transport.TrustedTransportIdentity;

namespace ONI_Together.Multiplayer.Host
{
    public sealed partial class HostAuthorityCoordinator
    {
        private readonly ISessionAdmissionPort _sessionAdmission;

        public ISessionAdmissionPort SessionAdmission => _sessionAdmission;

        private AdmissionAuthorityState ReadAdmissionState()
        {
            if (_cut.BlocksAdmissions)
                throw new InvalidOperationException(
                    "admission is fenced while a canonical cut is active.");
            CanonicalSnapshot snapshot = _cut.Published;
            if (snapshot == null)
                throw new InvalidOperationException(
                    "admission requires a published canonical snapshot.");
            return new AdmissionAuthorityState(snapshot, _journal.Head.Commitment);
        }

        private sealed class CoordinatorSessionAdmissionPort
            : ISessionAdmissionPort
        {
            private readonly HostAuthorityCoordinator _owner;
            private readonly SessionAdmissionService _service;

            internal CoordinatorSessionAdmissionPort(
                HostAuthorityCoordinator owner,
                SessionAdmissionService service)
            {
                _owner = owner ?? throw new ArgumentNullException(nameof(owner));
                _service = service ?? throw new ArgumentNullException(nameof(service));
            }

            public ClientAdmission Admit(
                ClientHello hello,
                TrustedTransportIdentity transport)
                => Execute(() => _service.Admit(hello, transport));

            public ClientAdmission Reconnect(
                ClientReconnect reconnect,
                TrustedTransportIdentity transport)
                => Execute(() => _service.Reconnect(reconnect, transport));

            private ClientAdmission Execute(
                Func<ClientAdmission> action)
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
