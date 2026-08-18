using System;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public enum ClientHandshakeState
    {
        Unbound = 1,
        HelloPending = 2,
        AdmissionInstalled = 4,
        Terminal = 5
    }

    public enum ClientHandshakeDisposition
    {
        Applied = 1,
        Rejected = 2,
        Terminal = 3
    }

    public sealed class ClientHandshakeDriver
    {
        private const string AuthorityConnectionPrefix = "authority-peer:";
        private readonly object _gate = new object();
        private readonly ClientHelloCodec _helloCodec;
        private readonly ISessionHandshakeTransportPort _transport;
        private readonly ITrustedTransportBindingResolver _bindings;
        private readonly IAdmissionConnectionPromotion _promotions;
        private readonly IAuthenticatedClientSessionProjectionMaterializer _materializer;
        private readonly AuthenticatedClientSessionProjectionSlot _projections;
        private ClientHandshakeState _state = ClientHandshakeState.Unbound;
        private LeaseBinding _adoptedLeaseBinding;
        private TrustedProposalIdentity _acceptedAuthority;
        private string _refusalReason;

        public ClientHandshakeState State
        {
            get { lock (_gate) return _state; }
        }

        internal bool TryCaptureAcceptedAuthority(
            out TrustedProposalIdentity authority)
        {
            lock (_gate)
            {
                authority = _acceptedAuthority;
                return authority != null;
            }
        }

        public ClientHandshakeDriver(
            ClientHelloCodec helloCodec,
            ISessionHandshakeTransportPort transport,
            ITrustedTransportBindingResolver bindings,
            IAdmissionConnectionPromotion promotions,
            IAuthenticatedClientSessionProjectionMaterializer materializer,
            AuthenticatedClientSessionProjectionSlot projections)
        {
            _helloCodec = helloCodec ?? throw new ArgumentNullException(nameof(helloCodec));
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _bindings = bindings ?? throw new ArgumentNullException(nameof(bindings));
            _promotions = promotions
                ?? throw new ArgumentNullException(nameof(promotions));
            _materializer = materializer
                ?? throw new ArgumentNullException(nameof(materializer));
            _projections = projections
                ?? throw new ArgumentNullException(nameof(projections));
        }

        public bool TryStartHello(ClientHello hello)
        {
            if (hello == null) throw new ArgumentNullException(nameof(hello));
            ImmutablePayload encoded = _helloCodec.Encode(hello);
            lock (_gate)
            {
                if (_state != ClientHandshakeState.Unbound)
                {
                    ProductionLog.LogWarning(
                        "[session-control] hello not started: handshake is already "
                        + _state + ".");
                    return false;
                }
                _state = ClientHandshakeState.HelloPending;
                try
                {
                    if (_transport.TrySendHello(encoded))
                    {
                        ProductionLog.Log("[session-control] hello sent.");
                        return true;
                    }
                }
                catch
                {
                    if (_state == ClientHandshakeState.HelloPending)
                        _state = ClientHandshakeState.Unbound;
                    throw;
                }
                ProductionLog.LogWarning(
                    "[session-control] hello was not sent: the transport refused it.");
                if (_state == ClientHandshakeState.HelloPending)
                    _state = ClientHandshakeState.Unbound;
                return false;
            }
        }

        public ClientHandshakeDisposition TryAcceptAdmission(
            ClientAdmission admission,
            TrustedTransportIdentity source)
        {
            if (admission == null || source == null)
                return ClientHandshakeDisposition.Rejected;
            lock (_gate)
            {
                if (_state == ClientHandshakeState.Terminal)
                    return ClientHandshakeDisposition.Terminal;
                if (_state == ClientHandshakeState.HelloPending)
                    return TryAcceptAdmissionLocked(
                        admission, source, AdmissionMode.Fresh);
                return Terminal();
            }
        }

        private ClientHandshakeDisposition TryAcceptAdmissionLocked(
            ClientAdmission admission,
            TrustedTransportIdentity source,
            AdmissionMode pendingMode)
        {
            if (admission.Mode != pendingMode
                || admission.RestoreDescriptor == null
                || admission.RestoreDescriptor.Mode != pendingMode)
                return Terminal();
            if (!source.SenderIsHost
                || !_bindings.TryResolveClientHost(source, out TrustedTransportBinding host)
                || host == null)
                return Terminal();
            if (_adoptedLeaseBinding != null
                && !_adoptedLeaseBinding.Equals(admission.LeaseBinding))
                return Terminal();
            _adoptedLeaseBinding = admission.LeaseBinding;
            var adoptedHost = new TrustedTransportBinding(
                host.Source,
                host.Connection,
                _adoptedLeaseBinding);
            return TryInstallProjectionLocked(admission, adoptedHost);
        }

        public bool Invalidate(ConnectionGeneration connectionGeneration)
        {
            lock (_gate)
            {
                if (_state == ClientHandshakeState.Terminal
                    || !_projections.Invalidate(connectionGeneration))
                    return false;
                _adoptedLeaseBinding = null;
                _acceptedAuthority = null;
                _state = ClientHandshakeState.Unbound;
                return true;
            }
        }

        public void Terminate()
        {
            lock (_gate)
            {
                _projections.Terminate();
                _state = ClientHandshakeState.Terminal;
            }
        }

        /// <summary>
        /// The reason the host gave for refusing this join, or null if it did
        /// not refuse one.
        /// </summary>
        /// <remarks>
        /// Read by the handshake pump, which turns it into a transport fault so
        /// the player is told why instead of watching an admission deadline run
        /// out.
        /// </remarks>
        public string RefusalReason
        {
            get { lock (_gate) return _refusalReason; }
        }

        /// <summary>
        /// Ends this handshake because the host refused it, keeping the reason.
        /// </summary>
        public void TerminateRefused(string reason)
        {
            lock (_gate)
            {
                _refusalReason = string.IsNullOrWhiteSpace(reason)
                    ? "the host refused this join."
                    : reason;
                _projections.Terminate();
                _state = ClientHandshakeState.Terminal;
            }
        }

        private ClientHandshakeDisposition TryInstallProjectionLocked(
            ClientAdmission admission,
            TrustedTransportBinding host)
        {
            try
            {
                if (!_materializer.TryMaterialize(admission, host,
                        out AuthenticatedClientSessionProjection projection)
                    || projection == null
                    || !_projections.TryBind(admission, host, projection)
                    || !_promotions.TryPromoteAcceptedClientHost(host, admission))
                    return Terminal();
            }
            catch (ArgumentException)
            {
                return Terminal();
            }
            catch (InvalidOperationException)
            {
                return Terminal();
            }
            _state = ClientHandshakeState.AdmissionInstalled;
            _acceptedAuthority = CreateAcceptedAuthority(admission);
            // The only point this client learns which peer it is.
            _admittedPeer = admission.Peer;
            return ClientHandshakeDisposition.Applied;
        }

        /// <summary>
        /// Tells the host this client's pace, at most once per interval.
        /// </summary>
        /// <remarks>
        /// RimWorld Multiplayer sends the same thing on its keep-alive and a
        /// small frame-time packet; we have no heartbeat to ride, so this is
        /// self-timed off the frame pump. Everything about it is best-effort:
        /// no admitted peer yet, no carrier, a send that fails -- all of them
        /// just mean the host paces on its previous report, which ages out.
        /// </remarks>
        internal void PumpProgress(int pendingTickCount, long frameTimeMicroseconds)
        {
            if (pendingTickCount < 0) return;
            LogicalPeerId peer = _admittedPeer;
            if (peer == null) return;
            long nowMs = _progressClock.ElapsedMilliseconds;
            if (nowMs - _progressSentAtMs < ProgressIntervalMs) return;
            _progressSentAtMs = nowMs;
            try
            {
                _transport.TrySendProgress(_progressCodec.Encode(
                    new ClientProgressReport(
                        peer,
                        pendingTickCount,
                        Math.Min(
                            Math.Max(frameTimeMicroseconds, 0),
                            ClientProgressReport.MaximumFrameTimeMicroseconds))));
            }
            catch (Exception)
            {
                // Advisory: never a reason to disturb a live session.
            }
        }

        /// <summary>
        /// Roughly six a second, matching RimWorld Multiplayer's keep-alive
        /// rate. Frequent enough that the host's view is never far stale,
        /// cheap enough to ignore.
        /// </summary>
        private const long ProgressIntervalMs = 160;

        private readonly System.Diagnostics.Stopwatch _progressClock
            = System.Diagnostics.Stopwatch.StartNew();
        private readonly ClientProgressReportCodec _progressCodec
            = new ClientProgressReportCodec(
                SessionControlProtocol.CurrentSchemaVersion,
                SessionControlProtocol.MaximumMessageBytes);
        private long _progressSentAtMs;
        private LogicalPeerId _admittedPeer;

        private static TrustedProposalIdentity CreateAcceptedAuthority(
            ClientAdmission admission)
        {
            string peer = admission.Peer.Value;
            return new TrustedProposalIdentity(
                admission.Peer,
                new ConnectionBinding(
                    AuthorityConnectionPrefix + peer,
                    admission.LeaseBinding.LeaseBindingId,
                    admission.LeaseBinding.ConnectionGeneration,
                    peer));
        }

        private ClientHandshakeDisposition Terminal()
        {
            _projections.Terminate();
            _state = ClientHandshakeState.Terminal;
            return ClientHandshakeDisposition.Terminal;
        }
    }
}
