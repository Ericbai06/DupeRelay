using System;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Lan
{
    public sealed class CompositeHostTransportConfiguration
        : INativeHostTransportConfiguration
    {
        public LoopbackHostTransportConfiguration Loopback { get; }
        public RiptideHostTransportConfiguration Riptide { get; }
        public long SessionEpoch => Loopback.SessionEpoch;

        public CompositeHostTransportConfiguration(
            LoopbackHostTransportConfiguration loopback,
            RiptideHostTransportConfiguration riptide)
        {
            Loopback = loopback ?? throw new ArgumentNullException(nameof(loopback));
            Riptide = riptide ?? throw new ArgumentNullException(nameof(riptide));
            if (Loopback.SessionEpoch != Riptide.SessionEpoch)
                throw new ArgumentException(
                    "Composite host transports require one session epoch.",
                    nameof(riptide));
        }
    }

    internal sealed class CompositeNativeTransportLifecycle
        : INativeTransportLifecycle
    {
        private readonly NativeIngress _ingress;
        private readonly NativeConnectionGenerationAllocator _generations;
        private readonly INativeTransportLifecycle _loopback;
        private readonly INativeTransportLifecycle _riptide;

        internal CompositeNativeTransportLifecycle(
            NativeIngress ingress,
            NativeConnectionGenerationAllocator generations)
        {
            _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
            _generations = generations
                ?? throw new ArgumentNullException(nameof(generations));
            _loopback = new LoopbackNativeTransportLifecycle(
                _ingress, _generations);
            _riptide = new RiptideNativeTransportLifecycle(
                _ingress, _generations);
        }

        public bool TryStartHost(
            INativeHostTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
        {
            if (configuration is not CompositeHostTransportConfiguration composite)
                return false;
            if (!_loopback.TryStartHost(composite.Loopback, carriers))
                return false;
            try
            {
                if (!_riptide.TryStartHost(composite.Riptide, carriers))
                {
                    _loopback.Stop();
                    return false;
                }
                return true;
            }
            catch
            {
                _loopback.Stop();
                throw;
            }
        }

        public bool TryStartClient(
            INativeClientTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
            => false;

        public void Pump()
        {
            _loopback.Pump();
            _riptide.Pump();
        }

        public void Stop()
        {
            Exception failure = null;
            try { _riptide.Stop(); }
            catch (Exception exception) { failure = exception; }
            try { _loopback.Stop(); }
            catch (Exception exception) { failure ??= exception; }
            if (failure != null) throw failure;
        }

        public bool TrySend(NativeTransportCarrier carrier, WirePayload payload)
            => _loopback.TrySend(carrier, payload)
                || _riptide.TrySend(carrier, payload);
    }
}
