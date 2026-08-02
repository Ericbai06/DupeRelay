using System;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public enum P13NativeTransportActivationResult
    {
        Started = 1,
        UnsupportedConfiguration = 2,
        AlreadyActivated = 3,
        StartRejected = 4
    }

    internal sealed class P13NativeTransportActivationPort
    {
        private readonly object _gate = new object();
        private readonly P13SessionTransportLifecycle _lifecycle;
        private readonly P13NativeIngress _ingress;
        private readonly IP13NativeTransportFactory _factory;
        private bool _activationConsumed;

        internal P13NativeTransportActivationPort(
            P13SessionTransportLifecycle lifecycle,
            P13NativeIngress ingress,
            IP13NativeTransportFactory factory)
        {
            _lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
            _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        internal P13NativeTransportActivationResult TryActivateHost(
            IP13NativeHostTransportConfiguration configuration)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));
            try
            {
                return !_factory.TryCreateHost(
                        _ingress, configuration, out IP13NativeTransportLifecycle native)
                    || native == null
                    ? P13NativeTransportActivationResult.UnsupportedConfiguration
                    : Activate(native, () => _lifecycle.TryStartHost(configuration));
            }
            catch (Exception)
            {
                return P13NativeTransportActivationResult.StartRejected;
            }
        }

        internal P13NativeTransportActivationResult TryActivateClient(
            IP13NativeClientTransportConfiguration configuration)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));
            try
            {
                return !_factory.TryCreateClient(
                        _ingress, configuration, out IP13NativeTransportLifecycle native)
                    || native == null
                    ? P13NativeTransportActivationResult.UnsupportedConfiguration
                    : Activate(native, () => _lifecycle.TryStartClient(configuration));
            }
            catch (Exception)
            {
                return P13NativeTransportActivationResult.StartRejected;
            }
        }

        private P13NativeTransportActivationResult Activate(
            IP13NativeTransportLifecycle native,
            Func<bool> start)
        {
            try
            {
                lock (_gate)
                {
                    if (_activationConsumed)
                        return P13NativeTransportActivationResult.AlreadyActivated;
                    _lifecycle.Bind(native);
                    _activationConsumed = true;
                }
            }
            catch (Exception)
            {
                return P13NativeTransportActivationResult.StartRejected;
            }
            bool started;
            try
            {
                started = start();
            }
            catch (Exception)
            {
                return RejectActivation();
            }
            return started
                ? P13NativeTransportActivationResult.Started
                : RejectActivation();
        }

        private P13NativeTransportActivationResult RejectActivation()
        {
            try { _lifecycle.TryStop(); }
            catch (Exception) { return P13NativeTransportActivationResult.StartRejected; }
            return P13NativeTransportActivationResult.StartRejected;
        }

    }
}
