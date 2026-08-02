using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Control;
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
                    controlName + " completion is not its exact execution boundary.");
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
