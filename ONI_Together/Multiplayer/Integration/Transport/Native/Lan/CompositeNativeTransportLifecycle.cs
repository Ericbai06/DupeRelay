using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Lan
{
    public sealed class CompositeHostTransportConfiguration
        : INativeHostTransportConfiguration
    {
        public LoopbackHostTransportConfiguration Loopback { get; }
        public LiteNetHostTransportConfiguration LiteNet { get; }
        public long SessionEpoch => Loopback.SessionEpoch;

        public CompositeHostTransportConfiguration(
            LoopbackHostTransportConfiguration loopback,
            LiteNetHostTransportConfiguration liteNet)
        {
            Loopback = loopback ?? throw new ArgumentNullException(nameof(loopback));
            LiteNet = liteNet ?? throw new ArgumentNullException(nameof(liteNet));
            if (Loopback.SessionEpoch != LiteNet.SessionEpoch)
                throw new ArgumentException(
                    "Composite host transports require one session epoch.",
                    nameof(liteNet));
        }
    }

    internal sealed class CompositeNativeTransportLifecycle
        : INativeTransportLifecycle, INativeTransportStatusSource
    {
        private readonly NativeIngress _ingress;
        private readonly NativeConnectionGenerationAllocator _generations;
        private readonly INativeTransportLifecycle _loopback;
        private readonly INativeTransportLifecycle _liteNet;

        internal CompositeNativeTransportLifecycle(
            NativeIngress ingress,
            NativeConnectionGenerationAllocator generations)
        {
            _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
            _generations = generations
                ?? throw new ArgumentNullException(nameof(generations));
            _loopback = new LoopbackNativeTransportLifecycle(
                _ingress, _generations);
            _liteNet = new LiteNetNativeTransportLifecycle(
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
                if (!_liteNet.TryStartHost(composite.LiteNet, carriers))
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
            _liteNet.Pump();
        }

        public void Stop()
        {
            Exception failure = null;
            try { _liteNet.Stop(); }
            catch (Exception exception) { failure = exception; }
            try { _loopback.Stop(); }
            catch (Exception exception) { failure ??= exception; }
            if (failure != null) throw failure;
        }

        public NativeTransportSendResult TrySend(NativeTransportCarrier carrier, WirePayload payload)
        {
            NativeTransportSendResult local = _loopback.TrySend(carrier, payload);
            return local != NativeTransportSendResult.Rejected ? local : _liteNet.TrySend(carrier, payload);
        }

        IReadOnlyList<NativeTransportPlayerStatus>
            INativeTransportStatusSource.CapturePlayers()
            => ((INativeTransportStatusSource)_liteNet).CapturePlayers();
    }
}
