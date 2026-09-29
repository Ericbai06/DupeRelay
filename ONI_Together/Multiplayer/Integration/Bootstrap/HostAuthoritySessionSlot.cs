using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Simulation;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    internal sealed class HostAuthorityGenerationReservation
    {
        private readonly HostAuthoritySessionSlot _owner;
        private bool _released;

        internal CanonicalEpochGeneration CanonicalGeneration { get; }
        internal HostSessionAdmissionSlot Admissions { get; }

        internal HostAuthorityGenerationReservation(
            HostAuthoritySessionSlot owner,
            CanonicalEpochGeneration generation,
            HostSessionAdmissionSlot admissions)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            CanonicalGeneration = generation.Value > 0
                ? generation
                : throw new ArgumentOutOfRangeException(nameof(generation));
            Admissions = admissions
                ?? throw new ArgumentNullException(nameof(admissions));
        }

        internal void Commit()
            => _owner.CommitGeneration(this);

        internal void ReleaseUnpublished()
            => _owner.ReleaseUnpublishedGeneration(this);

        internal bool IsReleased => _released;

        internal void MarkReleased()
            => _released = true;
    }

    public sealed class HostAuthoritySessionSlot :
        IHostSimulationTickAuthority,
        IHostTickHoldGate,
        IHostNativeObservationCapturePort,
        IHostNativeObservationPort
    {
        private readonly object _gate = new object();
        private HostAuthorityCoordinator _coordinator;
        private IHostNativeObservationPort _observations;
        private HostAuthorityGenerationReservation _generation;
        private bool _generationCommitted;

        internal HostAuthorityGenerationReservation PrepareGeneration(
            CanonicalEpochGeneration generation,
            HostSessionAdmissionSlot admissions)
        {
            if (admissions == null)
                throw new ArgumentNullException(nameof(admissions));
            lock (_gate)
            {
                if (_generation != null || _coordinator != null)
                    throw new InvalidOperationException(
                        "A host authority generation is already reserved or bound.");
                _generation = new HostAuthorityGenerationReservation(
                    this, generation, admissions);
                _generationCommitted = false;
                return _generation;
            }
        }

        internal void CommitGeneration(
            HostAuthorityGenerationReservation reservation)
        {
            lock (_gate)
            {
                if (reservation?.IsReleased == true)
                    return;
                RequireExactGeneration(reservation);
                if (_generationCommitted)
                    throw new InvalidOperationException(
                        "The host authority generation is already committed.");
                _generationCommitted = true;
            }
        }

        internal void ReleaseUnpublishedGeneration(
            HostAuthorityGenerationReservation reservation)
        {
            lock (_gate)
            {
                // Teardown reaches this twice: the session reset clears the
                // generation, and the command plane then releases the same
                // reservation. A reservation that is already released has
                // nothing left to hand back, which is how CommitGeneration
                // above already reads it -- not a contract violation.
                if (reservation?.IsReleased == true)
                    return;
                RequireExactGeneration(reservation);
                if (_coordinator != null)
                    throw new InvalidOperationException(
                        "A published host authority generation cannot release as unpublished.");
                ClearGeneration();
            }
        }

        public void Bind(
            HostAuthorityCoordinator coordinator,
            CanonicalControlExecutionSlot controlExecution,
            IHostCanonicalSnapshotRefreshSource captures = null)
        {
            if (coordinator == null)
                throw new ArgumentNullException(nameof(coordinator));
            if (controlExecution == null)
                throw new ArgumentNullException(nameof(controlExecution));
            lock (_gate)
            {
                if (_coordinator != null)
                    throw new InvalidOperationException(
                        "A host authority session is already bound.");
                HostAuthorityGenerationReservation generation = _generation;
                if (generation == null || !_generationCommitted)
                    throw new InvalidOperationException(
                        "Host authority requires an exact committed generation reservation.");
                IHostNativeObservationPort observations = new HostNativeObservationPort(
                    coordinator,
                    coordinator);
                coordinator.BindCanonicalControlExecution(controlExecution);
                generation.Admissions.Bind(coordinator.SessionAdmission);
                generation.Admissions.BindJournalBacklog(coordinator);
                if (captures != null)
                {
                    generation.Admissions.BindSnapshotCaptures(captures);
                    // The same object answers both, and the cast is how the
                    // admission slot reaches the join point without this slot
                    // growing a second optional parameter that every caller
                    // would have to learn about.
                    if (captures is IHostCanonicalJoinPointSource joinPoints)
                        generation.Admissions.BindJoinPointSource(joinPoints);
                }
                _coordinator = coordinator;
                _observations = observations;
            }
        }

        public void Reset()
        {
            lock (_gate)
            {
                ResetCore();
            }
        }

        internal void ResetExact(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (_generation == null
                    || _generation.CanonicalGeneration != generation)
                {
                    throw new InvalidOperationException(
                        "Only the exact host authority generation may reset.");
                }
                ResetCore();
            }
        }

        public bool TryCommitProposal(
            TrustedProposalIngress proposal,
            out AuthorityProposalOutcome outcome)
        {
            lock (_gate)
            {
                outcome = _coordinator?.CommitProposal(proposal);
                return outcome != null;
            }
        }

        public HostTickBeginOutcome BeginTick(HostTickTrigger trigger)
        {
            lock (_gate)
                return RequireBound().BeginTick(trigger);
        }

        public bool ShouldHoldTicks
        {
            get
            {
                lock (_gate)
                    return RequireBound().ShouldHoldTicks;
            }
        }

        /// <summary>
        /// Null before a coordinator is bound: the pacer must not fail a tick
        /// just because nothing is hosting yet.
        /// </summary>
        public Multiplayer.Host.Simulation.HostPeerPacing ReadPeerPacing()
        {
            lock (_gate) return _coordinator?.ReadPeerPacing();
        }

        /// <summary>
        /// The bound coordinator, or null, for read-only diagnostics.
        /// </summary>
        internal HostAuthorityCoordinator ReadCoordinator()
        {
            lock (_gate) return _coordinator;
        }

        public HostTickCompletionOutcome CompleteTick(HostTickHandle handle)
        {
            lock (_gate)
                return RequireBound().CompleteTick(handle);
        }

        /// <summary>
        /// Commits the Ready handoff a joiner has acknowledged, publishing
        /// ReadyCommitted and promoting its lease to Live.
        /// </summary>
        /// <remarks>
        /// Commit acknowledges as its first step, so the ack needs no separate
        /// call. A malformed or stale ack refuses that one peer; it must not
        /// escape into the inbound pump and take the session down.
        /// </remarks>
        public bool TryCommitReady(ReadyPreparedAck acknowledgement)
        {
            if (acknowledgement == null) return false;
            HostAuthorityCoordinator coordinator;
            lock (_gate) coordinator = _coordinator;
            if (coordinator == null) return false;
            try
            {
                return coordinator.CommitReady(acknowledgement) != null;
            }
            catch (InvalidOperationException) { return false; }
            catch (ArgumentException) { return false; }
        }

        internal bool IsCanonicalLive
        {
            get
            {
                lock (_gate)
                    return RequireBound().IsCanonicalLive;
            }
        }

        internal bool IsCanonicalRestoreScheduled
        {
            get
            {
                lock (_gate)
                    return RequireBound().IsCanonicalRestoreScheduled;
            }
        }

        internal void ScheduleRestoreAfterCompletedReload(
            SnapshotGeneration snapshotGeneration,
            HostWorldReloadFence reload)
        {
            if (reload == null)
                throw new ArgumentNullException(nameof(reload));
            lock (_gate)
                RequireBound().ScheduleRestoreAfterCompletedReload(
                    snapshotGeneration, reload);
        }

        public void AbortTick(HostTickHandle handle, HostTickAbort abort)
        {
            lock (_gate)
                RequireBound().AbortTick(handle, abort);
        }

        public HostWorldActivationRecord CommitWorldActivation()
        {
            lock (_gate)
                return RequireBound().CommitHostWorldActivation();
        }

        public void Capture(HostNativeObservationCapture capture)
        {
            if (capture == null)
                throw new ArgumentNullException(nameof(capture));
            lock (_gate)
                RequireBound().Capture(capture);
        }

        public HostNativeObservationOutcome Observe(
            HostNativeObservation observation)
        {
            if (observation == null)
                throw new ArgumentNullException(nameof(observation));
            lock (_gate)
            {
                return (_observations ?? throw new InvalidOperationException(
                    "No host native observation route is bound."))
                    .Observe(observation);
            }
        }

        private HostAuthorityCoordinator RequireBound()
            => _coordinator ?? throw new InvalidOperationException(
                "No host authority session is bound.");

        private void RequireExactGeneration(
            HostAuthorityGenerationReservation reservation)
        {
            if (reservation == null)
                throw new ArgumentNullException(nameof(reservation));
            if (!ReferenceEquals(_generation, reservation))
                throw new InvalidOperationException(
                    "Only the exact host authority generation reservation may transition.");
        }

        private void ClearGeneration()
        {
            _generation?.MarkReleased();
            _generation = null;
            _generationCommitted = false;
        }

        private void ResetCore()
        {
            _coordinator?.TerminateSession();
            _coordinator = null;
            _observations = null;
            ClearGeneration();
        }
    }
}
