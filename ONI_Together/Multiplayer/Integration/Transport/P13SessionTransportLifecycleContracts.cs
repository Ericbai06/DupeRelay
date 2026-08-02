using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public interface IP13GenerationNativeStepPlanPort
    {
        void Arm(
            CanonicalEpochGeneration generation,
            CanonicalNativeStepPlan plan);
    }

    public enum P13WirePayloadCategory
    {
        SessionControl = 1,
        Authority = 2,
        ClientIntent = 3,
        Ready = 4
    }

    public sealed class P13WirePayload
    {
        public const int MaximumPayloadBytes = 16 * 1024 * 1024;

        public P13WirePayloadCategory Category { get; }
        public ImmutablePayload CanonicalBytes { get; }

        public P13WirePayload(
            P13WirePayloadCategory category,
            ImmutablePayload canonicalBytes)
        {
            if (!IsDefined(category))
                throw new ArgumentOutOfRangeException(nameof(category));
            if (canonicalBytes == null || canonicalBytes.Length == 0
                || canonicalBytes.Length > MaximumPayloadBytes)
            {
                throw new ArgumentException(
                    "A bounded canonical P13 wire payload is required.",
                    nameof(canonicalBytes));
            }
            Category = category;
            CanonicalBytes = new ImmutablePayload(canonicalBytes.ToArray());
        }

        public static bool TryCreate(
            P13WirePayloadCategory category,
            ImmutablePayload canonicalBytes,
            out P13WirePayload payload)
        {
            payload = null;
            try
            {
                payload = new P13WirePayload(category, canonicalBytes);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static bool IsDefined(P13WirePayloadCategory category)
            => category is P13WirePayloadCategory.SessionControl
                or P13WirePayloadCategory.Authority
                or P13WirePayloadCategory.ClientIntent
                or P13WirePayloadCategory.Ready;
    }

    public interface IP13NativeTransportSender
    {
        bool TrySend(
            P13NativeTransportCarrier carrier,
            P13WirePayload payload);
    }

    public enum P13AuthenticatedHostPeerPublicationResult
    {
        Published = 1,
        BindingStale = 2,
        SendRejected = 3
    }

    public interface IP13AuthenticatedHostPeerPublisher
    {
        P13AuthenticatedHostPeerPublicationResult TryPublishHostPeer(
            LogicalPeerId peer,
            ConnectionBinding binding,
            P13AuthenticatedTransportConnection expectedConnection,
            P13WirePayload payload,
            out P13AuthenticatedTransportConnection observedConnection);
    }

    public interface IP13NativeHostTransportConfiguration
    {
    }

    public interface IP13NativeClientTransportConfiguration
    {
    }

    public interface IP13NativeTransportLifecycle : IP13NativeTransportSender
    {
        bool TryStartHost(
            IP13NativeHostTransportConfiguration configuration,
            IP13NativeCarrierEventSink carriers);

        bool TryStartClient(
            IP13NativeClientTransportConfiguration configuration,
            IP13NativeCarrierEventSink carriers);

        void Pump();
        void Stop();
    }

    public interface IP13NativeTransportFactory
    {
        bool TryCreateHost(
            P13NativeIngress ingress,
            IP13NativeHostTransportConfiguration configuration,
            out IP13NativeTransportLifecycle lifecycle);

        bool TryCreateClient(
            P13NativeIngress ingress,
            IP13NativeClientTransportConfiguration configuration,
            out IP13NativeTransportLifecycle lifecycle);
    }

    public sealed class P13NativeTransportCarrier
    {
        public TrustedTransportIdentity Identity { get; }
        public object Connection { get; }

        public P13NativeTransportCarrier(
            TrustedTransportIdentity identity,
            object connection)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        }
    }

    public interface IP13NativeCarrierEventSink
    {
        bool TryRegisterCarrier(P13NativeTransportCarrier carrier);
        bool TryRemoveCarrier(TrustedTransportIdentity identity);
    }

    public interface IP13NativeCarrierDirectory
    {
        bool TryResolveClientHostCarrier(
            out P13NativeTransportCarrier carrier);

        bool TryResolveHostPeerCarrier(
            TrustedTransportIdentity source,
            out P13NativeTransportCarrier carrier);
    }

    public interface IP13NativeCarrierRegistry
        : IP13NativeCarrierEventSink, IP13NativeCarrierDirectory
    {
        void Clear();
    }

    public interface IP13AdmissionConnectionPromotion
    {
        bool TryPromoteAcceptedClientHost(
            P13TrustedTransportBinding host,
            P13ClientAdmission admission);

        bool TryPromoteAcceptedHostPeer(
            P13TrustedTransportBinding peer,
            P13ClientAdmission admission);

        bool InvalidateAccepted(TrustedTransportIdentity identity);
    }

    public enum P13TransportPumpResult
    {
        Unbound = 1,
        Pumped = 2,
        Faulted = 3
    }

    public enum P13TransportStopResult
    {
        Unbound = 1,
        Stopped = 2,
        Faulted = 3
    }

    internal sealed class P13SessionTransportLifecycle : IP13NativeTransportSender
    {
        private readonly object _gate = new object();
        private readonly IP13NativeCarrierRegistry _carriers;
        private IP13NativeTransportLifecycle _native;
        private bool _bindingConsumed;

        public P13SessionTransportLifecycle(IP13NativeCarrierRegistry carriers)
        {
            _carriers = carriers ?? throw new ArgumentNullException(nameof(carriers));
        }

        internal IP13NativeCarrierEventSink CarrierEvents => _carriers;

        internal void Bind(IP13NativeTransportLifecycle native)
        {
            if (native == null) throw new ArgumentNullException(nameof(native));
            lock (_gate)
            {
                if (_bindingConsumed)
                    throw new InvalidOperationException(
                        "P13 native transport lifecycle binding is already consumed.");
                _native = native;
                _bindingConsumed = true;
            }
        }

        internal bool TryStartHost(IP13NativeHostTransportConfiguration configuration)
            => RequireNative().TryStartHost(
                configuration ?? throw new ArgumentNullException(nameof(configuration)),
                _carriers);

        internal bool TryStartClient(IP13NativeClientTransportConfiguration configuration)
            => RequireNative().TryStartClient(
                configuration ?? throw new ArgumentNullException(nameof(configuration)),
                _carriers);

        internal P13TransportPumpResult TryPump()
        {
            IP13NativeTransportLifecycle native = CaptureNative();
            if (native == null) return P13TransportPumpResult.Unbound;
            try
            {
                native.Pump();
                return P13TransportPumpResult.Pumped;
            }
            catch (Exception)
            {
                return P13TransportPumpResult.Faulted;
            }
        }

        internal P13TransportStopResult TryStop()
        {
            IP13NativeTransportLifecycle native;
            lock (_gate)
            {
                native = _native;
                _native = null;
            }
            if (native == null) return P13TransportStopResult.Unbound;
            try
            {
                native.Stop();
                return P13TransportStopResult.Stopped;
            }
            catch (Exception)
            {
                return P13TransportStopResult.Faulted;
            }
            finally
            {
                _carriers.Clear();
            }
        }

        bool IP13NativeTransportSender.TrySend(
            P13NativeTransportCarrier carrier,
            P13WirePayload payload)
        {
            if (carrier == null || payload == null)
                return false;
            IP13NativeTransportLifecycle native = CaptureNative();
            if (native == null) return false;
            try
            {
                return native.TrySend(carrier, payload);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private IP13NativeTransportLifecycle CaptureNative()
        {
            lock (_gate) return _native;
        }

        private IP13NativeTransportLifecycle RequireNative()
        {
            lock (_gate)
            {
                return _native ?? throw new InvalidOperationException(
                    "P13 native transport lifecycle is not bound.");
            }
        }
    }
}
