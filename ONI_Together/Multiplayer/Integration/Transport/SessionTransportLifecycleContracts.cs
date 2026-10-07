using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public interface IGenerationNativeStepPlanPort
    {
        void Arm(
            CanonicalEpochGeneration generation,
            CanonicalNativeStepPlan plan);

        /// <summary>
        /// Arms only when the slot is free, reporting rather than throwing when
        /// it is not.
        /// </summary>
        /// <remarks>
        /// The slot holds exactly one plan, which suits a client that executes
        /// each tick before the next start arrives. A joiner replaying a journal
        /// backlog admits many starts before executing any of them, and arming
        /// eagerly on each one throws on the second. The backlog is armed one
        /// tick at a time by the simulation loop instead.
        /// </remarks>
        bool TryArmIdle(
            CanonicalEpochGeneration generation,
            CanonicalNativeStepPlan plan);
    }

    public enum WirePayloadCategory
    {
        SessionControl = 1,
        Authority = 2,
        ClientIntent = 3,
        Ready = 4,
        SnapshotTransfer = 5,
        Presence = 6,
        Chat = 7
    }

    public sealed class WirePayload
    {
        public const int MaximumPayloadBytes = 16 * 1024 * 1024;

        public WirePayloadCategory Category { get; }
        public ImmutablePayload CanonicalBytes { get; }

        public WirePayload(
            WirePayloadCategory category,
            ImmutablePayload canonicalBytes)
        {
            if (!IsDefined(category))
                throw new ArgumentOutOfRangeException(nameof(category));
            if (canonicalBytes == null || canonicalBytes.Length == 0
                || canonicalBytes.Length > MaximumPayloadBytes)
            {
                throw new ArgumentException(
                    "A bounded canonical  wire payload is required.",
                    nameof(canonicalBytes));
            }
            Category = category;
            CanonicalBytes = canonicalBytes;
        }

        public static bool TryCreate(
            WirePayloadCategory category,
            ImmutablePayload canonicalBytes,
            out WirePayload payload)
        {
            payload = null;
            try
            {
                payload = new WirePayload(category, canonicalBytes);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static bool IsDefined(WirePayloadCategory category)
            => category is WirePayloadCategory.SessionControl
                or WirePayloadCategory.Authority
                or WirePayloadCategory.ClientIntent
                or WirePayloadCategory.Ready
                or WirePayloadCategory.SnapshotTransfer
                or WirePayloadCategory.Presence
                or WirePayloadCategory.Chat;
    }

    public enum NativeTransportSendResult
    {
        Published = 1,
        CarrierClosed = 2,
        Rejected = 3
    }

    public interface INativeTransportSender
    {
        NativeTransportSendResult TrySend(
            NativeTransportCarrier carrier,
            WirePayload payload);
    }

    public enum AuthenticatedHostPeerPublicationResult
    {
        Published = 1,
        BindingStale = 2,
        SendRejected = 3,
        CarrierClosed = 4
    }

    public interface IAuthenticatedHostPeerPublisher
    {
        AuthenticatedHostPeerPublicationResult TryPublishHostPeer(
            LogicalPeerId peer,
            ConnectionBinding binding,
            AuthenticatedTransportConnection expectedConnection,
            WirePayload payload,
            out AuthenticatedTransportConnection observedConnection);
    }

    public interface INativeHostTransportConfiguration
    {
    }

    public interface INativeClientTransportConfiguration
    {
    }

    public interface INativeTransportLifecycle : INativeTransportSender
    {
        bool TryStartHost(
            INativeHostTransportConfiguration configuration,
            INativeCarrierEventSink carriers);

        bool TryStartClient(
            INativeClientTransportConfiguration configuration,
            INativeCarrierEventSink carriers);

        void Pump();
        void Stop();
    }

    internal sealed class NativeTransportPlayerStatus
    {
        internal string DisplayName { get; }
        internal int? LatencyMs { get; }
        internal bool IsLocal { get; }
        internal bool IsHost { get; }
        internal string ConnectionState { get; }

        internal NativeTransportPlayerStatus(
            string displayName,
            int? latencyMs,
            bool isLocal,
            bool isHost,
            string connectionState)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException(
                    "A transport player requires a display name.",
                    nameof(displayName));
            if (latencyMs < 0)
                throw new ArgumentOutOfRangeException(nameof(latencyMs));
            DisplayName = displayName.Trim();
            LatencyMs = latencyMs;
            IsLocal = isLocal;
            IsHost = isHost;
            ConnectionState = string.IsNullOrWhiteSpace(connectionState)
                ? "Connecting"
                : connectionState.Trim();
        }
    }

    internal interface INativeTransportStatusSource
    {
        IReadOnlyList<NativeTransportPlayerStatus> CapturePlayers();
    }

    public interface INativeTransportFactory
    {
        bool TryCreateHost(
            NativeIngress ingress,
            INativeHostTransportConfiguration configuration,
            out INativeTransportLifecycle lifecycle);

        bool TryCreateClient(
            NativeIngress ingress,
            INativeClientTransportConfiguration configuration,
            out INativeTransportLifecycle lifecycle);
    }

    public sealed class NativeTransportCarrier
    {
        public TrustedTransportIdentity Identity { get; }
        public object Connection { get; }

        public NativeTransportCarrier(
            TrustedTransportIdentity identity,
            object connection)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        }
    }

    public interface INativeCarrierEventSink
    {
        bool TryRegisterCarrier(NativeTransportCarrier carrier);
        bool TryRemoveCarrier(TrustedTransportIdentity identity);
    }

    /// <summary>
    /// Told when a host peer's carrier is gone, so the host can retire
    /// everything it was holding for that peer.
    /// </summary>
    /// <remarks>
    /// Losing a carrier used to be the end of the story: the registry dropped
    /// the connection and nothing else was told, so the peer's authority lease
    /// stood at Live and its pace report went on ageing for the rest of the
    /// host's session. RimWorld Multiplayer removes the ServerPlayer outright
    /// in OnDisconnected and makes a returning player join afresh, which is
    /// what this transport already does -- every join mints a new lease -- so
    /// the record has nothing left to protect once the carrier is gone.
    ///
    /// Raised from the one place every transport funnels through,
    /// <see cref="INativeCarrierEventSink.TryRemoveCarrier"/>, rather than from
    /// each transport's own disconnect handler: LAN, Steam and loopback all
    /// reach it, and a fourth transport would too without being remembered.
    /// </remarks>
    public interface IHostPeerDepartureObserver
    {
        void PeerDeparted(LogicalPeerId peer);
    }

    public interface INativeCarrierDirectory
    {
        bool TryResolveClientHostCarrier(
            out NativeTransportCarrier carrier);

        bool TryResolveHostPeerCarrier(
            TrustedTransportIdentity source,
            out NativeTransportCarrier carrier);
    }

    public interface INativeCarrierRegistry
        : INativeCarrierEventSink, INativeCarrierDirectory
    {
        void Clear();
    }

    public interface IAdmissionConnectionPromotion
    {
        bool TryPromoteAcceptedClientHost(
            TrustedTransportBinding host,
            ClientAdmission admission);

        bool TryPromoteAcceptedHostPeer(
            TrustedTransportBinding peer,
            ClientAdmission admission);

        bool InvalidateAccepted(TrustedTransportIdentity identity);
    }

    public enum TransportPumpResult
    {
        Unbound = 1,
        Pumped = 2,
        Faulted = 3
    }

    public enum TransportFaultCause
    {
        None = 0,
        NativePumpThrew = 1,
        ClientActivationTerminal = 2,
        ClientAdvanceRejectedAfterPump = 3,
        ClientActivationAdvanceThrew = 4,
        NativeIngressTerminal = 5,
        NativeIngressThrew = 6,

        /// <summary>
        /// The remote end closed the carrier this peer was reading from. A
        /// client whose host leaves observes exactly this, and it is the one
        /// cause that is neither a throw nor a rejection.
        /// </summary>
        NativeCarrierClosed = 7,

        /// <summary>
        /// The host answered this joiner's hello with a refusal. The carrier is
        /// fine; the join is over, and the reason travels as the fault's inner
        /// message.
        /// </summary>
        /// <remarks>
        /// Without this the refusal reached only the joiner's log: the
        /// handshake went terminal, nothing looked at it, and the join sat in
        /// ClientJoining until the 30-second admission deadline. A wrong lobby
        /// password answered by a half-minute silence is indistinguishable from
        /// a host that is not there.
        /// </remarks>
        HostRefusedAdmission = 8,

        /// <summary>
        /// An authenticated host declined admission with one of the exact
        /// transient snapshot reasons. Recovery may retry within its budget.
        /// This local fault classification does not change the wire protocol.
        /// </summary>
        HostTemporarilyUnavailable = 9
    }

    public sealed class NativeTransportFaultDetails
    {
        public string ConnectionState { get; }
        public int? EndReason { get; }
        public string EndDebug { get; }
        public string ConnectionDescription { get; }

        public NativeTransportFaultDetails(
            string connectionState,
            int? endReason,
            string endDebug,
            string connectionDescription)
        {
            ConnectionState = connectionState;
            EndReason = endReason;
            EndDebug = endDebug;
            ConnectionDescription = connectionDescription;
        }

        // The fault reporter interpolates these details into its line. Without
        // this the whole reason the transport was asked for them -- which end
        // closed, and why -- prints as the type name.
        public override string ToString()
            => "state=" + (ConnectionState ?? "<none>")
                + " endReason=" + (EndReason?.ToString() ?? "<none>")
                + " endDebug=" + (EndDebug ?? "<none>")
                + " connection=" + (ConnectionDescription ?? "<none>");
    }

    public sealed class NativeTransportTerminalException : InvalidOperationException
    {
        public NativeTransportFaultDetails Details { get; }
        public TransportFaultCause Cause { get; }

        public NativeTransportTerminalException(
            NativeTransportFaultDetails details,
            TransportFaultCause cause,
            Exception inner,
            string transport = "Steam")
            : base(
                "The "
                + (string.IsNullOrWhiteSpace(transport) ? "native" : transport.Trim())
                + " lifecycle observed a terminal callback.",
                inner)
        {
            if (cause == TransportFaultCause.None)
                throw new ArgumentOutOfRangeException(nameof(cause));
            Details = details;
            Cause = cause;
        }
    }

    public sealed class TransportPumpOutcome
    {
        public TransportPumpResult Result { get; }
        public TransportFaultCause FaultCause { get; }
        public Exception Inner { get; }
        public NativeTransportFaultDetails NativeFault { get; }

        private TransportPumpOutcome(
            TransportPumpResult result,
            TransportFaultCause faultCause,
            Exception inner,
            NativeTransportFaultDetails nativeFault)
        {
            if (!Enum.IsDefined(typeof(TransportPumpResult), result))
                throw new ArgumentOutOfRangeException(nameof(result));
            if (!Enum.IsDefined(typeof(TransportFaultCause), faultCause))
                throw new ArgumentOutOfRangeException(nameof(faultCause));
            bool faulted = result == TransportPumpResult.Faulted;
            if (faulted != (faultCause != TransportFaultCause.None))
                throw new ArgumentException(
                    "Transport outcome result and fault cause must agree.");
            if (!faulted && inner != null)
                throw new ArgumentException(
                    "Only a faulted transport outcome can carry an inner exception.");
            if (!faulted && nativeFault != null)
                throw new ArgumentException(
                    "Only a faulted transport outcome can carry native fault details.");
            Result = result;
            FaultCause = faultCause;
            Inner = inner;
            NativeFault = nativeFault;
        }

        public static TransportPumpOutcome Unbound { get; }
            = new TransportPumpOutcome(
                TransportPumpResult.Unbound,
                TransportFaultCause.None,
                null,
                null);

        public static TransportPumpOutcome Pumped { get; }
            = new TransportPumpOutcome(
                TransportPumpResult.Pumped,
                TransportFaultCause.None,
                null,
                null);

        public static TransportPumpOutcome Faulted(
            TransportFaultCause cause,
            Exception inner = null,
            NativeTransportFaultDetails nativeFault = null)
            => new TransportPumpOutcome(
                TransportPumpResult.Faulted,
                cause,
                inner,
                nativeFault);
    }

    public enum TransportStopResult
    {
        Unbound = 1,
        Stopped = 2,
        Faulted = 3
    }

    internal sealed class SessionTransportLifecycle : INativeTransportSender
    {
        private readonly object _gate = new object();
        private readonly INativeCarrierRegistry _carriers;
        private INativeTransportLifecycle _native;
        private bool _bindingConsumed;

        internal bool IsBound
        {
            get { lock (_gate) return _native != null; }
        }

        public SessionTransportLifecycle(INativeCarrierRegistry carriers)
        {
            _carriers = carriers ?? throw new ArgumentNullException(nameof(carriers));
        }

        internal INativeCarrierEventSink CarrierEvents => _carriers;

        internal void Bind(INativeTransportLifecycle native)
        {
            if (native == null) throw new ArgumentNullException(nameof(native));
            lock (_gate)
            {
                if (_bindingConsumed)
                    throw new InvalidOperationException(
                        "native transport lifecycle binding is already consumed.");
                _native = native;
                _bindingConsumed = true;
            }
        }

        internal bool TryStartHost(INativeHostTransportConfiguration configuration)
            => RequireNative().TryStartHost(
                configuration ?? throw new ArgumentNullException(nameof(configuration)),
                _carriers);

        internal bool TryStartClient(INativeClientTransportConfiguration configuration)
            => RequireNative().TryStartClient(
                configuration ?? throw new ArgumentNullException(nameof(configuration)),
                _carriers);

        internal TransportPumpOutcome TryPump()
        {
            INativeTransportLifecycle native = CaptureNative();
            if (native == null) return TransportPumpOutcome.Unbound;
            try
            {
                native.Pump();
                return TransportPumpOutcome.Pumped;
            }
            catch (NativeTransportTerminalException terminal)
            {
                Exception inner = terminal.InnerException ?? terminal;
                return TransportPumpOutcome.Faulted(
                    terminal.Cause,
                    inner,
                    terminal.Details);
            }
            catch (Exception error)
            {
                return TransportPumpOutcome.Faulted(
                    TransportFaultCause.NativePumpThrew,
                    error);
            }
        }

        internal IReadOnlyList<NativeTransportPlayerStatus> CapturePlayers()
        {
            INativeTransportLifecycle native = CaptureNative();
            return native is INativeTransportStatusSource source
                ? source.CapturePlayers()
                : Array.Empty<NativeTransportPlayerStatus>();
        }

        internal TransportStopResult TryStop()
        {
            INativeTransportLifecycle native;
            lock (_gate)
            {
                native = _native;
                _native = null;
            }
            if (native == null) return TransportStopResult.Unbound;
            try
            {
                native.Stop();
                return TransportStopResult.Stopped;
            }
            catch (Exception)
            {
                return TransportStopResult.Faulted;
            }
            finally
            {
                _carriers.Clear();
            }
        }

        NativeTransportSendResult INativeTransportSender.TrySend(
            NativeTransportCarrier carrier,
            WirePayload payload)
        {
            if (carrier == null || payload == null)
                return NativeTransportSendResult.Rejected;
            INativeTransportLifecycle native = CaptureNative();
            if (native == null) return NativeTransportSendResult.Rejected;
            try
            {
                return native.TrySend(carrier, payload);
            }
            catch (Exception)
            {
                return NativeTransportSendResult.Rejected;
            }
        }

        private INativeTransportLifecycle CaptureNative()
        {
            lock (_gate) return _native;
        }

        private INativeTransportLifecycle RequireNative()
        {
            lock (_gate)
            {
                return _native ?? throw new InvalidOperationException(
                    "native transport lifecycle is not bound.");
            }
        }
    }
}
