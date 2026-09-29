using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Simulation;

namespace ONI_Together.Multiplayer.Host.Joining
{
    internal sealed partial class CanonicalCutCoordinator
    {
        public CommandExecutionResult ExecuteCut(
            CanonicalCutPayload payload,
            CommandExecutionContext context)
        {
            lock (_gate)
            {
                if (_state != CanonicalCutState.AwaitingExecution
                    || payload == null
                    || !payload.Cut.Equals(_plan.Identity)
                    || !MatchesContext(
                        context,
                        _cutExecution,
                        ControlCommandContracts.CutRegistrationId))
                    return Fail<CommandExecutionResult>(
                        "Typed CUT execution conflicts with the active cut identity.");
                Transition(CanonicalCutState.CutExecuting);
                return CommandExecutionResult.Success;
            }
        }

        public CommandExecutionResult ExecuteRestore(
            CanonicalRestorePayload payload,
            CommandExecutionContext context)
        {
            lock (_gate)
            {
                if (_state != CanonicalCutState.RestoreScheduled
                    || payload == null
                    || !payload.Cut.Equals(_plan.Identity)
                    || !payload.CutJournalCommitment.Equals(
                        _plan.PrefixAnchor.PrefixCommitment)
                    || !MatchesContext(
                        context,
                        _restoreExecution,
                        ControlCommandContracts.RestoreRegistrationId))
                    return Fail<CommandExecutionResult>(
                        "Typed RESTORE execution conflicts with the published CUT.");
                Transition(CanonicalCutState.RestoreExecuting);
                return CommandExecutionResult.Success;
            }
        }

        /// <summary>
        /// The host's own execution of the join point it armed.
        /// </summary>
        /// <remarks>
        /// By the time this runs the host has already reloaded the artifact --
        /// AwaitingReloadQuorum comes first and ReloadQuorumClosed is what let
        /// this tick start -- so there is nothing left to do but move the stage
        /// on. The payload is checked against the stage anyway, because a
        /// journalled frame that names a different artifact than the one the
        /// host reloaded is the exact lie this whole mechanism exists to catch.
        ///
        /// A refusal maps to <c>Freeze(HandlerRejected)</c> on a client and to
        /// a named failure on the host, rather than to a throw that reports
        /// only a C# type name.
        /// </remarks>
        public CommandExecutionResult ExecuteJoinPoint(
            CanonicalJoinPointPayload payload,
            CommandExecutionContext context)
        {
            lock (_gate)
            {
                if (_state != CanonicalCutState.JoinPointScheduled
                    || payload?.JoinPoint == null
                    || _snapshot == null
                    || !MatchesPublishedArtifact(payload.JoinPoint)
                    || !MatchesContext(
                        context,
                        _joinPointExecution,
                        ControlCommandContracts.JoinPointRegistrationId))
                    return Fail<CommandExecutionResult>(
                        "Typed join-point execution conflicts with the armed"
                        + " join point.");
                Transition(CanonicalCutState.JoinPointExecuting);
                return CommandExecutionResult.Success;
            }
        }

        /// <summary>
        /// Whether the join point names the bytes this coordinator published.
        /// </summary>
        /// <remarks>
        /// Snapshot id and native-save digest, not the snapshot generation:
        /// the generation is a per-process counter allocated by whichever
        /// process is loading, so it identifies a load and not a file. The
        /// digest is what makes "the same bytes" checkable.
        /// </remarks>
        private bool MatchesPublishedArtifact(
            CanonicalJoinPointIdentity joinPoint)
        {
            CanonicalSnapshotManifest manifest = _snapshot.Manifest;
            return string.Equals(
                    joinPoint.ArtifactId, manifest.SnapshotId,
                    StringComparison.Ordinal)
                && joinPoint.ArtifactDigest.Equals(manifest.NativeSaveDigest)
                && joinPoint.CanonicalGeneration
                    == manifest.PrefixAnchor.CanonicalGeneration;
        }

        private void RequireCutTick(HostTickExecution execution)
        {
            if (execution.CanonicalGeneration != _cutExecution.CanonicalGeneration
                || execution.Tick != _cutExecution.Tick
                || execution.LastExecutedSequence != _cutExecution.Sequence
                || execution.Commands.Count == 0
                || !MatchesCommand(
                    execution.Commands[execution.Commands.Count - 1],
                    _cutExecution,
                    ControlCommandContracts.CutRegistrationId))
                Fail<object>("Tick does not end at the exact typed CUT command.");
        }

        private void RequireRestoreTick(HostTickExecution execution)
        {
            if (execution.CanonicalGeneration != _restoreExecution.CanonicalGeneration
                || execution.Tick != _restoreExecution.Tick
                || execution.LastExecutedSequence != _restoreExecution.Sequence
                || execution.Commands.Count != 1
                || !MatchesCommand(
                    execution.Commands[0],
                    _restoreExecution,
                    ControlCommandContracts.RestoreRegistrationId))
                Fail<object>(
                    "Only the unique first post-CUT RESTORE tick may execute.");
        }

        /// <summary>
        /// The tick that carries a join point must end at that exact command.
        /// </summary>
        /// <remarks>
        /// Modelled on <see cref="RequireRestoreTick"/> but not equal to it: a
        /// RESTORE is the unique first post-CUT tick and may therefore carry
        /// exactly one command, while a join point is scheduled mid-session
        /// onto <c>EarliestAdmissionTick</c> and shares its tick with whatever
        /// gameplay commands were already admitted for it. What has to hold is
        /// that it is the tick's <em>last</em> command -- the same shape CUT
        /// uses -- so that everything the tick applies is inside the artifact
        /// the join point names.
        /// </remarks>
        private void RequireJoinPointTick(HostTickExecution execution)
        {
            if (execution.CanonicalGeneration != _joinPointExecution.CanonicalGeneration
                || execution.Tick != _joinPointExecution.Tick
                || execution.LastExecutedSequence != _joinPointExecution.Sequence
                || execution.Commands.Count == 0
                || !MatchesCommand(
                    execution.Commands[execution.Commands.Count - 1],
                    _joinPointExecution,
                    ControlCommandContracts.JoinPointRegistrationId))
                Fail<object>(
                    "Tick does not end at the exact typed join-point command.");
        }

        private void RequireCompletion(
            HostTickExecution execution,
            AppliedSimulationReceipt receipt,
            CanonicalControlExecutionIdentity expected,
            string controlName)
        {
            if (execution.CanonicalGeneration != expected.CanonicalGeneration
                || !IsExactReceipt(
                    receipt,
                    expected,
                    execution.Tick,
                    execution.LastExecutedSequence))
                Fail<object>(
                    controlName + "completion is not its exact execution boundary.");
        }

        private static bool IsExactReceipt(
            AppliedSimulationReceipt receipt,
            CanonicalControlExecutionIdentity expected,
            long completedTick,
            long lastExecutedSequence)
            => receipt != null
                && completedTick == expected.Tick
                && lastExecutedSequence == expected.Sequence
                && receipt.CanonicalGeneration == expected.CanonicalGeneration
                && receipt.CompletedTick == expected.Tick
                && receipt.LastExecutedSequence == expected.Sequence;

        private static bool MatchesContext(
            CommandExecutionContext context,
            CanonicalControlExecutionIdentity expected,
            RegistryId registrationId)
            => context != null
                && context.Mode == CommandExecutionMode.Live
                && MatchesCommand(context.Command, expected, registrationId);

        private static bool MatchesCommand(
            ONIScheduledCommand command,
            CanonicalControlExecutionIdentity expected,
            RegistryId registrationId)
            => command != null
                && command.CanonicalGeneration == expected.CanonicalGeneration
                && command.Tick == expected.Tick
                && command.Sequence == expected.Sequence
                && command.Kind == expected.Kind
                && command.Scope == CommandScope.Global
                && command.Target.Equals(SyncTargetId.Global())
                && command.SourcePeer.Equals(LogicalPeerId.HostSystem)
                && command.RegistryId.Equals(registrationId);

        private static IReadOnlyList<HostPeerAuthorityLease> FreezePeers(
            IEnumerable<HostPeerAuthorityLease> peers)
        {
            if (peers == null) throw new ArgumentNullException(nameof(peers));
            var frozen = new List<HostPeerAuthorityLease>();
            var seen = new HashSet<LogicalPeerId>();
            foreach (HostPeerAuthorityLease peer in peers)
            {
                if (peer == null || !seen.Add(peer.Peer))
                    throw new ArgumentException(
                        "Frozen cut peers must be non-null and unique.",
                        nameof(peers));
                frozen.Add(peer);
            }
            return frozen.AsReadOnly();
        }

        private void Transition(CanonicalCutState state)
        {
            _state = state;
            _revision = new CoordinatorProgressRevision(
                checked(_revision.Value + 1));
        }

        private T Fail<T>(string detail)
        {
            if (_state != CanonicalCutState.Terminal)
                Transition(CanonicalCutState.Terminal);
            throw new HostAuthorityTerminalException(
                HostAuthorityFailureCode.InvalidStateTransition,
                detail);
        }
    }
}
