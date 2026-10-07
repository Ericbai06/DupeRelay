using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Host.Journal;
using ONI_Together.Multiplayer.Host.Transport;

namespace ONI_Together.Multiplayer.Host
{
    public sealed partial class HostAuthorityCoordinator
    {
        /// <summary>
        /// The canonical control commands this coordinator publishes after genesis.
        /// </summary>
        /// <remarks>
        /// There is no seam here that begins a cut. The Global Cut is made once per
        /// canonical generation, at genesis, before this coordinator exists:
        /// FreshGenesisTickTransaction publishes J1 as the CutAnchor -- a TickStart
        /// carrying the single registered ControlCut -- then J2 as its completion,
        /// captures the artifact, and hands this coordinator a HostAuthoritySeed
        /// whose cut stage is already Published. That is the order docs/rwmt/07
        /// section 7.5 fixes, down to "J1 is CutAnchor and there is no separate
        /// ControlCut frame".
        ///
        /// A public TryBeginOrAttachCut(CanonicalCutRequest) used to sit here,
        /// named in the older API sketch in docs/rwmt/05. It had no caller, and it
        /// could not acquire one: its ScheduleCutMarker appended a standalone
        /// ControlCut command frame, which is exactly the shape 7.5 forbids. What a
        /// joiner needs is not a second cut but the served snapshot re-pointed at
        /// the moment the host is in now, which is ReadSnapshotRefreshPoint plus
        /// PublishRefreshedSnapshot -- no marker journalled, no stage moved.
        ///
        /// A public ScheduleRestoreAfterReload(snapshot, generation, reload) went
        /// with it: the Continuing-phase twin of
        /// <see cref="ScheduleRestoreAfterCompletedReload"/>, also with no caller.
        /// The live host reload path drives the Completed-phase one through
        /// HostAuthoritySessionSlot, and HostAdmissionReadinessContractTests pins
        /// that route.
        /// </remarks>
        public void ScheduleRestoreAfterCompletedReload(
            SnapshotGeneration snapshotGeneration,
            HostWorldReloadFence reload)
        {
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            if (reload == null) throw new ArgumentNullException(nameof(reload));
            var handoffs = new List<AuthorityDispatchHandoff>();
            try
            {
                lock (_gate.SyncRoot)
                {
                    EnsureActive();
                    WorldLoadLifecycleState state = reload.State;
                    if (_cut.Progress.State != CanonicalCutState.Published
                        || _cut.Published == null
                        || state.Phase != WorldLoadLifecyclePhase.Completed
                        || state.Role != WorldLoadLifecycleRole.HostCanonicalReload
                        || reload.Capability == null
                        || !reload.Capability.SnapshotGeneration.HasValue
                        || reload.Capability.SnapshotGeneration.Value
                            != snapshotGeneration)
                        throw new HostAuthorityTerminalException(
                            HostAuthorityFailureCode.InvalidStateTransition,
                            "RESTORE requires the exact completed host reload artifact.");
                    CanonicalSnapshot snapshot = _cut.Published;
                    SequenceAllocation allocation = ScheduleRestoreMarker(
                        snapshot, handoffs);
                    _cut.MarkRestoreScheduled(
                        snapshot,
                        allocation.CanonicalGeneration,
                        allocation.Tick,
                        allocation.Sequence);
                }
                DispatchOutsideGate(handoffs);
            }
            catch (HostAuthorityTerminalException exception)
            {
                TerminalizeOutsideGate(exception);
                throw;
            }
        }

        /// <summary>
        /// Arms the canonical join point every peer, the host included, will
        /// round-trip the published artifact at.
        /// </summary>
        /// <remarks>
        /// Admission has already published a newly captured world. Loading that
        /// world and continuing the host's existing world are not equivalent:
        /// the save does not retain all native and managed transient state.
        /// A short interval since the previous join point therefore cannot
        /// replace this common reload with independent client loading.
        ///
        /// False means no reload was scheduled. It does not establish that an
        /// admission can safely continue without a common loaded baseline.
        ///
        /// This entry point accepts admission without existing Live peers.
        /// Rooms with Live peers use TryScheduleSharedJoinPoint, which checks
        /// the exact authenticated cohort and a hash-sealed current boundary.
        /// Its out-of-band channel delivers the same artifact to every member
        /// and closes the quorum only after their validated reload completes.
        ///
        /// On true the caller owes the host's own reload of the same artifact,
        /// and then <see cref="CloseJoinPointReloadQuorum"/>. Until that closes,
        /// the cut stage is AwaitingReloadQuorum and holds every tick.
        /// </remarks>
        public bool TryScheduleJoinPoint(
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration,
            out string refusal)
            => TryScheduleJoinPointCore(snapshot, snapshotGeneration, null, out refusal);

        private bool TryScheduleJoinPointCore(
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration,
            IReadOnlyList<HostPeerAuthorityLease> sharedPeers,
            out string refusal)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            var handoffs = new List<AuthorityDispatchHandoff>();
            try
            {
                lock (_gate.SyncRoot)
                {
                    refusal = WhyNoJoinPointLocked(snapshot, sharedPeers);
                    if (refusal.Length != 0)
                    {
                        Diagnostics.ProductionLog.Log(
                            "[join-point] not taking one: " + refusal
                            + "; no common reload was scheduled.");
                        return false;
                    }
                    SequenceAllocation allocation = ScheduleJoinPointMarker(
                        snapshot, snapshotGeneration, handoffs);
                    _cut.MarkJoinPointArmed(
                        snapshot,
                        allocation.CanonicalGeneration,
                        allocation.Tick,
                        allocation.Sequence);
                    Diagnostics.ProductionLog.Log(
                        "[join-point] armed at tick " + allocation.Tick
                        + " sequence " + allocation.Sequence
                        + " snapshotGeneration " + snapshotGeneration.Value
                        + " digest "
                        + snapshot.Manifest.NativeSaveDigest.ToHex()
                        + "; every tick is held until the reload quorum closes.");
                }
                DispatchOutsideGate(handoffs);
                return true;
            }
            catch (HostAuthorityTerminalException exception)
            {
                TerminalizeOutsideGate(exception);
                throw;
            }
        }

        /// <summary>
        /// Why this moment is not one to take a join point at, or empty.
        /// </summary>
        private string WhyNoJoinPointLocked(CanonicalSnapshot snapshot,
            IReadOnlyList<HostPeerAuthorityLease> sharedPeers)
        {
            if (_terminal) return "the host authority is terminal";
            if (!_cut.IsLive)
                return "the canonical cut is "
                    + _cut.Progress.State + " rather than Live";
            if (!ReferenceEquals(snapshot, _cut.Published))
                return "the artifact offered is not the one the cut published";
            if (sharedPeers != null)
                return IsExactSharedReloadCohort(sharedPeers) ? string.Empty
                    : "the current-cut reload cohort or sealed boundary changed";
            foreach (HostPeerAuthorityLease lease in _leases.Snapshot())
                if (lease.Stage == HostPeerLeaseStage.Live)
                    return "peer " + lease.Peer.Value + " is already live and"
                        + " requires the authenticated shared reload channel";
            return string.Empty;
        }

        /// <summary>
        /// Closes the quorum and releases the one tick the join point named.
        /// </summary>
        public void CloseJoinPointReloadQuorum()
        {
            try
            {
                lock (_gate.SyncRoot)
                {
                    EnsureActive();
                    _cut.ReloadQuorumClosed();
                }
                Diagnostics.ProductionLog.Log(
                    "[join-point] the reload quorum closed; the join-point tick"
                    + " may now start.");
            }
            catch (HostAuthorityTerminalException exception)
            {
                TerminalizeOutsideGate(exception);
                throw;
            }
        }

        private SequenceAllocation ScheduleJoinPointMarker(
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration,
            ICollection<AuthorityDispatchHandoff> handoffs)
        {
            SequenceAllocation allocation = _sequencer.Preview(
                _scheduler.EarliestAdmissionTick);
            CanonicalSnapshotManifest manifest = snapshot.Manifest;
            CommitControlCommand(
                ControlCommandContracts.JoinPointRegistrationId,
                ControlCommandContracts.JoinPointKind,
                new CanonicalJoinPointPayload(
                    new CanonicalJoinPointIdentity(
                        manifest.SnapshotId,
                        allocation.CanonicalGeneration,
                        allocation.Tick,
                        allocation.Sequence,
                        snapshotGeneration,
                        // The bytes, named by their own digest. This is what
                        // makes "every peer loaded the same artifact"
                        // checkable rather than assumed, and it is only
                        // knowable because the artifact is cut before the frame
                        // that names it -- which is why the reload comes first.
                        manifest.NativeSaveDigest,
                        _configuration.ProtocolVersion,
                        manifest.GameBuildId)),
                allocation,
                "control-joinpoint:" + manifest.SnapshotId + "#" + allocation.Tick,
                handoffs);
            _scheduler.FenceAdmissionsAfter(allocation.Tick);
            return allocation;
        }

        private SequenceAllocation ScheduleRestoreMarker(
            CanonicalSnapshot snapshot,
            ICollection<AuthorityDispatchHandoff> handoffs)
        {
            SequenceAllocation allocation = _sequencer.Preview(
                _scheduler.EarliestAdmissionTick);
            CommitControlCommand(
                ControlCommandContracts.RestoreRegistrationId,
                ControlCommandContracts.RestoreKind,
                new CanonicalRestorePayload(
                    _cut.Plan.Identity,
                    snapshot.Manifest.PrefixAnchor.PrefixCommitment),
                allocation,
                "control-restore:" + snapshot.Manifest.SnapshotId,
                handoffs);
            _scheduler.FenceAdmissionsAfter(allocation.Tick);
            return allocation;
        }

        private AuthorityFrameSubmission CommitControlCommand(
            RegistryId registrationId,
            CommandKind expectedKind,
            ICommandPayload payload,
            SequenceAllocation allocation,
            string causalKey,
            ICollection<AuthorityDispatchHandoff> handoffs)
        {
            if (!_configuration.Registry.TryGet(
                    registrationId,
                    out ISyncRegistration registration)
                || registration.Kind != expectedKind
                || registration.Scope != CommandScope.Global
                || registration.AuthorityPolicy != AuthorityPolicy.ControlPlane)
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.InvalidStateTransition,
                    "Canonical control registration is absent or mismatched.");
            ImmutablePayload encoded = registration.EncodePayload(payload);
            var command = new ONIScheduledCommand(
                _configuration.ProtocolVersion,
                allocation.CanonicalGeneration,
                allocation.Tick,
                allocation.Sequence,
                registration.Kind,
                CommandScope.Global,
                SyncTargetId.Global(),
                LogicalPeerId.HostSystem,
                causalKey,
                encoded,
                registration.Id);
            AuthorityFrameSubmission submission = _frames.CreateCommand(
                command,
                _configuration.Codecs.Command.Encode(
                    command, _configuration.Registry));
            PublishCommandPlan(
                new AuthorityPlanReservationTransaction(),
                new[] { submission },
                new[] { allocation },
                new[] { command },
                handoffs);
            return submission;
        }
    }
}
