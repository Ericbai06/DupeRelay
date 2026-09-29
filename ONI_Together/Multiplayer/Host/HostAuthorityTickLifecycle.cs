using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Host.Simulation;
using ONI_Together.Multiplayer.Host.Transport;

namespace ONI_Together.Multiplayer.Host
{
    public sealed partial class HostAuthorityCoordinator
    {
        public HostTickBeginOutcome BeginTick(HostTickTrigger trigger)
        {
            CanonicalNativeStepPlan nativeStepPlan = RequireNativeStepPlan(trigger);
            FrozenTickBucket frozen;
            AuthorityFrame startFrame;
            HostTickHandle handle;
            AuthorityDispatchHandoff handoff;
            try
            {
                long phaseStart = System.Diagnostics.Stopwatch.GetTimestamp();
                lock (_gate.SyncRoot)
                {
                    frozen = _scheduler.PreviewNext(nativeStepPlan);
                    RequireExactNativeStepPlan(frozen, nativeStepPlan);
                    _cut.AuthorizeTickStart(frozen.Execution);
                    handoff = PublishTickStart(frozen, out startFrame);
                    handle = new HostTickHandle(
                        frozen.Start.CanonicalGeneration,
                        frozen.Start.Tick);
                    _activeTick = frozen;
                    _activeTickHandle = handle;
                }
                DispatchOutsideGate(new[] { handoff });
                Diagnostics.RuntimeTelemetry.RecordPhase(
                    Diagnostics.RuntimeTelemetry.PhaseTickStart, phaseStart);
                phaseStart = System.Diagnostics.Stopwatch.GetTimestamp();
                _ports.Simulation.Simulator.ExecuteCommands(frozen.Execution);
                if (frozen.Execution.Commands.Count == 0)
                    _ports.Simulation.ZeroCommandRandom.Prepare(
                        frozen.Execution.CanonicalGeneration,
                        frozen.Execution.Tick);
                Diagnostics.RuntimeTelemetry.RecordPhase(
                    Diagnostics.RuntimeTelemetry.PhaseExecute, phaseStart);
                return new HostTickBeginOutcome(handle, frozen.Start, startFrame);
            }
            catch (HostAuthorityTerminalException exception)
            {
                TerminalizeOutsideGate(exception);
                throw;
            }
            catch (Exception exception)
            {
                HostAuthorityTerminalException terminal =
                    new HostAuthorityTerminalException(
                        HostAuthorityFailureCode.SimulationFailure,
                        exception.Message,
                        exception);
                TerminalizeOutsideGate(terminal);
                throw terminal;
            }
        }

        public HostTickCompletionOutcome CompleteTick(HostTickHandle handle)
        {
            FrozenTickBucket frozen = RequireActiveTick(handle);
            try
            {
                long phaseStart = System.Diagnostics.Stopwatch.GetTimestamp();
                // Only sealing ticks pay for a hash; the client applies the
                // same rule to the same tick number, so both sides produce
                // identical completion frames either way.
                ImmutableDigest stateHash =
                    Common.Syncing.StateHashCadence.ShouldSeal(frozen.Execution.Tick)
                        ? _ports.Simulation.StateHash
                            .ComputeStateHash(
                                frozen.Execution,
                                // The ordinary tick seal: the state the
                                // TickCompletion publishes, after this tick's
                                // commands and native step have run.
                                GameBridge.Simulation.StateHashSealPhase
                                    .PostExecution)
                        : Common.Syncing.StateHashCadence.Unsealed;
                Diagnostics.RuntimeTelemetry.RecordPhase(
                    Diagnostics.RuntimeTelemetry.PhaseStateHash, phaseStart);
                phaseStart = System.Diagnostics.Stopwatch.GetTimestamp();
                AuthorityDispatchHandoff handoff;
                HostTickCompletionOutcome outcome;
                lock (_gate.SyncRoot)
                {
                    outcome =
                        PublishTickCompletion(frozen, stateHash, out handoff);
                    _cut.OnTickCompleted(frozen.Execution, outcome.HostAppliedReceipt);
                    _activeTick = null;
                    _activeTickHandle = null;
                }
                DispatchOutsideGate(new[] { handoff });
                Diagnostics.RuntimeTelemetry.RecordPhase(
                    Diagnostics.RuntimeTelemetry.PhaseCompletion, phaseStart);
                // Outside the gate: this can write a log line, and the frame
                // ordinal it carries is the journal size the decay is fitted
                // against. A host with no peer dispatches nothing, so this is
                // the only place the tick rate is observable in a solo session.
                Diagnostics.RuntimeTelemetry.RecordTick(
                    outcome.CompletionAuthorityFrame.FrameOrdinal);
                return outcome;
            }
            catch (HostAuthorityTerminalException exception)
            {
                TerminalizeOutsideGate(exception);
                throw;
            }
            catch (Exception exception)
            {
                HostAuthorityTerminalException terminal =
                    new HostAuthorityTerminalException(
                        HostAuthorityFailureCode.SimulationFailure,
                        exception.Message,
                        exception);
                TerminalizeOutsideGate(terminal);
                throw terminal;
            }
        }

        public void AbortTick(HostTickHandle handle, HostTickAbort abort)
        {
            if (abort == null)
                throw new ArgumentNullException(nameof(abort));
            RequireActiveTick(handle);
            HostAuthorityTerminalException terminal =
                new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.SimulationFailure,
                    abort.Code + ": " + abort.Detail);
            TerminalizeOutsideGate(terminal);
        }

        private static CanonicalNativeStepPlan RequireNativeStepPlan(
            HostTickTrigger trigger)
        {
            if (trigger == null)
                throw new ArgumentNullException(nameof(trigger));
            if (trigger.NativeStepPlan == null)
                throw new ArgumentException(
                    "Host tick trigger requires a canonical native step plan.",
                    nameof(trigger));
            CanonicalNativeStepPlan plan = trigger.NativeStepPlan;
            if (plan.SchemaVersion <= 0 || float.IsNaN(plan.DeltaTime)
                || float.IsInfinity(plan.DeltaTime) || plan.DeltaTime <= 0f)
                throw new ArgumentException(
                    "Host tick trigger contains an invalid canonical native step plan.",
                    nameof(trigger));
            return plan;
        }

        private static void RequireExactNativeStepPlan(
            FrozenTickBucket frozen,
            CanonicalNativeStepPlan expected)
        {
            if (!ReferenceEquals(frozen?.Start.NativeStepPlan, expected))
                throw new InvalidOperationException(
                    "Tick scheduler did not preserve the published native step plan.");
        }
    }
}
