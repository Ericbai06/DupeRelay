using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public interface IAuthenticatedClientSessionProjectionMaterializer
    {
        bool TryMaterialize(
            P13ClientAdmission admission,
            P13TrustedTransportBinding trustedHost,
            out AuthenticatedClientSessionProjection projection);
    }

    public sealed class AuthenticatedClientSessionProjectionSlot :
        IAuthenticatedClientSessionProjectionSource
    {
        private readonly object _gate = new object();
        private AuthenticatedClientSessionProjection _projection;
        private ConnectionGeneration? _lastInvalidatedGeneration;
        private bool _terminal;

        public bool TryBind(
            P13ClientAdmission admission,
            P13TrustedTransportBinding trustedHost,
            AuthenticatedClientSessionProjection projection)
        {
            if (admission == null || trustedHost == null || projection == null)
                return false;
            lock (_gate)
            {
                if (_terminal || _projection != null
                    || (_lastInvalidatedGeneration.HasValue
                        && admission.LeaseBinding.ConnectionGeneration.CompareTo(
                            _lastInvalidatedGeneration.Value) <= 0)
                    || !ReferenceEquals(projection.Admission, admission)
                    || !projection.Lease.Connection.Equals(trustedHost.Connection)
                    || !admission.LeaseBinding.Equals(
                        P13LeaseBinding.FromTrustedConnection(trustedHost.Connection))
                    || admission.LeaseBinding.ConnectionGeneration.Value
                        != trustedHost.Source.ConnectionGeneration)
                {
                    return false;
                }
                _projection = projection;
                return true;
            }
        }

        public AuthenticatedClientSessionProjection Capture()
        {
            lock (_gate)
            {
                return _projection ?? throw new InvalidOperationException(
                    "No authenticated P13 client projection is currently bound.");
            }
        }

        public bool TryCapture(
            out AuthenticatedClientSessionProjection projection)
        {
            lock (_gate)
            {
                projection = _projection;
                return projection != null;
            }
        }

        public bool Invalidate(ConnectionGeneration connectionGeneration)
        {
            lock (_gate)
            {
                if (_terminal || connectionGeneration.Value <= 0)
                    return false;
                if (_projection != null
                    && _projection.Lease.LeaseBinding.ConnectionGeneration
                        != connectionGeneration)
                {
                    return false;
                }
                if (_lastInvalidatedGeneration.HasValue
                    && connectionGeneration < _lastInvalidatedGeneration.Value)
                {
                    return false;
                }
                _projection = null;
                _lastInvalidatedGeneration = connectionGeneration;
                return true;
            }
        }

        public void Terminate()
        {
            lock (_gate)
            {
                _projection = null;
                _terminal = true;
            }
        }
    }
}
