using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class ClientSimulatorEngine
    {
        private readonly ClientSessionStateGate _stateGate;
        private readonly ScheduledCommandBuffer _commands;
        private readonly ClientCommandExecutor _executor;
        private readonly SimulationApplyCursor _applyCursor;
        private readonly ClientPendingTickLedger _pendingTicks;
        private readonly IClientStateHashPort _stateHash;
        private readonly IZeroCommandTickRandomPort _zeroCommandRandom;
        private readonly IGenerationNativeStepPlanPort _nativeStepPlans;
        private readonly ClientAppliedCheckpointCoordinator _checkpointCoordinator;
        private ClientStepResult _terminal;

        public ClientSimulatorEngine(
            ScheduledCommandBuffer commands,
            ClientCommandExecutor executor,
            ClientSimulatorRuntime runtime,
            ClientAppliedCheckpointCoordinator checkpointCoordinator,
            ClientSessionStateGate stateGate)
        {
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
            _executor = executor ?? throw new ArgumentNullException(nameof(executor));
            if (runtime == null)
                throw new ArgumentNullException(nameof(runtime));
            _applyCursor = runtime.ApplyCursor;
            _pendingTicks = runtime.PendingTicks;
            _stateHash = runtime.StateHash;
            _zeroCommandRandom = runtime.ZeroCommandRandom;
            _nativeStepPlans = runtime.NativeStepPlans;
            _checkpointCoordinator = checkpointCoordinator
                ?? throw new ArgumentNullException(nameof(checkpointCoordinator));
            _stateGate = stateGate
                ?? throw new ArgumentNullException(nameof(stateGate));
            if (commands.CanonicalGeneration
                != runtime.ApplyCursor.Receipt.CanonicalGeneration)
                throw new ArgumentException(
                    "Simulator components must share one generation.",
                    nameof(commands));
        }

        public AppliedSimulationReceipt AppliedReceipt => _applyCursor.Receipt;

        public ClientStepResult AdmitControl(
            ReceivedAuthorityFrame control,
            CommandExecutionMode mode)
        {
            if (control == null || control.IsCommand)
                throw new ArgumentException(
                    "A tick control frame is required.", nameof(control));
            using (_stateGate.EnterApply())
            {
                if (_terminal != null)
                    return _terminal;
                // A control frame for a tick the loaded world already ran is
                // history, not work. A joiner's snapshot is captured after its
                // anchor tick executes, so the completion of that tick is still
                // in the journal behind the anchor and reaches the client -- it
                // has to cross the receive cursor to stay contiguous, and the
                // pending-tick ledger refuses it because it sits one tick behind
                // the applied receipt.
                if (IsAlreadyApplied(control))
                    return ClientStepResult.Of(ClientStepStatus.Duplicate);
                if (control.IsTickStart)
                {
                    ClientStepResult preview = _pendingTicks.PreviewArm(
                        control.TickStart,
                        _applyCursor.Receipt,
                        out long lastExecutedSequence);
                    if (preview.IsFailure)
                        return Terminate(preview);
                    ClientStepResult prefix = FreezeCommands(
                        control.TickStart,
                        lastExecutedSequence,
                        out _);
                    if (prefix.Status != ClientStepStatus.Ready)
                        return Terminate(prefix);
                }
                ClientStepResult admitted = _pendingTicks.Admit(
                    control, mode, _applyCursor.Receipt);
                if (admitted.IsFailure)
                    return Terminate(admitted);
                // Deliberately not armed here. The native plan slot holds one
                // plan, and a joiner replaying a journal backlog admits many
                // starts before it executes any of them -- arming on admission
                // threw on the second. ArmNextPendingTick fills the slot one
                // tick at a time from the simulation loop instead.
                return control.IsTickCompletion
                    ? ApplyPendingMatch()
                    : admitted;
            }
        }

        /// <summary>Ticks received but not yet applied.</summary>
        public int PendingTickCount => _pendingTicks.PendingTickCount;

        /// <summary>
        /// Fills the native plan slot with the next tick the client owes, when
        /// the slot is free. Safe to call every frame.
        /// </summary>
        public ClientStepResult ArmNextPendingTick()
        {
            using (_stateGate.EnterApply())
            {
                if (_terminal != null)
                    return _terminal;
                if (_pendingTicks.TryReadPendingCorrection(out var correction))
                {
                    var identity = new Common.Syncing.GridSealIdentity(correction.CanonicalGeneration, correction.Tick,
                        correction.LastExecutedSequence, StateHashSealPhase.PostExecution);
                    var recovery = PhysicalGridCorrectionRuntime.Active?.Pump(identity, out bool repaired);
                    if (recovery == null) return Terminate(ClientStepResult.Terminal(ClientFailureCode.StateHashMismatch, "Full snapshot required: no grid correction runtime."));
                    if (recovery.IsFailure) return Terminate(recovery);
                    if (recovery.Status != ClientStepStatus.Ready) return recovery;
                    ClientStateHashResult hash;
                    try { hash = _stateHash.Compute(correction.CanonicalGeneration, correction.Tick, correction.LastExecutedSequence); }
                    catch (Exception error)
                    {
                        return Terminate(PhysicalGridCorrectionRuntime.Active.VerificationFailed("Correction state hash failed: " + error.Message));
                    }
                    if (hash == null || !hash.Succeeded || !hash.StateHash.Equals(correction.StateHash))
                        return Terminate(PhysicalGridCorrectionRuntime.Active.VerificationFailed("Repaired full state digest does not match authority."));
                    PhysicalGridCorrectionRuntime.Active.ConfirmVerified();
                    var replaced = _pendingTicks.ReplacePendingCorrectionHash(correction, hash.StateHash);
                    if (replaced.IsFailure) return Terminate(replaced);
                    var matched = ApplyPendingMatch();
                    if (matched.IsFailure) return matched;
                }
                if (!_pendingTicks.TryPeekNextStart(
                        _applyCursor.Receipt,
                        out ClientArmedTick armed)
                    || armed == null)
                    return ClientStepResult.Of(ClientStepStatus.Waiting);
                try
                {
                    return _nativeStepPlans.TryArmIdle(
                            armed.Start.CanonicalGeneration,
                            armed.Start.NativeStepPlan)
                        ? ClientStepResult.Of(ClientStepStatus.Ready)
                        : ClientStepResult.Of(ClientStepStatus.Waiting);
                }
                catch (Exception exception)
                {
                    return Terminate(ClientStepResult.Terminal(
                        ClientFailureCode.TickStartMismatch,
                        "Canonical native plan arm failed with "
                        + exception.GetType().FullName + "."));
                }
            }
        }

        private bool IsAlreadyApplied(ReceivedAuthorityFrame control)
        {
            long applied = _applyCursor.Receipt.CompletedTick;
            if (control.IsTickStart)
                return control.TickStart.Tick <= applied;
            if (control.IsTickCompletion)
                return control.TickCompletion.Tick <= applied;
            return false;
        }

        public ClientStepResult BeginTick(
            CanonicalNativeStepPlan nativeStepPlan,
            out SimulationTickLease lease)
        {
            if (nativeStepPlan == null)
                throw new ArgumentNullException(nameof(nativeStepPlan));
            using (_stateGate.EnterApply())
            {
                lease = null;
                if (_terminal != null)
                    return _terminal;
                // Same phase slots the host stamps, so one telemetry line means
                // the same thing on both ends of a session. Unstamped, a client
                // reports a flat 0.00ms per phase and 0.00 ticks/s while it is
                // in fact keeping up, which reads as a stalled simulation.
                long phaseStart = System.Diagnostics.Stopwatch.GetTimestamp();
                ClientStepResult opened = _pendingTicks.TryOpen(
                    _applyCursor.Receipt,
                    out ClientArmedTick armed,
                    out lease);
                if (opened.Status != ClientStepStatus.Ready)
                    return opened;
                if (!ReferenceEquals(nativeStepPlan, armed.Start.NativeStepPlan)
                    || !ReferenceEquals(nativeStepPlan, lease.NativeStepPlan))
                    return Terminate(ClientStepResult.Terminal(
                        ClientFailureCode.TickStartMismatch,
                        "Native invocation does not carry the exact armed tick plan."));
                ClientStepResult frozen = FreezeCommands(
                    armed.Start,
                    _applyCursor.Receipt.LastExecutedSequence,
                    out IReadOnlyList<ReceivedAuthorityFrame> commands);
                if (frozen.Status != ClientStepStatus.Ready)
                    return Terminate(frozen);
                Diagnostics.RuntimeTelemetry.RecordPhase(
                    Diagnostics.RuntimeTelemetry.PhaseTickStart, phaseStart);
                phaseStart = System.Diagnostics.Stopwatch.GetTimestamp();
                ClientStepResult executed = ExecuteCommands(commands, armed.ExecutionMode);
                Diagnostics.RuntimeTelemetry.RecordPhase(
                    Diagnostics.RuntimeTelemetry.PhaseExecute, phaseStart);
                if (executed.IsFailure)
                    return Terminate(executed);
                if (commands.Count == 0)
                {
                    try
                    {
                        _zeroCommandRandom.Prepare(
                            lease.CanonicalGeneration,
                            lease.Tick);
                    }
                    catch (Exception exception)
                    {
                        return Terminate(ClientStepResult.Terminal(
                            ClientFailureCode.StateHashFailed,
                            "Zero-command tick random preparation threw "
                            + exception.GetType().FullName + "."));
                    }
                }
                return ClientStepResult.Of(ClientStepStatus.Ready);
            }
        }

        public ClientStepResult CompleteTick(SimulationTickLease lease)
        {
            if (lease == null)
                throw new ArgumentNullException(nameof(lease));
            ClientStepResult outcome;
            using (_stateGate.EnterApply())
            {
                if (_terminal != null)
                    return _terminal;
                long phaseStart = System.Diagnostics.Stopwatch.GetTimestamp();
                ClientStateHashResult hash = ComputeStateHash(lease);
                Diagnostics.RuntimeTelemetry.RecordPhase(
                    Diagnostics.RuntimeTelemetry.PhaseStateHash, phaseStart);
                if (hash == null || !hash.Succeeded)
                    return Terminate(ClientStepResult.Terminal(
                        ClientFailureCode.StateHashFailed,
                        hash == null
                            ? "State hash port returned no result."
                            : hash.FailureDetail));
                phaseStart = System.Diagnostics.Stopwatch.GetTimestamp();
                ClientStepResult recorded = _pendingTicks.RecordLocalCompletion(
                    lease, hash.StateHash, out ClientMatchedTick matched);
                if (recorded.IsFailure)
                    return Terminate(recorded);
                outcome = matched == null
                    ? recorded
                    : ApplyMatch(matched);
                Diagnostics.RuntimeTelemetry.RecordPhase(
                    Diagnostics.RuntimeTelemetry.PhaseCompletion, phaseStart);
            }
            // Outside the gate, as on the host: this can write a log line. The
            // no-ordinal overload -- a client owns no journal to report a head
            // for.
            if (!outcome.IsFailure)
                Diagnostics.RuntimeTelemetry.RecordTick();
            return outcome;
        }

        public ClientStepResult AbortTick(
            SimulationTickLease lease,
            Exception error)
        {
            if (error == null)
                throw new ArgumentNullException(nameof(error));
            using (_stateGate.EnterApply())
            {
                ClientStepResult aborted = _pendingTicks.Abort(
                    lease,
                    "Native SimEveryTick threw " + error.GetType().FullName + ".");
                return Terminate(aborted);
            }
        }

        public ClientStepResult EnterTerminal(string detail)
        {
            using (_stateGate.EnterApply())
            {
                if (_terminal != null)
                    return _terminal;
                ClientStepResult terminal = _pendingTicks.Terminate(
                    ClientFailureCode.InvalidStateTransition,
                    detail);
                return Terminate(terminal);
            }
        }

        private ClientStepResult FreezeCommands(
            TickStartFrame start,
            long lastExecutedSequence,
            out IReadOnlyList<ReceivedAuthorityFrame> commands)
        {
            return _commands.FreezeTick(
                new TickExecutionWindow(
                    start.Tick,
                    start.ExecutableThroughSequence,
                    lastExecutedSequence),
                out commands);
        }

        private ClientStepResult ExecuteCommands(
            IReadOnlyList<ReceivedAuthorityFrame> commands,
            CommandExecutionMode mode)
        {
            foreach (ReceivedAuthorityFrame command in commands)
            {
                ClientStepResult executed = _executor.Execute(command, mode);
                if (executed.Status != ClientStepStatus.Applied)
                    return executed;
            }
            return ClientStepResult.Of(ClientStepStatus.Applied);
        }

        private ClientStepResult ApplyPendingMatch()
        {
            ClientStepResult result = _pendingTicks.TryMatchPending(
                out ClientMatchedTick matched);
            if (result.IsFailure)
                return Terminate(result);
            return matched == null ? result : ApplyMatch(matched);
        }

        private ClientStepResult ApplyMatch(ClientMatchedTick matched)
        {
            ClientStepResult applied = _checkpointCoordinator.ApplyMatchedTick(matched);
            if (applied.IsFailure)
                return Terminate(applied);
            return applied;
        }

        private ClientStateHashResult ComputeStateHash(
            SimulationTickLease lease)
        {
            // Same rule, same tick number, same answer as the host. On a tick
            // that carries no seal there is nothing to compare, so there is
            // nothing to compute -- this is twenty-nine ticks in thirty.
            if (!Common.Syncing.StateHashCadence.ShouldSeal(lease.Tick))
                return ClientStateHashResult.Success(
                    Common.Syncing.StateHashCadence.Unsealed);
            try
            {
                return _stateHash.Compute(
                    lease.CanonicalGeneration,
                    lease.Tick,
                    lease.LastExecutedSequence);
            }
            catch (Exception exception)
            {
                // The type alone says nothing: "threw System.ArgumentException"
                // is where a client death used to stop, with the argument, the
                // collector and the stack all discarded. This result becomes a
                // terminal exception whose Detail is the only record left.
                return ClientStateHashResult.Failure(
                    "State hash port threw at tick " + lease.Tick + ": "
                    + DescribeChain(exception) + " | " + exception);
            }
        }

        /// <summary>
        /// "Outer: message &lt;- Inner: message &lt;- ..." on one greppable line.
        /// </summary>
        private static string DescribeChain(Exception failure)
        {
            var text = new System.Text.StringBuilder();
            for (Exception current = failure;
                 current != null;
                 current = current.InnerException)
            {
                if (text.Length > 0) text.Append(" <- ");
                text.Append(current.GetType().Name)
                    .Append(": ")
                    .Append(current.Message);
            }
            return text.ToString();
        }

        private ClientStepResult Terminate(ClientStepResult failure)
        {
            _terminal = failure;
            return failure;
        }
    }
}
