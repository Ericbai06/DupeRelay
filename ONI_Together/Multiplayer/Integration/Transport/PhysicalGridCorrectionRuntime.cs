using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    // One transport incarnation owns one pending repair. All work is pumped on
    // the game thread, after completion and before the next native plan arms.
    public sealed class PhysicalGridCorrectionRuntime
    {
        public static PhysicalGridCorrectionRuntime Active { get; private set; }
        private readonly INativeCarrierDirectory _carriers;
        private readonly INativeTransportSender _sender;
        private readonly IAuthenticatedTransportDirectory _authenticated;
        private readonly ITrustedTransportBindingResolver _bindings;
        private readonly Func<IPhysicalGridCorrectionPort> _ports;
        private PhysicalGridRecoveryCoordinator _pending;
        private GridSealIdentity _identity;
        private PhysicalGridCorrectionMessage _response;
        private long _started;
        private string _attemptId;
        private CanonicalEpochGeneration? _generation;
        private TrustedTransportIdentity _requestHostIdentity;
        private object _requestHostConnection;
        public const int TimeoutSeconds = 10;
        public PhysicalGridCorrectionRuntime(INativeCarrierDirectory carriers, INativeTransportSender sender,
            ITrustedTransportBindingResolver bindings, Func<IPhysicalGridCorrectionPort> ports = null)
        {
            _carriers = carriers ?? throw new ArgumentNullException(nameof(carriers));
            _authenticated = carriers as IAuthenticatedTransportDirectory
                ?? throw new ArgumentException("Correction requires an authenticated transport directory.", nameof(carriers));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
            _bindings = bindings ?? throw new ArgumentNullException(nameof(bindings));
            _ports = ports ?? (() => new UnsupportedNativeGridCorrectionPort());
        }
        internal static void Activate(PhysicalGridCorrectionRuntime runtime, CanonicalEpochGeneration generation)
        {
            if (Active != null && !ReferenceEquals(Active, runtime)) Active.RetireGeneration();
            runtime.StartGeneration(generation); Active = runtime;
        }
        public void StartGeneration(CanonicalEpochGeneration generation)
        {
            CancelPending(); _generation = generation;
        }
        public void RetireGeneration()
        {
            CancelPending(); _generation = null;
            if (ReferenceEquals(Active, this)) Active = null;
        }
        public void CarrierRetired(INativeCarrierDirectory directory, TrustedTransportIdentity identity)
        {
            if (ReferenceEquals(_carriers, directory) && _requestHostIdentity != null && SameConnection(identity, _requestHostIdentity)) CancelPending();
        }
        public void DirectoryRetired(INativeCarrierDirectory directory)
        {
            if (ReferenceEquals(_carriers, directory)) CancelPending();
        }
        private void CancelPending()
        {
            if (_attemptId != null) RecordMetric("correction-failure");
            _pending = null; _response = null; _attemptId = null; _requestHostIdentity = null; _requestHostConnection = null;
        }
        private bool RequestHostIsCurrent()
            => _requestHostIdentity != null && _carriers.TryResolveClientHostCarrier(out var carrier)
                && SameConnection(carrier.Identity, _requestHostIdentity) && ReferenceEquals(carrier.Connection, _requestHostConnection)
                && _authenticated.TryResolveClientHost(out var authenticated) && SameConnection(authenticated.Identity, _requestHostIdentity)
                && ReferenceEquals(authenticated.Connection, _requestHostConnection);
        public static StateHashSeal FindSeal(CanonicalEpochGeneration generation, long tick, long sequence)
            => StateHashCollector.CaptureRecentSeals().LastOrDefault(x => x.CanonicalGeneration == generation && x.Tick == tick
                && x.LastExecutedSequence == sequence && x.Phase == StateHashSealPhase.PostExecution);
        public ClientStepResult Begin(TickCompletionFrame completion)
        {
            var identity = new GridSealIdentity(completion.CanonicalGeneration, completion.Tick, completion.LastExecutedSequence, StateHashSealPhase.PostExecution);
            if (_generation != identity.Generation) return Fallback("Grid request does not belong to the active generation.");
            if (_pending != null)
                return _identity.Equals(identity) ? ClientStepResult.Of(ClientStepStatus.Waiting) : Fallback("A different grid recovery is already pending.");
            _identity = identity; _attemptId = Guid.NewGuid().ToString("N");
            RecordMetric("correction-attempt");
            var local = FindSeal(identity.Generation, identity.Tick, identity.Sequence); var authority = completion.CorrectionSeal;
            if (local?.PhysicalGridManifest == null || authority?.PhysicalGridManifest == null)
                return Fallback("Grid manifests are unavailable at this boundary.");
            var localDomains = local.Entries.ToDictionary(x => x.ContributorId, x => x.Digest, StringComparer.Ordinal);
            var changed = authority.Entries.Where(x => !localDomains.TryGetValue(x.ContributorId, out var digest) || !digest.Equals(x.Digest)).Select(x => x.ContributorId).ToArray();
            if (localDomains.Count != authority.Entries.Count || changed.Length == 0 || changed.Any(x => x != "native.physical-grid/v1"))
                return Fallback("Divergence includes an unsupported domain: " + string.Join(",", changed));
            try
            {
                _pending = new PhysicalGridRecoveryCoordinator(_ports()); _identity = identity;
                _pending.Compare(local.PhysicalGridManifest, authority.PhysicalGridManifest);
                if (_pending.CanAdvance) return Fallback("Combined digest differs without a mismatched grid chunk.");
                ProductionLog.LogWarning("[grid-correction] generation=" + identity.Generation.Value + " tick=" + identity.Tick
                    + " chunks=" + string.Join(",", _pending.RequestedChunks));
                _started = Stopwatch.GetTimestamp();
                if (!_carriers.TryResolveClientHostCarrier(out var host)
                    || !_bindings.TryResolveClientHost(host.Identity, out _)
                    || !_authenticated.TryResolveClientHost(out var authenticatedHost)
                    || !SameConnection(host.Identity, authenticatedHost.Identity)
                    || !ReferenceEquals(host.Connection, authenticatedHost.Connection))
                    return Fallback("No exact authenticated host carrier is available.");
                _requestHostIdentity = host.Identity; _requestHostConnection = host.Connection;
                if (!Send(host, new PhysicalGridCorrectionMessage(identity, _pending.RequestedChunks)))
                    return Fallback("The authenticated grid request could not be sent.");
                return ClientStepResult.Of(ClientStepStatus.Waiting);
            }
            catch (Exception error) { return Fallback("Grid recovery setup failed: " + error.Message); }
        }
        public ClientStepResult Pump(GridSealIdentity identity, out bool corrected)
        {
            corrected = false;
            if (_generation != identity.Generation || !RequestHostIsCurrent()) return Fallback("The requesting host carrier or generation retired before grid application.");
            if (_pending == null || !_identity.Equals(identity)) return Fallback("No exact pending grid recovery.");
            if (_response == null)
                return (Stopwatch.GetTimestamp() - _started) / (double)Stopwatch.Frequency >= TimeoutSeconds
                    ? Fallback("Grid response timeout.") : ClientStepResult.Of(ClientStepStatus.Waiting);
            var response = _response; _response = null;
            if (!response.Available) return Fallback("The host no longer retains the requested grid boundary.");
            var pending = _pending; var attempt = _attemptId; var generation = _generation;
            bool applied = pending.Apply(response.Patches, out string reason);
            // An exact native port may call back into world/carrier retirement.
            // Its readback verdict cannot reopen a transaction that was retired
            // while application was in progress.
            if (!ReferenceEquals(_pending, pending) || _generation != generation
                || !string.Equals(_attemptId, attempt, StringComparison.Ordinal) || !RequestHostIsCurrent())
                return Fallback("Grid recovery retired or changed during native application.");
            if (!applied) return Fallback(reason ?? "Grid write or readback failed.");
            corrected = true; _pending = null;
            ProductionLog.Log("[grid-correction] applied generation=" + identity.Generation.Value + " tick=" + identity.Tick);
            return ClientStepResult.Of(ClientStepStatus.Ready);
        }
        public void ConfirmVerified() { if (_attemptId != null) { RecordMetric("correction-success"); _attemptId = null; } }
        public ClientStepResult VerificationFailed(string reason) => Fallback(reason);
        public SessionControlIngressStatus Receive(ImmutablePayload bytes, TrustedTransportIdentity source)
        {
            if (!PhysicalGridCorrectionCodec.TryDecode(bytes, out var message)) return SessionControlIngressStatus.Rejected;
            if (_generation != message.Identity.Generation || message.Identity.Phase != StateHashSealPhase.PostExecution) return SessionControlIngressStatus.Rejected;
            if (message.IsRequest)
            {
                if (!_authenticated.TryResolveHostPeer(source, out _) || !_bindings.TryResolveHostPeer(source, out _) || !_carriers.TryResolveHostPeerCarrier(source, out var peer)) return SessionControlIngressStatus.Rejected;
                // A peer may request only the active generation, never retired
                // worlds still visible in an evidence ring.
                if (StateHashCollector.RecentSealGeneration != message.Identity.Generation) return SessionControlIngressStatus.Rejected;
                bool available = StateHashCollector.TryCreatePhysicalGridPatches(message.Identity, message.Indices, out var patches);
                return Send(peer, new PhysicalGridCorrectionMessage(message.Identity, available, patches))
                    ? SessionControlIngressStatus.Applied : SessionControlIngressStatus.Rejected;
            }
            if (!RequestHostIsCurrent() || _requestHostIdentity == null || !SameConnection(source, _requestHostIdentity)
                || !_authenticated.TryResolveClientHost(out var authenticatedHost)
                || !SameConnection(source, authenticatedHost.Identity) || !_bindings.TryResolveClientHost(source, out _) || _pending == null || !_identity.Equals(message.Identity)) return SessionControlIngressStatus.Rejected;
            if (_response != null) return SessionControlIngressStatus.Rejected;
            _response = message; return SessionControlIngressStatus.Applied;
        }
        private static bool SameConnection(TrustedTransportIdentity left, TrustedTransportIdentity right)
            => left.AuthenticatedSenderId == right.AuthenticatedSenderId && left.SenderIsHost == right.SenderIsHost
                && left.ConnectionGeneration == right.ConnectionGeneration && left.SessionEpoch == right.SessionEpoch;
        private bool Send(NativeTransportCarrier carrier, PhysicalGridCorrectionMessage message)
            => _sender.TrySend(carrier, new WirePayload(WirePayloadCategory.SessionControl, PhysicalGridCorrectionCodec.Encode(message))) == NativeTransportSendResult.Published;
        private ClientStepResult Fallback(string reason)
        {
            _pending = null; _response = null; _requestHostIdentity = null; _requestHostConnection = null;
            if (_attemptId != null) { RecordMetric("correction-failure"); _attemptId = null; }
            ProductionLog.LogWarning("[grid-correction] snapshot-required reason=" + reason);
            // The existing terminal recovery owner invokes the validated full
            // snapshot path. Unsupported native writes must never silently pass.
            return ClientStepResult.Terminal(ClientFailureCode.StateHashMismatch, "Full snapshot required: " + reason);
        }
        private void RecordMetric(string kind)
            => GridRecoveryEvents.Record(kind, "physical-grid", _identity.Tick,
                _identity.Generation.Value, "PostExecution", _attemptId);
        private sealed class UnsupportedNativeGridCorrectionPort : IPhysicalGridCorrectionPort
        {
            public bool TryApplyAtBoundary(GridSealIdentity identity, IReadOnlyList<GridChunkPatch> patches, out string reason)
            { reason = "Native exact-write capability is unavailable: dense Grid readback trails the worker frame, and no atomic native frame transaction is verified."; return false; }
            public PhysicalGridSnapshot CaptureAtBoundary(GridSealIdentity identity) => throw new NotSupportedException("No verified native frame transaction.");
        }
    }
}
