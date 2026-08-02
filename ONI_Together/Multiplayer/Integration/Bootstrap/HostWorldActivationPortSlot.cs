using System;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public sealed class HostWorldActivationPortSlot : IHostWorldLifecycleActivationPort
    {
        private readonly object _gate = new object();
        private IHostWorldLifecycleActivationPort _port;

        internal void Bind(IHostWorldLifecycleActivationPort port)
        {
            lock (_gate)
            {
                if (_port != null) throw new InvalidOperationException("Host world activation port is already bound.");
                _port = port ?? throw new ArgumentNullException(nameof(port));
            }
        }

        public bool TryReserveNonReentrant(
            HostWorldActivationProof proof,
            out IHostWorldActivationReservation reservation)
        {
            lock (_gate)
            {
                if (_port == null)
                {
                    reservation = null;
                    return false;
                }
                return _port.TryReserveNonReentrant(proof, out reservation);
            }
        }
    }
}
