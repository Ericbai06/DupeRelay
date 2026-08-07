using System;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    internal sealed class GenerationSessionSimulationLoopSlot
        : ISimulationLoopSink
    {
        private readonly object _gate = new object();
        private ISimulationLoopSink _target;

        internal void Bind(ISimulationLoopSink target)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            lock (_gate)
            {
                if (_target != null)
                    throw new InvalidOperationException(
                        "The generation session simulation loop is already bound.");
                _target = target;
            }
        }

        public SimulationTickStart Begin(NativeSimulationInvocation invocation)
            => RequireTarget().Begin(invocation);

        public void Complete(SimulationTickLease lease)
            => RequireTarget().Complete(lease);

        public void Abort(SimulationTickLease lease, Exception error)
            => RequireTarget().Abort(lease, error);

        private ISimulationLoopSink RequireTarget()
        {
            lock (_gate)
            {
                return _target
                    ?? throw new InvalidOperationException(
                        "The generation session simulation loop is not bound.");
            }
        }
    }
}
