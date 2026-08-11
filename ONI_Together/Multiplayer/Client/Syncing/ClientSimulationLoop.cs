using System;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class ClientSimulationTerminalException : InvalidOperationException
    {
        public ClientFailureCode FailureCode { get; }

        public ClientSimulationTerminalException(ClientStepResult failure)
            : base(RequireFailure(failure).Detail)
        {
            FailureCode = failure.FailureCode;
        }

        private static ClientStepResult RequireFailure(ClientStepResult failure)
            => failure == null || !failure.IsFailure
                ? throw new ArgumentException(
                    "A terminal client step is required.", nameof(failure))
                : failure;
    }

    public sealed class ClientSimulationLoop : ISimulationLoopSink
    {
        private readonly ClientSimulatorEngine _simulator;

        public ClientSimulationLoop(ClientSimulatorEngine simulator)
        {
            _simulator = simulator
                ?? throw new ArgumentNullException(nameof(simulator));
        }

        public SimulationTickStart Begin(NativeSimulationInvocation invocation)
        {
            if (invocation == null)
                throw new ArgumentNullException(nameof(invocation));
            var armed = invocation as NativeSimulationInvocation.ArmedCanonicalPlan;
            if (armed == null)
            {
                // No plan is armed, so this frame cannot execute a tick. Fill
                // the slot for the next one: tick starts are no longer armed as
                // they are admitted, because a joiner replaying a backlog
                // admits many before executing any.
                ClientStepResult arm = _simulator.ArmNextPendingTick();
                if (arm.IsFailure)
                    throw new ClientSimulationTerminalException(arm);
                return new SimulationTickStart.Skip();
            }
            ClientStepResult result = _simulator.BeginTick(
                armed.Plan,
                out SimulationTickLease lease);
            if (result.IsFailure)
                throw new ClientSimulationTerminalException(result);
            if (lease == null)
                throw new ClientSimulationTerminalException(
                    _simulator.EnterTerminal(
                        "An armed canonical native plan has no executable client tick."));
            return new SimulationTickStart.Execute(lease);
        }

        public void Complete(SimulationTickLease lease)
        {
            ClientStepResult result = _simulator.CompleteTick(
                lease ?? throw new ArgumentNullException(nameof(lease)));
            if (result.IsFailure)
                throw new ClientSimulationTerminalException(result);
        }

        public void Abort(SimulationTickLease lease, Exception error)
        {
            if (lease == null)
                throw new ArgumentNullException(nameof(lease));
            if (error == null)
                throw new ArgumentNullException(nameof(error));
            _simulator.AbortTick(lease, error);
        }
    }
}
