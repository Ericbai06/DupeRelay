using System;
using System.Globalization;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public enum SessionControlIngressStatus
    {
        Not = 1,
        Applied = 2,
        Rejected = 3,
        Terminal = 4
    }

    public interface ISessionControlIngress
    {
        SessionControlIngressStatus TryReceive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source);

        bool TryStartHello(ClientHello hello);

        /// <summary>
        /// Offers this client's pace to the host; rate-limited internally and
        /// safe to call every frame.
        /// </summary>
        void PumpClientProgress(int pendingTickCount, long frameTimeMicroseconds);

        bool InvalidateClient(ConnectionGeneration connectionGeneration);
        void TerminateClient();

        /// <summary>
        /// Sends the authority's refusal of one proposal back to the peer that
        /// submitted it. Host side; false when it could not be delivered.
        /// </summary>
        /// <remarks>
        /// A refusal is a domain outcome and belongs at the origin of the
        /// action. Before this it lived only in the host's log, so a player on
        /// a client machine whose proposal the authority rejected saw the
        /// action simply not happen -- reproduced with a priority value the
        /// host refused as invalid, where the client logged nothing beyond the
        /// generic bridge acknowledgement.
        /// </remarks>
        bool TryReportProposalRefusal(
            TrustedTransportIdentity submitter,
            AuthorityProposalRefusal refusal);
    }

    public sealed class SessionControlCodecs
    {
        internal ClientHelloCodec Hello { get; }
        internal ClientAdmissionCodec Admission { get; }

        /// <summary>
        /// Derived from the hello's bounds rather than injected, so composition
        /// keeps one schema for the whole session-control family by construction.
        /// </summary>
        internal ClientAdmissionRefusalCodec Refusal { get; }

        /// <summary>Same schema family as the rest, by construction.</summary>
        internal ClientProgressReportCodec Progress { get; }

        /// <summary>Same schema family as the rest, by construction.</summary>
        internal AuthorityProposalRefusalCodec ProposalRefusal { get; }

        public SessionControlCodecs(
            ClientHelloCodec hello,
            ClientAdmissionCodec admission)
        {
            Hello = hello ?? throw new ArgumentNullException(nameof(hello));
            Admission = admission ?? throw new ArgumentNullException(nameof(admission));
            Refusal = new ClientAdmissionRefusalCodec(
                Hello.SchemaVersion, Hello.MaximumMessageBytes);
            Progress = new ClientProgressReportCodec(
                Hello.SchemaVersion, Hello.MaximumMessageBytes);
            ProposalRefusal = new AuthorityProposalRefusalCodec(
                Hello.SchemaVersion, Hello.MaximumMessageBytes);
        }
    }

    public sealed class HostControlIngressPorts
    {
        internal ITrustedTransportBindingResolver Bindings { get; }
        internal IAdmissionConnectionPromotion Promotions { get; }
        internal IHostSessionAdmissionPort Admissions { get; }
        internal IHostSnapshotTransferTransportPort SnapshotTransfer { get; }

        public HostControlIngressPorts(
            ITrustedTransportBindingResolver bindings,
            IAdmissionConnectionPromotion promotions,
            IHostSessionAdmissionPort admissions,
            IHostSnapshotTransferTransportPort snapshotTransfer)
        {
            Bindings = bindings ?? throw new ArgumentNullException(nameof(bindings));
            Promotions = promotions
                ?? throw new ArgumentNullException(nameof(promotions));
            Admissions = admissions
                ?? throw new ArgumentNullException(nameof(admissions));
            SnapshotTransfer = snapshotTransfer
                ?? throw new ArgumentNullException(nameof(snapshotTransfer));
        }
    }

    public sealed class ControlTransportDrivers
    {
        internal IHostSessionControlTransportPort Host { get; }
        internal ClientHandshakeDriver Client { get; }
        internal IClientSnapshotTransferIngress ClientSnapshotTransfer { get; }

        public ControlTransportDrivers(
            IHostSessionControlTransportPort host,
            ClientHandshakeDriver client,
            IClientSnapshotTransferIngress clientSnapshotTransfer)
        {
            Host = host ?? throw new ArgumentNullException(nameof(host));
            Client = client ?? throw new ArgumentNullException(nameof(client));
            ClientSnapshotTransfer = clientSnapshotTransfer
                ?? throw new ArgumentNullException(nameof(clientSnapshotTransfer));
        }
    }

    public sealed partial class SessionControlIngress : ISessionControlIngress
    {
        private const int SessionControlMagic = 0x53503331;
        private readonly ClientHelloCodec _helloCodec;
        private readonly ClientAdmissionCodec _admissionCodec;
        private readonly ClientAdmissionRefusalCodec _refusalCodec;
        private readonly ClientProgressReportCodec _progressCodec;
        private readonly AuthorityProposalRefusalCodec _proposalRefusalCodec;
        private readonly ITrustedTransportBindingResolver _bindings;
        private readonly IAdmissionConnectionPromotion _promotions;
        private readonly IHostSessionAdmissionPort _hostAdmissions;
        private readonly IHostSessionControlTransportPort _hostTransport;
        private readonly IHostSnapshotTransferTransportPort _hostSnapshotTransfer;
        private readonly ClientHandshakeDriver _client;
        private readonly IClientSnapshotTransferIngress _clientSnapshotTransfer;

        public SessionControlIngress(
            SessionControlCodecs codecs,
            HostControlIngressPorts host,
            ControlTransportDrivers drivers)
        {
            if (codecs == null) throw new ArgumentNullException(nameof(codecs));
            if (host == null) throw new ArgumentNullException(nameof(host));
            if (drivers == null) throw new ArgumentNullException(nameof(drivers));
            _helloCodec = codecs.Hello;
            _admissionCodec = codecs.Admission;
            _refusalCodec = codecs.Refusal;
            _progressCodec = codecs.Progress;
            _proposalRefusalCodec = codecs.ProposalRefusal;
            _bindings = host.Bindings;
            _promotions = host.Promotions;
            _hostAdmissions = host.Admissions;
            _hostSnapshotTransfer = host.SnapshotTransfer;
            _hostTransport = drivers.Host;
            _client = drivers.Client;
            _clientSnapshotTransfer = drivers.ClientSnapshotTransfer;
        }

        public void PumpClientProgress(
            int pendingTickCount,
            long frameTimeMicroseconds)
            => _client.PumpProgress(pendingTickCount, frameTimeMicroseconds);

        public SessionControlIngressStatus TryReceive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source)
        {
            if (canonicalBytes == null || source == null)
                return SessionControlIngressStatus.Rejected;
            if (PhysicalGridCorrectionCodec.HasMagic(canonicalBytes))
                return PhysicalGridCorrectionRuntime.Active?.Receive(canonicalBytes, source)
                    ?? SessionControlIngressStatus.Rejected;
            if (SnapshotTransferCodec.HasMagic(canonicalBytes))
                return _clientSnapshotTransfer.TryReceiveSnapshot(
                    canonicalBytes, source);
            if (!HasMagic(canonicalBytes))
                return SessionControlIngressStatus.Not;
            if (_helloCodec.TryDecode(canonicalBytes, out ClientHello hello, out _))
                return HandleHello(hello, source);
            if (_admissionCodec.TryDecode(
                    canonicalBytes, out ClientAdmission admission, out _))
            {
                SessionControlIngressStatus admitted =
                    Map(_client.TryAcceptAdmission(admission, source));
                if (admitted != SessionControlIngressStatus.Applied)
                {
                    ProductionLog.LogWarning(
                        "[session-control] admission was not applied: " + admitted
                        + " from " + Describe(source));
                    return admitted;
                }
                // The transfer may already have reassembled while this admission
                // was still in flight.
                return _clientSnapshotTransfer.TryFlushPending();
            }
            if (_refusalCodec.TryDecode(
                    canonicalBytes, out ClientAdmissionRefusal refusal, out _))
                return HandleRefusal(refusal, source);
            if (_progressCodec.TryDecode(
                    canonicalBytes, out ClientProgressReport progress, out _))
                return HandleProgress(progress, source);
            if (_proposalRefusalCodec.TryDecode(
                    canonicalBytes,
                    out AuthorityProposalRefusal proposalRefusal,
                    out _))
                return HandleProposalRefusal(proposalRefusal, source);
            ProductionLog.LogWarning(
                "[session-control] a framed message carried the session control"
                + " magic but matched no codec, from " + Describe(source));
            return SessionControlIngressStatus.Terminal;
        }

        /// <summary>
        /// Takes a live client's pace report, from that client only.
        /// </summary>
        /// <remarks>
        /// A peer must not be able to report on another peer's behalf: claiming
        /// someone is drowning would stop the world for everyone, and claiming
        /// they are keeping up would remove the protection. The authenticated
        /// sender is the only peer this report may describe.
        /// </remarks>
        private SessionControlIngressStatus HandleProgress(
            ClientProgressReport progress,
            TrustedTransportIdentity source)
        {
            if (!string.Equals(
                    progress.Peer.Value,
                    source.AuthenticatedSenderId.ToString(
                        CultureInfo.InvariantCulture),
                    StringComparison.Ordinal))
            {
                ProductionLog.LogWarning(
                    "[peer-pace] a progress report named " + progress.Peer.Value
                    + " but arrived from " + Describe(source) + "; ignoring.");
                return SessionControlIngressStatus.Rejected;
            }
            _hostAdmissions.RecordPeerProgress(progress);
            return SessionControlIngressStatus.Applied;
        }

        private SessionControlIngressStatus HandleRefusal(
            ClientAdmissionRefusal refusal,
            TrustedTransportIdentity source)
        {
            // Only the host refuses. Without this a peer could hand another
            // peer's client a refusal and end its session.
            if (!source.SenderIsHost)
            {
                ProductionLog.LogWarning(
                    "[session-control] a refusal was ignored because it did not"
                    + " come from the host, " + Describe(source));
                return SessionControlIngressStatus.Rejected;
            }
            ProductionLog.LogError(
                "[session-control] the host refused this join: " + refusal.Reason);
            // Keeps the reason rather than only ending the handshake: the pump
            // reads it back and fails the join with it, which is the difference
            // between "wrong password" and thirty seconds of nothing.
            _client.TerminateRefused(refusal.Reason);
            // Applied, not Terminal. A refusal is a message this client asked
            // for, decoded and acted on -- Terminal is for a peer that broke
            // the protocol, and it makes the root fail the world-load gate and
            // the transport report NativeIngressTerminal. That cause latched
            // first and the joiner was told its carrier died when what actually
            // happened was that its password was wrong. The session still ends,
            // one frame later, through the handshake pump that carries the
            // reason with it.
            return SessionControlIngressStatus.Applied;
        }

        /// <summary>
        /// Reports at the origin that the authority refused this machine's own
        /// proposal.
        /// </summary>
        /// <remarks>
        /// Only the host refuses, so a peer cannot use this to invent refusals
        /// for another peer's actions. It is Applied either way: this is a
        /// message the client asked for by proposing, fully handled here, and
        /// nothing about the session is wrong because one arrived.
        /// </remarks>
        private SessionControlIngressStatus HandleProposalRefusal(
            AuthorityProposalRefusal refusal,
            TrustedTransportIdentity source)
        {
            if (!source.SenderIsHost)
            {
                ProductionLog.LogWarning(
                    "[proposal] a refusal was ignored because it did not come"
                    + " from the host, " + Describe(source));
                return SessionControlIngressStatus.Rejected;
            }
            ProductionLog.LogWarning(
                "[proposal] the authority refused this machine's "
                + refusal.ProposalId + " (" + refusal.CausalKey + "): "
                + refusal.Reason);
            // And somewhere a reader that is not a human tailing Player.log can
            // find it. A submitter waiting on this proposal has its verdict the
            // moment this returns; without the ledger it waits out its own
            // timeout and reports silence instead of the reason.
            ProposalRefusalLedger.Record(refusal);
            return SessionControlIngressStatus.Applied;
        }

        public bool TryReportProposalRefusal(
            TrustedTransportIdentity submitter,
            AuthorityProposalRefusal refusal)
        {
            if (submitter == null || refusal == null) return false;
            try
            {
                return _bindings.TryResolveHostPeer(
                        submitter, out TrustedTransportBinding peer)
                    && peer != null
                    && _hostTransport.TrySendRefusal(
                        peer, _proposalRefusalCodec.Encode(refusal));
            }
            catch (Exception error)
            {
                // A refusal that cannot be delivered must not take the host
                // down. It is already in the host's own log, and the proposal
                // was refused whether or not its author ever hears about it.
                ProductionLog.LogWarning(
                    "[proposal] the refusal could not be sent to "
                    + Describe(submitter) + ": " + error.Message);
                return false;
            }
        }

        private void SendRefusal(TrustedTransportBinding peer, string reason)
        {
            try
            {
                if (!_hostTransport.TrySendRefusal(
                        peer,
                        _refusalCodec.Encode(new ClientAdmissionRefusal(
                            string.IsNullOrWhiteSpace(reason)
                                ? "the host refused this join."
                                : reason))))
                    ProductionLog.LogWarning(
                        "[session-control] the refusal could not be sent to "
                        + Describe(peer.Source) + "; it will time out instead.");
            }
            catch (Exception error)
            {
                // A refusal that cannot be delivered must not take the host
                // down -- the joiner still has its own admission deadline.
                ProductionLog.LogWarning(
                    "[session-control] the refusal could not be encoded for "
                    + Describe(peer.Source) + ": " + error.Message);
            }
        }

        private static string Describe(TrustedTransportIdentity source)
            => source == null
                ? "<no identity>"
                : "sender=" + source.AuthenticatedSenderId
                    + " senderIsHost=" + source.SenderIsHost
                    + " connectionGeneration=" + source.ConnectionGeneration
                    + " sessionEpoch=" + source.SessionEpoch;

        public bool TryStartHello(ClientHello hello)
            => _client.TryStartHello(hello);


        public bool InvalidateClient(ConnectionGeneration connectionGeneration)
            => _client.Invalidate(connectionGeneration);

        public void TerminateClient() => _client.Terminate();

        private SessionControlIngressStatus HandleHello(
            ClientHello hello,
            TrustedTransportIdentity source)
        {
            if (source.SenderIsHost)
            {
                ProductionLog.LogWarning(
                    "[session-control] hello rejected: the sender is marked as the"
                    + " host, " + Describe(source));
                return SessionControlIngressStatus.Rejected;
            }
            if (!_bindings.TryResolveHostPeer(source, out TrustedTransportBinding peer)
                || peer == null)
            {
                ProductionLog.LogWarning(
                    "[session-control] hello rejected: no host peer binding resolves"
                    + " for " + Describe(source));
                return SessionControlIngressStatus.Rejected;
            }
            try
            {
                var deferredAdmission = _hostAdmissions as IDeferredHostAdmissionPort;
                if (deferredAdmission != null)
                {
                    string refusal = deferredAdmission.ValidateHelloForDeferral(hello, peer);
                    if (refusal != null)
                    {
                        SendRefusal(peer, refusal);
                        return SessionControlIngressStatus.Rejected;
                    }
                }
                if (!_dispatchingDeferredHello
                    && (HasDeferredHello(peer)
                        || deferredAdmission?.ShouldDeferHello() == true))
                    return RetainDeferredHello(hello, peer);
                // Before admitting, not after: every piece of admission material
                // is derived from the served snapshot, so the re-cut has to have
                // landed by the time the material is minted.
                if (!_hostAdmissions.TryRefreshSnapshotForAdmission())
                {
                    ProductionLog.LogWarning(
                        "[session-control] hello rejected: the served world could"
                        + " not be re-cut onto the host's current state for "
                        + Describe(source));
                    SendRefusal(
                        peer,
                        ClientAdmissionRefusal.SnapshotRecutBusyReason);
                    return SessionControlIngressStatus.Rejected;
                }
                SessionControlIngressStatus published =
                    PublishAdmission(_hostAdmissions.AdmitHello(hello, peer), peer);
                ProductionLog.Log(
                    "[session-control] hello admitted: " + published
                    + " for " + Describe(source));
                return published;
            }
            catch (ArgumentException error)
            {
                ProductionLog.LogError(
                    "[session-control] hello admission threw for "
                    + Describe(source) + ": " + error);
                return SessionControlIngressStatus.Terminal;
            }
            catch (InvalidOperationException error)
            {
                ProductionLog.LogError(
                    "[session-control] hello admission threw for "
                    + Describe(source) + ": " + error);
                return SessionControlIngressStatus.Terminal;
            }
        }

        private SessionControlIngressStatus PublishAdmission(
            HostAdmissionResult result,
            TrustedTransportBinding peer)
        {
            if (result == null)
                return SessionControlIngressStatus.Terminal;
            if (result.Disposition == SessionAdmissionDisposition.Rejected)
            {
                // The refusal reason only exists here, so it is both logged and
                // answered. Dropping it left a refused joiner connected with
                // nothing to show the player and no way to tell a refusal from
                // a slow host.
                ProductionLog.LogWarning(
                    "[session-control] admission rejected for "
                    + Describe(peer.Source) + ": " + result.Detail);
                SendRefusal(peer, result.Detail);
                return SessionControlIngressStatus.Rejected;
            }
            if (result.Disposition != SessionAdmissionDisposition.Accepted
                || result.Admission == null
                || !string.Equals(
                    result.Admission.Peer.Value,
                    peer.Source.AuthenticatedSenderId.ToString(
                        CultureInfo.InvariantCulture),
                    StringComparison.Ordinal)
                || !result.Admission.LeaseBinding.Equals(
                    LeaseBinding.FromTrustedConnection(peer.Connection)))
                return SessionControlIngressStatus.Terminal;
            try
            {
                // AdmitHello has reserved the loading lease, which holds host
                // ticks. Arm the common reload before sending any admission
                // or snapshot bytes: otherwise the joiner could load alone
                // when a live peer prevents the host from reloading with it.
                if (!_hostAdmissions.TryTakeJoinPointForAdmission())
                {
                    _hostAdmissions.RetirePeer(result.Admission.Peer);
                    const string reason = ClientAdmissionRefusal.CommonReloadBusyReason;
                    ProductionLog.LogWarning(
                        "[session-control] admission deferred before snapshot transfer for "
                        + Describe(peer.Source) + ": " + reason);
                    SendRefusal(peer, reason);
                    return SessionControlIngressStatus.Rejected;
                }
                ImmutablePayload encoded = _admissionCodec.Encode(result.Admission);
                if (!_hostTransport.TrySendAdmission(peer, encoded)
                    || !_promotions.TryPromoteAcceptedHostPeer(
                        peer, result.Admission))
                {
                    return SessionControlIngressStatus.Terminal;
                }
                // A snapshot the host cannot hand over refuses that one joiner.
                // Terminating here would take the whole live session down with
                // it -- every other peer included -- for one peer's transfer.
                if (!_hostSnapshotTransfer.TrySendSnapshot(peer, result.Admission))
                {
                    ProductionLog.LogWarning(
                        "[session-control] admission refused: the world snapshot"
                        + " could not be handed to " + Describe(peer.Source) + ".");
                    SendRefusal(
                        peer,
                        "the host could not hand over the world snapshot.");
                    return SessionControlIngressStatus.Rejected;
                }
                // Opens the Ready handoff so its commit token is already in
                // flight while the joiner loads. Nothing else opens it, and
                // without it the joiner covers its tail and then waits on a
                // ReadyCommitted the host was never asked to produce.
                //
                // A refusal here is reported and not fatal. HostReadyHandoffService
                // validates the proof against the host's own execution receipt,
                // and the two cannot currently agree: it requires the proof's
                // journal commitment to equal both the journal head and the
                // receipt's required commitment, while a completed tick leaves
                // the head on its TickCompletion and the receipt on its
                // TickStart. Until that is reconciled the joiner parks with its
                // tail covered instead of taking the host down with it.
                if (!_hostAdmissions.TryPrepareReady(result.Admission))
                    ProductionLog.LogWarning(
                        "[session-control] the Ready handoff could not be"
                        + " prepared for " + Describe(peer.Source)
                        + "; this joiner will not reach gameplay.");
                return SessionControlIngressStatus.Applied;
            }
            catch (ArgumentException)
            {
                return SessionControlIngressStatus.Terminal;
            }
        }

        private static bool HasMagic(ImmutablePayload canonicalBytes)
            => canonicalBytes.StartsWith(unchecked((uint)SessionControlMagic));

        private static SessionControlIngressStatus Map(
            ClientHandshakeDisposition disposition)
        {
            return disposition switch
            {
                ClientHandshakeDisposition.Applied =>
                    SessionControlIngressStatus.Applied,
                ClientHandshakeDisposition.Rejected =>
                    SessionControlIngressStatus.Rejected,
                _ => SessionControlIngressStatus.Terminal
            };
        }
    }
}
