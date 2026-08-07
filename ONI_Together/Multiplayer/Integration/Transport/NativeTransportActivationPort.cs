using System;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public enum NativeTransportActivationResult
    {
        Started = 1,
        UnsupportedConfiguration = 2,
        AlreadyActivated = 3,
        StartRejected = 4
    }

    internal sealed class NativeTransportActivationPort
    {
        private readonly object _gate = new object();
        private readonly SessionTransportLifecycle _lifecycle;
        private readonly NativeIngress _ingress;
        private readonly INativeTransportFactory _factory;
        private bool _activationConsumed;

        internal NativeTransportActivationPort(
            SessionTransportLifecycle lifecycle,
            NativeIngress ingress,
            INativeTransportFactory factory)
        {
            _lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
            _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        internal NativeTransportActivationResult TryActivateHost(
            INativeHostTransportConfiguration configuration)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));
            try
            {
                return !_factory.TryCreateHost(
                        _ingress, configuration, out INativeTransportLifecycle native)
                    || native == null
                    ? NativeTransportActivationResult.UnsupportedConfiguration
                    : Activate(native, () => _lifecycle.TryStartHost(configuration));
            }
            catch (Exception)
            {
                return NativeTransportActivationResult.StartRejected;
            }
        }

        internal NativeTransportActivationResult TryActivateClient(
            INativeClientTransportConfiguration configuration)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));
            try
            {
                return !_factory.TryCreateClient(
                        _ingress, configuration, out INativeTransportLifecycle native)
                    || native == null
                    ? NativeTransportActivationResult.UnsupportedConfiguration
                    : Activate(native, () => _lifecycle.TryStartClient(configuration));
            }
            catch (Exception)
            {
                return NativeTransportActivationResult.StartRejected;
            }
        }

        private NativeTransportActivationResult Activate(
            INativeTransportLifecycle native,
            Func<bool> start)
        {
            try
            {
                lock (_gate)
                {
                    if (_activationConsumed)
                        return NativeTransportActivationResult.AlreadyActivated;
                    _lifecycle.Bind(native);
                    _activationConsumed = true;
                }
            }
            catch (Exception)
            {
                return NativeTransportActivationResult.StartRejected;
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
                ? NativeTransportActivationResult.Started
                : RejectActivation();
        }

        private NativeTransportActivationResult RejectActivation()
        {
            try { _lifecycle.TryStop(); }
            catch (Exception) { return NativeTransportActivationResult.StartRejected; }
            return NativeTransportActivationResult.StartRejected;
        }

    }
}
