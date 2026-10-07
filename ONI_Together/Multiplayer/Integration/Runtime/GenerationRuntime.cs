using System;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class GenerationSimulationExecutionPorts
    {
        internal ISimulationLoopSink Loop { get; }
        internal GenerationNativeStepPlanState NativePlans { get; }
        internal SimulationTickBridge Ticks { get; }

        internal GenerationSimulationExecutionPorts(
            ISimulationLoopSink loop,
            GenerationNativeStepPlanState nativePlans,
            SimulationTickBridge ticks)
        {
            Loop = loop ?? throw new ArgumentNullException(nameof(loop));
            NativePlans = nativePlans
                ?? throw new ArgumentNullException(nameof(nativePlans));
            Ticks = ticks ?? throw new ArgumentNullException(nameof(ticks));
        }
    }

    public sealed class GenerationSimulationDriver
        : ISimulationLoopSink, INativeExecutionCompletionPort
    {
        private readonly object _gate = new object();
        private readonly ISimulationLoopSink _loop;
        private readonly GenerationNativeStepPlanState _nativePlans;
        private readonly SimulationTickBridge _ticks;
        private SimulationTickLease _activeLease;
        private bool _disposed;

        public CanonicalEpochGeneration CanonicalGeneration { get; }

        internal bool HasActiveLease
        {
            get { lock (_gate) return _activeLease != null; }
        }

        internal GenerationSimulationDriver(
            CanonicalEpochGeneration generation,
            GenerationSimulationExecutionPorts ports)
        {
            if (ports == null) throw new ArgumentNullException(nameof(ports));
            CanonicalGeneration = generation.Value > 0
                ? generation
                : throw new ArgumentOutOfRangeException(nameof(generation));
            _loop = ports.Loop;
            _nativePlans = ports.NativePlans;
            _ticks = ports.Ticks;
        }

        public SimulationTickStart Begin(NativeSimulationInvocation invocation)
        {
            if (invocation == null) throw new ArgumentNullException(nameof(invocation));
            lock (_gate)
            {
                RequireLive();
                if (_activeLease != null)
                    throw new InvalidOperationException(
                        "A generation simulation lease is already active.");
                // No plan armed yet is an ordinary state, not a fault: the
                // joiner arms its next tick from Game.Update's postfix, and
                // that postfix also polls the transport. Throwing here escaped
                // Game.Update, so the postfix never ran -- which meant the next
                // plan was never armed either, and the socket was never read.
                // The client sat live, terminal-free and completely deaf, with
                // this exception repeating every frame. Skip lets Update finish
                // so the postfix can arm the next tick and drain the socket.
                //
                // A plan that is present but not the exact armed one is still a
                // fault, and still throws -- matching HostSimulationLoop, which
                // skips on a missing plan and checks exactness separately.
                if (invocation is not NativeSimulationInvocation.ArmedCanonicalPlan armed)
                    return new SimulationTickStart.Skip();
                if (!_nativePlans.IsExactArmed(armed.Plan))
                {
                    throw new InvalidOperationException(
                        "A generation simulation requires its exact armed native plan.");
                }
                SimulationTickStart start = _loop.Begin(invocation)
                    ?? throw new InvalidOperationException(
                        "The generation simulation loop returned no start decision.");
                if (start is SimulationTickStart.Execute execute)
                {
                    RequireLease(execute.Lease, armed.Plan);
                    _nativePlans.BeginLease(execute.Lease, armed.Plan);
                    _activeLease = execute.Lease;
                }
                return start;
            }
        }

        public void Complete(SimulationTickLease lease)
        {
            lock (_gate)
            {
                RequireActive(lease);
                bool completed = false;
                try
                {
                    _loop.Complete(lease);
                    AdvanceTickState(lease);
                    completed = true;
                }
                finally
                {
                    if (completed)
                        _nativePlans.CompleteLease(lease);
                    else
                        _nativePlans.AbortLease(lease);
                    _activeLease = null;
                }
            }
        }

        public void Abort(SimulationTickLease lease, Exception error)
        {
            if (error == null) throw new ArgumentNullException(nameof(error));
            lock (_gate)
            {
                RequireActive(lease);
                try { _loop.Abort(lease, error); }
                finally
                {
                    _nativePlans.AbortLease(lease);
                    _activeLease = null;
                }
            }
        }

        void INativeExecutionCompletionPort.CompleteNativeExecution(
            SimulationTickLease lease)
        {
            _nativePlans.RearmAfterNativeExecution(lease);
        }

        internal void Dispose()
        {
            lock (_gate)
            {
                if (_activeLease != null)
                    throw new InvalidOperationException(
                        "An active generation lease must be cleared before disposal.");
                _disposed = true;
                _nativePlans.Clear();
            }
        }

        private void RequireActive(SimulationTickLease lease)
        {
            RequireLive();
            if (!ReferenceEquals(_activeLease, lease))
                throw new InvalidOperationException(
                    "Only the exact active generation lease may finish.");
        }

        private void AdvanceTickState(SimulationTickLease lease)
        {
            SimulationTickState state = _ticks.Capture();
            if (lease.Tick != checked(state.CurrentTick + 1))
                throw new InvalidOperationException(
                    "Native lease tick does not advance generation tick state exactly once.");
            _ticks.ExecuteNextTick();
        }

        private void RequireLease(
            SimulationTickLease lease,
            CanonicalNativeStepPlan plan)
        {
            if (lease == null
                || lease.CanonicalGeneration != CanonicalGeneration
                || !ReferenceEquals(lease.NativeStepPlan, plan))
            {
                throw new InvalidOperationException(
                    "The simulation lease does not retain the exact generation and plan.");
            }
        }

        private void RequireLive()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(GenerationSimulationDriver));
        }
    }

    public sealed class GenerationRuntime
    {
        internal GenerationSimulationAggregate Simulation { get; }
        internal ProductionSessionControl Control { get; }
        internal ClientSnapshotActivation ClientActivation { get; }

        internal GenerationRuntime(
            GenerationSimulationAggregate simulation,
            ProductionSessionControl control,
            ClientSnapshotActivation clientActivation = null)
        {
            Simulation = simulation
                ?? throw new ArgumentNullException(nameof(simulation));
            Control = control ?? throw new ArgumentNullException(nameof(control));
            ClientActivation = clientActivation;
            if (Simulation.CanonicalGeneration != Control.CanonicalGeneration)
                throw new ArgumentException(
                    "Generation simulation and control identities must match.");
        }

        public CanonicalEpochGeneration CanonicalGeneration
            => Simulation.CanonicalGeneration;

        public NativeTransportActivationResult TryActivateHost(
            INativeHostTransportConfiguration configuration)
            => Control.TryActivateHost(configuration);

        public NativeTransportActivationResult TryActivateClient(
            ClientSessionActivationRequest request)
            => Control.TryActivateClient(request);
    }
}
