using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public enum GenerationSimulationLoopBindingPhase
    {
        Detached = 1,
        Binding = 2,
        Loading = 3,
        Genesis = 4,
        Bound = 5,
        Terminating = 6
    }

    public sealed class GenerationSimulationLoopBindingSlot
        : ISimulationLoopSink, INativeExecutionCompletionPort
    {
        private readonly object _gate = new object();
        private GenerationSimulationLoopBindingPhase _phase =
            GenerationSimulationLoopBindingPhase.Detached;
        private CanonicalEpochGeneration _generation;
        private GenerationSimulationDriver _driver;
        private CanonicalNativeStepPlan _genesisPlan;
        private SimulationTickLease _activeLease;

        public GenerationSimulationLoopBindingPhase Phase
        {
            get { lock (_gate) return _phase; }
        }

        internal void BeginBinding(CanonicalEpochGeneration generation)
            => BeginTransition(generation, GenerationSimulationLoopBindingPhase.Binding);

        internal void BeginLoading(CanonicalEpochGeneration generation)
            => BeginTransition(generation, GenerationSimulationLoopBindingPhase.Loading);

        internal void BindGenesis(GenesisSimulationAggregate aggregate)
        {
            if (aggregate == null) throw new ArgumentNullException(nameof(aggregate));
            lock (_gate)
            {
                RequirePhaseAndGeneration(
                    GenerationSimulationLoopBindingPhase.Binding,
                    aggregate.CanonicalGeneration);
                _driver = aggregate.Driver;
                _genesisPlan = aggregate.GenesisPlan;
                _phase = GenerationSimulationLoopBindingPhase.Genesis;
            }
        }

        internal void PromoteGenesis(
            CanonicalEpochGeneration generation,
            GenerationSimulationDriver exactDriver)
        {
            if (exactDriver == null)
                throw new ArgumentNullException(nameof(exactDriver));
            lock (_gate)
            {
                RequirePhaseAndGeneration(
                    GenerationSimulationLoopBindingPhase.Genesis, generation);
                if (!ReferenceEquals(_driver, exactDriver))
                    throw new InvalidOperationException(
                        "Genesis promotion requires the same exact generation driver.");
                RequireNoActiveLease();
                _genesisPlan = null;
                _phase = GenerationSimulationLoopBindingPhase.Bound;
            }
        }

        // Installs the joiner's driver but deliberately stays in Loading. This
        // used to go straight to Bound at the end of generation assembly, which
        // is before the joiner's world load has even started: from that moment
        // every SimEveryTick reached the driver carrying an OrdinaryNativeCall
        // -- no plan is armed until the host issues one -- and the driver threw
        // on each frame. Loading answers Skip, which is what a generation whose
        // world is still loading should do. The host reaches Bound through the
        // same two steps, BindGenesis then PromoteGenesis, and for the same
        // reason: nothing may drive a generation that has no world yet.
        internal void BindLoaded(GenerationSimulationAggregate aggregate)
        {
            if (aggregate == null) throw new ArgumentNullException(nameof(aggregate));
            lock (_gate)
            {
                RequirePhaseAndGeneration(
                    GenerationSimulationLoopBindingPhase.Loading,
                    aggregate.CanonicalGeneration);
                _driver = aggregate.Driver;
            }
        }

        internal void PromoteLoaded(
            CanonicalEpochGeneration generation,
            GenerationSimulationDriver exactDriver)
        {
            if (exactDriver == null)
                throw new ArgumentNullException(nameof(exactDriver));
            lock (_gate)
            {
                RequirePhaseAndGeneration(
                    GenerationSimulationLoopBindingPhase.Loading, generation);
                if (!ReferenceEquals(_driver, exactDriver))
                    throw new InvalidOperationException(
                        "Loaded promotion requires the same exact generation driver.");
                RequireNoActiveLease();
                _phase = GenerationSimulationLoopBindingPhase.Bound;
            }
        }

        internal void BeginTerminating(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                // Loading belongs here now that a joiner stays in it for the
                // whole of its world load: a join that fails mid-load has to be
                // able to terminate.
                if (_phase is not GenerationSimulationLoopBindingPhase.Genesis
                    and not GenerationSimulationLoopBindingPhase.Bound
                    and not GenerationSimulationLoopBindingPhase.Loading)
                {
                    throw new InvalidOperationException(
                        "Only an assembled generation may begin termination.");
                }
                RequireGeneration(generation);
                RequireNoActiveLease();
                _phase = GenerationSimulationLoopBindingPhase.Terminating;
            }
        }

        internal void ClearExact(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (_phase == GenerationSimulationLoopBindingPhase.Detached)
                    throw new InvalidOperationException(
                        "A detached loop slot has no generation to clear.");
                RequireGeneration(generation);
                RequireNoActiveLease();
                // Detaching is routine teardown, so it logs like routine
                // teardown. It used to carry Environment.StackTrace at warning
                // level, which every session terminate then printed as a
                // multi-frame stack under [WARNING] -- visually identical to an
                // unhandled exception, and it cost real time during acceptance
                // before anyone established that nothing had gone wrong.
                //
                // The phase it detached from is the part that was ever load
                // bearing: a detach that leaves the native port armed makes
                // every later frame throw "An armed plan cannot target a
                // detached generation slot", and that throw names no path. The
                // caller identity behind it is a Debug-level concern.
                Diagnostics.ProductionLog.Log(
                    "[loop-slot] detaching generation=" + generation
                    + " fromPhase=" + _phase + ".");
                Diagnostics.ProductionLog.Debug(
                    "[loop-slot] detach caller: " + Environment.StackTrace);
                _driver = null;
                _genesisPlan = null;
                _phase = GenerationSimulationLoopBindingPhase.Detached;
            }
        }

        public SimulationTickStart Begin(NativeSimulationInvocation invocation)
        {
            if (invocation == null) throw new ArgumentNullException(nameof(invocation));
            lock (_gate)
            {
                if (_activeLease != null)
                    throw new InvalidOperationException(
                        "A process simulation lease is already active.");
                if (_phase == GenerationSimulationLoopBindingPhase.Detached)
                    return invocation is NativeSimulationInvocation.OrdinaryNativeCall
                        ? new SimulationTickStart.PassThrough()
                        : throw new InvalidOperationException(
                            "An armed plan cannot target a detached generation slot.");
                if (_phase is GenerationSimulationLoopBindingPhase.Binding
                    or GenerationSimulationLoopBindingPhase.Loading
                    or GenerationSimulationLoopBindingPhase.Terminating)
                    return new SimulationTickStart.Skip();
                if (_phase == GenerationSimulationLoopBindingPhase.Genesis
                    && (invocation is not NativeSimulationInvocation.ArmedCanonicalPlan armed
                        || !ReferenceEquals(armed.Plan, _genesisPlan)))
                {
                    throw new InvalidOperationException(
                        "Genesis accepts only its exact registered ControlCut plan.");
                }
                GenerationSimulationDriver driver = _driver
                    ?? throw new InvalidOperationException(
                        "The active generation has no simulation driver.");
                SimulationTickStart start = driver.Begin(invocation);
                if (start is SimulationTickStart.Execute execute)
                {
                    RequireLease(execute.Lease);
                    _activeLease = execute.Lease;
                }
                return start;
            }
        }

        public void Complete(SimulationTickLease lease)
        {
            lock (_gate)
            {
                RequireActiveLease(lease);
                try { _driver.Complete(lease); }
                finally { _activeLease = null; }
            }
        }

        public void Abort(SimulationTickLease lease, Exception error)
        {
            if (error == null) throw new ArgumentNullException(nameof(error));
            lock (_gate)
            {
                RequireActiveLease(lease);
                try { _driver.Abort(lease, error); }
                finally { _activeLease = null; }
            }
        }

        void INativeExecutionCompletionPort.CompleteNativeExecution(
            SimulationTickLease lease)
        {
            lock (_gate)
            {
                GenerationSimulationDriver driver = _driver
                    ?? throw new InvalidOperationException(
                        "The active generation has no simulation driver.");
                if (driver is INativeExecutionCompletionPort completion)
                    completion.CompleteNativeExecution(lease);
            }
        }

        private void BeginTransition(
            CanonicalEpochGeneration generation,
            GenerationSimulationLoopBindingPhase phase)
        {
            if (generation.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(generation));
            lock (_gate)
            {
                if (_phase != GenerationSimulationLoopBindingPhase.Detached)
                    throw new InvalidOperationException(
                        "A generation loop binding is already active.");
                _generation = generation;
                _phase = phase;
            }
        }

        private void RequirePhaseAndGeneration(
            GenerationSimulationLoopBindingPhase phase,
            CanonicalEpochGeneration generation)
        {
            if (_phase != phase)
                throw new InvalidOperationException(
                    "The generation loop binding phase does not permit this transition.");
            RequireGeneration(generation);
        }

        private void RequireGeneration(CanonicalEpochGeneration generation)
        {
            if (_generation != generation)
                throw new InvalidOperationException(
                    "The generation loop binding rejects a stale generation.");
        }

        private void RequireLease(SimulationTickLease lease)
        {
            if (lease == null || lease.CanonicalGeneration != _generation)
                throw new InvalidOperationException(
                    "The loop lease does not identify the exact active generation.");
        }

        private void RequireActiveLease(SimulationTickLease lease)
        {
            if (!ReferenceEquals(_activeLease, lease))
                throw new InvalidOperationException(
                    "Only the exact process-owned active lease may finish.");
            RequireLease(lease);
        }

        private void RequireNoActiveLease()
        {
            if (_activeLease != null)
                throw new InvalidOperationException(
                    "An active simulation lease prevents generation transition.");
        }
    }
}
