using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Integration.Transport.Native.Lan;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Steam
{
    public sealed class SteamCompositeHostTransportConfiguration
        : INativeHostTransportConfiguration
    {
        public LoopbackHostTransportConfiguration Loopback { get; }
        public SteamworksHostTransportConfiguration Steam { get; }
        public long SessionEpoch => Loopback.SessionEpoch;

        public SteamCompositeHostTransportConfiguration(
            LoopbackHostTransportConfiguration loopback,
            SteamworksHostTransportConfiguration steam)
        {
            Loopback = loopback ?? throw new ArgumentNullException(nameof(loopback));
            Steam = steam ?? throw new ArgumentNullException(nameof(steam));
            if (Loopback.SessionEpoch != Steam.SessionEpoch)
                throw new ArgumentException(
                    "Composite Steam host transports require one session epoch.",
                    nameof(steam));
        }
    }

    internal sealed class CompositeSteamNativeTransportLifecycle
        : INativeTransportLifecycle, INativeTransportStatusSource
    {
        private readonly INativeTransportLifecycle _loopback;
        private readonly INativeTransportLifecycle _steam;

        internal CompositeSteamNativeTransportLifecycle(
            NativeIngress ingress,
            NativeConnectionGenerationAllocator generations)
        {
            _loopback = new LoopbackNativeTransportLifecycle(ingress, generations);
            _steam = new SteamworksNativeTransportLifecycle(ingress, generations);
        }

        public bool TryStartHost(
            INativeHostTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
        {
            if (configuration is not SteamCompositeHostTransportConfiguration composite)
                return false;
            if (!_loopback.TryStartHost(composite.Loopback, carriers))
                return false;
            try
            {
                if (!_steam.TryStartHost(composite.Steam, carriers))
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
            _steam.Pump();
        }

        public void Stop()
        {
            Exception failure = null;
            try { _steam.Stop(); }
            catch (Exception error) { failure = error; }
            try { _loopback.Stop(); }
            catch (Exception error) { failure ??= error; }
            if (failure != null) throw failure;
        }

        public NativeTransportSendResult TrySend(NativeTransportCarrier carrier, WirePayload payload)
        {
            NativeTransportSendResult local = _loopback.TrySend(carrier, payload);
            return local != NativeTransportSendResult.Rejected ? local : _steam.TrySend(carrier, payload);
        }

        IReadOnlyList<NativeTransportPlayerStatus>
            INativeTransportStatusSource.CapturePlayers()
            => ((INativeTransportStatusSource)_steam).CapturePlayers();
    }
}
