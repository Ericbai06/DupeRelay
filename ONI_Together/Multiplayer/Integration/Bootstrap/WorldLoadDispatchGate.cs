using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public enum WorldLoadDispatchPhase
    {
        Quarantined = 1,
        Loading = 2,
        Live = 3,
        Terminal = 4
    }

    public enum GateDispatchStatus
    {
        Applied = 1,
        Quarantined = 2,
        Rejected = 3,
        Terminal = 4
    }

    public sealed class WorldLoadDispatchGate :
        IHostWorldLifecycleActivationPort,
        ISessionDispatchTerminationPort
    {
        private readonly object _gate = new object();
        private readonly HostAuthoritySessionSlot _host;
        private readonly IClientCommandPlane _client;
        private readonly IProductionPresentationPort _presentation;
        private readonly NativeMutationGate _mutations;
        private readonly WorldLoadLifecycleStateMachine _lifecycle;
        private WorldLoadDispatchPhase _phase = WorldLoadDispatchPhase.Quarantined;
        private CanonicalEpochGeneration? _generation;
        private bool _hostActivationReserved;
        private bool _worldAvailable;

        public WorldLoadDispatchGate(
            MultiplayerCommandPlanes planes,
            NativeMutationGate mutations,
            WorldLoadLifecycleStateMachine lifecycle)
        {
            if (planes == null)
                throw new ArgumentNullException(nameof(planes));
            _host = planes.Host;
            _client = planes.Client;
            _presentation = planes.Presentation;
            _mutations = mutations
                ?? throw new ArgumentNullException(nameof(mutations));
            _lifecycle = lifecycle
                ?? throw new ArgumentNullException(nameof(lifecycle));
        }

        public WorldLoadDispatchPhase Phase
        {
            get { lock (_gate) return _phase; }
        }

        /// <summary>
        /// Whether a colony is loaded in this process right now.
        /// </summary>
        /// <remarks>
        /// A fact about the world, not about a session. It lives on this gate
        /// only because the gate is what the host precondition reads, and
        /// session teardown used to clear it -- so ending a session made the
        /// still-loaded colony invisible and "host the world you already have
        /// open" answered "host requires a loaded world" for the rest of the
        /// launch. Only the world going away may clear it.
        /// </remarks>
        internal bool HasLoadedWorld
        {
            get { lock (_gate) return _worldAvailable; }
        }

        internal void MarkWorldAvailable()
        {
            lock (_gate)
            {
                if (_phase != WorldLoadDispatchPhase.Terminal)
                    _worldAvailable = true;
            }
        }

        /// <summary>The colony is being destroyed; there is no world now.</summary>
        internal void MarkWorldUnavailable()
        {
            lock (_gate) _worldAvailable = false;
        }

        internal WorldLoadDispatchStatus CaptureStatus()
        {
            lock (_gate)
                return new WorldLoadDispatchStatus(
                    _phase,
                    _generation.HasValue ? _generation.Value.Value : 0);
        }

        public GateDispatchStatus DispatchProposal(TrustedProposalIngress proposal)
        {
            lock (_gate)
            {
                if (_phase == WorldLoadDispatchPhase.Terminal)
                    return GateDispatchStatus.Terminal;
                if (_phase != WorldLoadDispatchPhase.Live)
                    return GateDispatchStatus.Quarantined;
                if (proposal == null)
                    return GateDispatchStatus.Rejected;
                if (_host.TryCommitProposal(
                        proposal, out AuthorityProposalOutcome outcome)
                    && outcome.IsAccepted)
                    return GateDispatchStatus.Applied;
                // The authority's own reason for refusing a player's action
                // exists only in this outcome; the caller sees the bare enum,
                // so a refused dig reported "Rejected" and nothing else.
                Diagnostics.ProductionLog.LogWarning(
                    "[proposal] the authority refused "
                    + proposal.Intent.ProposalId.Value + ": "
                    + DescribeRejection(outcome));
                return GateDispatchStatus.Rejected;
            }
        }

        private static string DescribeRejection(AuthorityProposalOutcome outcome)
            => outcome == null
                ? "the authority returned no outcome"
                : outcome.Rejection?.ToString() ?? "no rejection was recorded";

        internal bool CanRouteHostCanonicalBootstrapTick()
        {
            lock (_gate)
                return _phase == WorldLoadDispatchPhase.Loading
                    && _host.IsCanonicalRestoreScheduled;
        }

        public GateDispatchStatus DispatchReadyCommitted(
            AuthorityReceiveBinding binding,
            ImmutablePayload canonicalMessageBytes)
        {
            lock (_gate)
            {
                if (_phase == WorldLoadDispatchPhase.Terminal)
                    return GateDispatchStatus.Terminal;
                if (_phase != WorldLoadDispatchPhase.Loading
                    || binding == null
                    || canonicalMessageBytes == null)
                    return GateDispatchStatus.Rejected;
                if (!_client.TryReceiveReadyCommitted(
                        binding,
                        canonicalMessageBytes))
                    return EnterTerminalWithoutCallback();
                _phase = WorldLoadDispatchPhase.Live;
                return GateDispatchStatus.Applied;
            }
        }

        public GateDispatchStatus DispatchPresentation(
            IProductionPresentationMessage presentation)
        {
            if (presentation == null)
                return GateDispatchStatus.Rejected;
            if (Phase == WorldLoadDispatchPhase.Terminal)
                return GateDispatchStatus.Terminal;
            if (Phase != WorldLoadDispatchPhase.Live)
                return GateDispatchStatus.Quarantined;
            return TryApplyPresentation(
                    "production-presentation/" + presentation.GetType().FullName,
                    () => _presentation.TryPresent(presentation))
                ? GateDispatchStatus.Applied
                : GateDispatchStatus.Rejected;
        }

        internal bool TryApplyPresentation(string operationId, Func<bool> apply)
        {
            if (string.IsNullOrWhiteSpace(operationId))
                throw new ArgumentException(
                    "Presentation operation id is required.", nameof(operationId));
            if (apply == null)
                throw new ArgumentNullException(nameof(apply));
            lock (_gate)
            {
                if (_phase != WorldLoadDispatchPhase.Live)
                    return false;
                using IDisposable scope = _mutations.EnterPresentation(
                    new PresentationMutationContext(operationId));
                return apply();
            }
        }

        public void FailClosed()
        {
            lock (_gate)
                _phase = WorldLoadDispatchPhase.Terminal;
        }

        public void TerminateDispatch() => FailClosed();

        public bool TryReserveNonReentrant(
            HostWorldActivationProof proof,
            out IHostWorldActivationReservation reservation)
        {
            lock (_gate)
            {
                reservation = null;
                if (proof == null || _phase != WorldLoadDispatchPhase.Loading
                    || _hostActivationReserved
                    || !_generation.HasValue
                    || proof.CanonicalGeneration != _generation.Value)
                    return false;
                _hostActivationReserved = true;
                reservation = new HostActivationReservation(
                    this,
                    proof.CanonicalGeneration);
                return true;
            }
        }

        internal void BindHostGeneration(CanonicalEpochGeneration canonicalGeneration)
        {
            lock (_gate)
            {
                if (_phase != WorldLoadDispatchPhase.Quarantined)
                    throw new InvalidOperationException("World dispatch gate is not available for a host generation.");
                _generation = canonicalGeneration;
                _phase = WorldLoadDispatchPhase.Loading;
            }
        }

        internal void BindClientGeneration(CanonicalEpochGeneration canonicalGeneration)
            => BindHostGeneration(canonicalGeneration);

        internal void ResetSession()
        {
            lock (_gate)
            {
                _phase = WorldLoadDispatchPhase.Quarantined;
                _generation = null;
                _hostActivationReserved = false;
                // _worldAvailable deliberately survives: see HasLoadedWorld.
            }
            // The shared lifecycle outlives the session that drove it. A host
            // hands it back through its own fence; a client's fence is thrown
            // away with the session, so without this the machine stays
            // Completed and the next join never gets to begin.
            _lifecycle.ResetTerminalAfterSessionTeardown();
        }

        private GateDispatchStatus EnterTerminalWithoutCallback()
        {
            _phase = WorldLoadDispatchPhase.Terminal;
            return GateDispatchStatus.Terminal;
        }

        private void PublishHostActivation(CanonicalEpochGeneration canonicalGeneration)
        {
            lock (_gate)
            {
                if (!_hostActivationReserved || _phase != WorldLoadDispatchPhase.Loading
                    || !_generation.HasValue
                    || _generation.Value != canonicalGeneration)
                    throw new InvalidOperationException("Host world activation reservation is stale.");
                _phase = WorldLoadDispatchPhase.Live;
                _hostActivationReserved = false;
            }
        }

        private void ReleaseHostActivation(CanonicalEpochGeneration canonicalGeneration)
        {
            lock (_gate)
                if (_phase == WorldLoadDispatchPhase.Loading
                    && _generation.HasValue
                    && _generation.Value == canonicalGeneration)
                    _hostActivationReserved = false;
        }

        private sealed class HostActivationReservation : IHostWorldActivationReservation
        {
            private WorldLoadDispatchGate _owner;
            private readonly CanonicalEpochGeneration _generation;
            private bool _published;

            internal HostActivationReservation(
                WorldLoadDispatchGate owner,
                CanonicalEpochGeneration generation)
            {
                _owner = owner;
                _generation = generation;
            }

            public void PublishActivatedWithoutCallbacksOrFailure()
            {
                if (_owner == null || _published)
                    throw new InvalidOperationException("Host world activation reservation is unavailable.");
                _owner.PublishHostActivation(_generation);
                _published = true;
            }

            public void Dispose()
            {
                WorldLoadDispatchGate owner = _owner;
                _owner = null;
                if (!_published) owner?.ReleaseHostActivation(_generation);
            }
        }
    }
}
