using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Lan
{
    public sealed class LoopbackHostTransportConfiguration
        : INativeHostTransportConfiguration
    {
        public long SessionEpoch { get; }

        public LoopbackHostTransportConfiguration(long sessionEpoch)
        {
            if (sessionEpoch < 0)
                throw new ArgumentOutOfRangeException(nameof(sessionEpoch));
            SessionEpoch = sessionEpoch;
        }
    }

    public sealed class LoopbackClientTransportConfiguration
        : INativeClientTransportConfiguration
    {
        public ulong HostSenderId { get; }
        public long SessionEpoch { get; }

        public LoopbackClientTransportConfiguration(
            ulong hostSenderId,
            long sessionEpoch)
        {
            if (hostSenderId == 0)
                throw new ArgumentOutOfRangeException(nameof(hostSenderId));
            if (sessionEpoch < 0)
                throw new ArgumentOutOfRangeException(nameof(sessionEpoch));
            HostSenderId = hostSenderId;
            SessionEpoch = sessionEpoch;
        }
    }

    internal sealed class LoopbackNativeTransportLifecycle
        : INativeTransportLifecycle
    {
        private readonly object _gate = new object();
        private readonly NativeIngress _ingress;
        private readonly NativeConnectionGenerationAllocator _generations;
        private INativeCarrierEventSink _carriers;
        private NativeTransportCarrier _carrier;
        private bool _started;
        private bool _terminal;

        internal LoopbackNativeTransportLifecycle(
            NativeIngress ingress,
            NativeConnectionGenerationAllocator generations)
        {
            _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
            _generations = generations
                ?? throw new ArgumentNullException(nameof(generations));
        }

        bool INativeTransportLifecycle.TryStartHost(
            INativeHostTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
            => TryStartHost(configuration, carriers);

        bool INativeTransportLifecycle.TryStartClient(
            INativeClientTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
            => TryStartClient(configuration, carriers);

        void INativeTransportLifecycle.Pump()
        {
            lock (_gate)
            {
                if (!_started || _terminal)
                    throw new InvalidOperationException(
                        "The  loopback lifecycle is not live.");
            }
        }

        void INativeTransportLifecycle.Stop() => Stop();

        NativeTransportSendResult INativeTransportSender.TrySend(
            NativeTransportCarrier carrier,
            WirePayload payload)
            => TrySend(carrier, payload);

        private bool TryStartHost(
            INativeHostTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
        {
            if (configuration is not LoopbackHostTransportConfiguration host)
                return false;
            return Start(
                carriers,
                ClientTransportIdentityDefaults.HostCarrierSenderId,
                host.SessionEpoch);
        }

        private bool TryStartClient(
            INativeClientTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
        {
            if (configuration is not LoopbackClientTransportConfiguration client)
                return false;
            return Start(carriers, client.HostSenderId, client.SessionEpoch);
        }

        private bool Start(
            INativeCarrierEventSink carriers,
            ulong senderId,
            long sessionEpoch)
        {
            if (carriers == null || senderId == 0 || sessionEpoch < 0)
                return false;
            NativeTransportCarrier carrier;
            lock (_gate)
            {
                if (_started || _terminal)
                    return false;
                ConnectionGeneration generation =
                    new ConnectionGeneration(_generations.Next());
                carrier = new NativeTransportCarrier(
                    new TrustedTransportIdentity(
                        senderId,
                        senderIsHost: true,
                        generation.Value,
                        sessionEpoch),
                    new LoopbackConnection(generation));
                if (!carriers.TryRegisterCarrier(carrier))
                    return false;
                _carriers = carriers;
                _carrier = carrier;
                _started = true;
                return true;
            }
        }

        private NativeTransportSendResult TrySend(
            NativeTransportCarrier carrier,
            WirePayload payload)
        {
            INativeCarrierEventSink carriers;
            lock (_gate)
            {
                if (!_started || _terminal
                    || !ReferenceEquals(_carrier, carrier))
                    return NativeTransportSendResult.Rejected;
                carriers = _carriers;
            }
            if (payload == null || !NativeIngress.TryEncode(
                    payload, out byte[] nativeWire))
                return NativeTransportSendResult.Rejected;
            CanonicalWireIngressResult result = _ingress.Dispatch(
                nativeWire, carrier.Identity);
            if (result == CanonicalWireIngressResult.Terminal)
            {
                lock (_gate) _terminal = true;
            }
            return result == CanonicalWireIngressResult.Applied
                ? NativeTransportSendResult.Published : NativeTransportSendResult.Rejected;
        }

        private void Stop()
        {
            INativeCarrierEventSink carriers;
            NativeTransportCarrier carrier;
            lock (_gate)
            {
                carriers = _carriers;
                carrier = _carrier;
                _carriers = null;
                _carrier = null;
                _started = false;
                _terminal = false;
            }
            if (carrier != null)
                carriers?.TryRemoveCarrier(carrier.Identity);
        }

        private sealed class LoopbackConnection
        {
            internal ConnectionGeneration Generation { get; }

            internal LoopbackConnection(ConnectionGeneration generation)
            {
                Generation = generation;
            }
        }
    }
}
