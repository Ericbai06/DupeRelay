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
        public bool TryBeginOrAttachCut(
            CanonicalCutRequest request,
            out CanonicalSnapshot snapshot)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            snapshot = null;
            CanonicalCutPlan plan;
            var handoffs = new List<AuthorityDispatchHandoff>();
            bool scheduled = false;
            try
            {
                lock (_gate.SyncRoot)
                {
                    EnsureActive();
                    if (_cut.Published != null)
                    {
                        if (!_cut.MatchesRequest(request))
                            throw new HostAuthorityTerminalException(
                                HostAuthorityFailureCode.InvalidStateTransition,
                                "Published CUT has a different snapshot identity.");
                        snapshot = _cut.Published;
                        return true;
                    }
                    if (_cut.Plan == null)
                    {
                        ScheduleCutMarker(request, handoffs);
                        scheduled = true;
                    }
                    else if (!_cut.MatchesRequest(request))
                        throw new HostAuthorityTerminalException(
                            HostAuthorityFailureCode.InvalidStateTransition,
                            "Active CUT has a different snapshot identity.");
                    if (scheduled)
                    {
                        plan = null;
                    }
                    else if (!_cut.TryBeginCapture(
                        _scheduler.CurrentTick,
                        _scheduler.LastExecutedSequence,
                        _hostAppliedReceipt,
                        out plan))
                    {
                        return false;
                    }
                }
                if (scheduled)
                {
                    DispatchOutsideGate(handoffs);
                    return false;
                }
                CanonicalSnapshotCaptureSections sections = request.Capture
                    .Capture(plan.CaptureRequest);
                CanonicalSnapshot captured = CanonicalSnapshot.Create(
                    plan.CaptureRequest,
                    sections);
                lock (_gate.SyncRoot)
                {
                    EnsureActive();
                    snapshot = _cut.Publish(plan, captured);
                    return true;
                }
            }
            catch (HostAuthorityTerminalException exception)
            {
                TerminalizeOutsideGate(exception);
                throw;
            }
            catch (Exception exception)
            {
                var terminal = new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.InvalidStateTransition,
                    "Canonical snapshot capture failed: "
                    + exception.GetType().FullName + ".");
                TerminalizeOutsideGate(terminal);
                throw terminal;
            }
        }

        public WorldLoadTransitionResult ScheduleRestoreAfterReload(
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration,
            HostWorldReloadFence reload)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            if (reload == null) throw new ArgumentNullException(nameof(reload));
            var handoffs = new List<AuthorityDispatchHandoff>();
            WorldLoadTransitionResult transition = null;
            try
            {
                lock (_gate.SyncRoot)
                {
                    EnsureActive();
                    if (!ReferenceEquals(snapshot, _cut.Published)
                        || reload.State.Phase
                            != WorldLoadLifecyclePhase.Continuing
                        || reload.Capability == null
                        || !reload.Capability.SnapshotGeneration.HasValue
                        || reload.Capability.SnapshotGeneration.Value
                            != snapshotGeneration)
                        throw new HostAuthorityTerminalException(
                            HostAuthorityFailureCode.InvalidStateTransition,
                            "RESTORE requires the exact continuing host reload artifact.");
                    SequenceAllocation allocation = ScheduleRestoreMarker(
                        snapshot,
                        handoffs);
                    WorldLoadTransitionResult advanced = reload
                        .AdvanceToReloadQuorum();
                    if (!advanced.Succeeded)
                        throw new HostAuthorityTerminalException(
                            HostAuthorityFailureCode.InvalidStateTransition,
                            advanced.Failure);
                    _cut.MarkRestoreScheduled(
                        snapshot,
                        allocation.CanonicalGeneration,
                        allocation.Tick,
                        allocation.Sequence);
                    transition = advanced;
                }
                DispatchOutsideGate(handoffs);
                return transition;
            }
            catch (HostAuthorityTerminalException exception)
            {
                TerminalizeOutsideGate(exception);
                throw;
            }
        }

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

        private void ScheduleCutMarker(
            CanonicalCutRequest request,
            ICollection<AuthorityDispatchHandoff> handoffs)
        {
            SequenceAllocation allocation = _sequencer.Preview(
                _scheduler.EarliestAdmissionTick);
            long markerOrdinal = checked(_journal.Head.FrameOrdinal + 1);
            var identity = new CanonicalCutIdentity(
                request.SnapshotId,
                allocation.CanonicalGeneration,
                allocation.Tick,
                allocation.Sequence,
                markerOrdinal,
                _configuration.ProtocolVersion,
                _configuration.GameBuildId);
            AuthorityFrameSubmission submission = CommitControlCommand(
                ControlCommandContracts.CutRegistrationId,
                ControlCommandContracts.CutKind,
                new CanonicalCutPayload(identity),
                allocation,
                "control-cut:" + request.SnapshotId,
                handoffs);
            _scheduler.FenceAdmissionsAfter(allocation.Tick);
            _cut.Start(
                request,
                identity,
                submission.Frame.Commitment,
                _leases.Snapshot(),
                _configuration.Proposals.Fingerprint,
                _configuration.Registry.Fingerprint);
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
