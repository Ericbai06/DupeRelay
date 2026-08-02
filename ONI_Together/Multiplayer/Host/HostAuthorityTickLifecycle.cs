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
                _ports.Simulation.Simulator.ExecuteCommands(frozen.Execution);
                if (frozen.Execution.Commands.Count == 0)
                    _ports.Simulation.ZeroCommandRandom.Prepare(
                        frozen.Execution.CanonicalGeneration,
                        frozen.Execution.Tick);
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
                        exception.Message);
                TerminalizeOutsideGate(terminal);
                throw terminal;
            }
        }

        public HostTickCompletionOutcome CompleteTick(HostTickHandle handle)
        {
            FrozenTickBucket frozen = RequireActiveTick(handle);
            try
            {
                ImmutableDigest stateHash = _ports.Simulation.StateHash
                    .ComputeStateHash(frozen.Execution);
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
                        exception.Message);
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
