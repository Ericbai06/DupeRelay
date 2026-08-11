using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Host.Genesis;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class GenerationSimulationParts
    {
        internal GenerationSimulationDriver Driver { get; }
        internal GenerationSimulationServices Services { get; }
        internal GenerationNativeStepPlanState NativePlans { get; }
        internal GenerationRoleSimulationLoopSlot RoleLoop { get; }

        internal GenerationSimulationParts(
            GenerationSimulationDriver driver,
            GenerationSimulationServices services,
            GenerationSimulationBindings bindings)
        {
            Driver = driver ?? throw new ArgumentNullException(nameof(driver));
            Services = services ?? throw new ArgumentNullException(nameof(services));
            if (bindings == null)
                throw new ArgumentNullException(nameof(bindings));
            NativePlans = bindings.NativePlans;
            RoleLoop = bindings.RoleLoop;
        }
    }

    internal sealed class GenerationSimulationBindings
    {
        internal GenerationNativeStepPlanState NativePlans { get; }
        internal GenerationRoleSimulationLoopSlot RoleLoop { get; }

        internal GenerationSimulationBindings(
            GenerationNativeStepPlanState nativePlans,
            GenerationRoleSimulationLoopSlot roleLoop)
        {
            NativePlans = nativePlans
                ?? throw new ArgumentNullException(nameof(nativePlans));
            RoleLoop = roleLoop ?? throw new ArgumentNullException(nameof(roleLoop));
        }
    }

    public class GenerationSimulationAggregate : IDisposable
    {
        public GenerationSimulationAggregateOwner Owner { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public GenerationSimulationDriver Driver { get; }
        public ICanonicalDeterministicStatePort DeterministicState
            => Services.DeterministicState;
        internal GenerationSimulationServices Services { get; }
        internal GenerationNativeStepPlanState NativePlans { get; }
        internal GenerationRoleSimulationLoopSlot RoleLoop { get; }

        internal GenerationSimulationAggregate(
            GenerationSimulationAggregateOwner owner,
            CanonicalEpochGeneration generation,
            GenerationSimulationParts parts)
        {
            Owner = owner ?? throw new ArgumentNullException(nameof(owner));
            CanonicalGeneration = generation.Value > 0
                ? generation
                : throw new ArgumentOutOfRangeException(nameof(generation));
            if (parts == null) throw new ArgumentNullException(nameof(parts));
            Driver = parts.Driver;
            Services = parts.Services;
            NativePlans = parts.NativePlans;
            RoleLoop = parts.RoleLoop;
        }

        internal void BindRoleLoop(ISimulationLoopSink loop)
            => RoleLoop.BindRole(loop);

        public void Dispose() => Owner.DisposeExact(this);
    }

    internal sealed class GenerationRoleSimulationLoopSlot
        : ISimulationLoopSink
    {
        private readonly object _gate = new object();
        private readonly CanonicalEpochGeneration _generation;
        private readonly FreshHostGenesisOrigin _genesis;
        private readonly CanonicalNativeStepPlan _genesisPlan;
        private ISimulationLoopSink _role;
        private SimulationTickLease _genesisLease;
        private bool _genesisCompleted;

        internal GenerationRoleSimulationLoopSlot(
            CanonicalEpochGeneration generation,
            FreshHostGenesisOrigin genesis,
            CanonicalNativeStepPlan genesisPlan)
        {
            _generation = generation.Value > 0
                ? generation
                : throw new ArgumentOutOfRangeException(nameof(generation));
            _genesis = genesis;
            _genesisPlan = genesisPlan;
        }

        internal void BindRole(ISimulationLoopSink role)
        {
            if (role == null) throw new ArgumentNullException(nameof(role));
            if (ReferenceEquals(this, role))
                throw new InvalidOperationException(
                    "Generation role loop cannot bind to itself.");
            lock (_gate)
            {
                if (_role != null || _genesisLease != null
                    || (_genesis != null && !_genesisCompleted))
                {
                    throw new InvalidOperationException(
                        "Generation role loop cannot bind before exact genesis completion.");
                }
                _role = role;
            }
        }

        public SimulationTickStart Begin(NativeSimulationInvocation invocation)
        {
            lock (_gate)
            {
                if (_role != null) return _role.Begin(invocation);
                if (_genesis == null)
                    return new SimulationTickStart.Skip();
                if (_genesisCompleted || _genesisLease != null
                    || invocation is not NativeSimulationInvocation.ArmedCanonicalPlan armed
                    || !ReferenceEquals(armed.Plan, _genesisPlan))
                {
                    throw new InvalidOperationException(
                        "Genesis role loop accepts one exact ControlCut native plan.");
                }
                _genesisLease = new SimulationTickLease(
                    _generation,
                    _genesis.CutTick,
                    checked(_genesis.InitialJournalCommitment
                        .LastPublishedCommandSequence + 1),
                    _genesisPlan);
                return new SimulationTickStart.Execute(_genesisLease);
            }
        }

        public void Complete(SimulationTickLease lease)
        {
            lock (_gate)
            {
                if (_role != null) { _role.Complete(lease); return; }
                RequireGenesisLease(lease);
                _genesisLease = null;
                _genesisCompleted = true;
            }
        }

        public void Abort(SimulationTickLease lease, Exception error)
        {
            if (error == null) throw new ArgumentNullException(nameof(error));
            lock (_gate)
            {
                if (_role != null) { _role.Abort(lease, error); return; }
                RequireGenesisLease(lease);
                _genesisLease = null;
                throw new InvalidOperationException(
                    "Fresh genesis native execution aborted.", error);
            }
        }

        private void RequireGenesisLease(SimulationTickLease lease)
        {
            if (!ReferenceEquals(_genesisLease, lease))
                throw new InvalidOperationException(
                    "Only the exact genesis native lease may finish.");
        }
    }

    internal sealed class GenerationNativeStepPlanState
        : IGenerationNativeStepPlanPort
    {
        private readonly object _gate = new object();
        private readonly CanonicalEpochGeneration _generation;
        private readonly ICanonicalNativeStepPlanPort _native;
        private readonly bool _retainPlanAfterExecution;
        private CanonicalNativeStepPlan _armed;
        private SimulationTickLease _activeLease;
        private bool _cleared;

        internal GenerationNativeStepPlanState(
            CanonicalEpochGeneration generation,
            ICanonicalNativeStepPlanPort native,
            bool retainPlanAfterExecution)
        {
            _generation = generation.Value > 0
                ? generation
                : throw new ArgumentOutOfRangeException(nameof(generation));
            _native = native ?? throw new ArgumentNullException(nameof(native));
            _retainPlanAfterExecution = retainPlanAfterExecution;
        }

        public void Arm(
            CanonicalEpochGeneration generation,
            CanonicalNativeStepPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            lock (_gate)
            {
                if (_cleared || generation != _generation)
                    throw new InvalidOperationException(
                        "Native plan arm targets a stale generation.");
                if (_armed != null)
                    throw new InvalidOperationException(
                        "A generation native plan is already armed.");
                _armed = plan;
                _native.Arm(plan);
            }
        }

        public bool TryArmIdle(
            CanonicalEpochGeneration generation,
            CanonicalNativeStepPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            lock (_gate)
            {
                if (_cleared || generation != _generation) return false;
                if (_armed != null) return ReferenceEquals(_armed, plan);
                _armed = plan;
                _native.Arm(plan);
                return true;
            }
        }

        internal bool IsExactArmed(CanonicalNativeStepPlan plan)
        {
            lock (_gate)
                return !_cleared && ReferenceEquals(_armed, plan);
        }

        internal void BeginLease(
            SimulationTickLease lease,
            CanonicalNativeStepPlan plan)
        {
            if (lease == null) throw new ArgumentNullException(nameof(lease));
            lock (_gate)
            {
                if (_activeLease != null
                    || lease.CanonicalGeneration != _generation
                    || !ReferenceEquals(_armed, plan)
                    || !ReferenceEquals(lease.NativeStepPlan, plan))
                {
                    throw new InvalidOperationException(
                        "Native plan lease does not match the exact armed generation plan.");
                }
                _activeLease = lease;
            }
        }

        internal void CompleteLease(SimulationTickLease lease)
            => FinishLease(lease, _retainPlanAfterExecution);

        internal void AbortLease(SimulationTickLease lease)
            => FinishLease(lease, false);

        internal void RearmAfterNativeExecution(SimulationTickLease lease)
        {
            lock (_gate)
            {
                if (!_retainPlanAfterExecution)
                    return;
                if (_cleared
                    || _activeLease != null
                    || lease == null
                    || !ReferenceEquals(_armed, lease.NativeStepPlan))
                {
                    throw new InvalidOperationException(
                        "Only the exact completed host plan may be rearmed.");
                }
                try
                {
                    _native.Arm(_armed);
                }
                catch
                {
                    _armed = null;
                    _cleared = true;
                    throw;
                }
            }
        }

        private void FinishLease(
            SimulationTickLease lease,
            bool retainPlan)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_activeLease, lease)
                    || !ReferenceEquals(_armed, lease?.NativeStepPlan))
                {
                    throw new InvalidOperationException(
                        "Only the exact native-plan lease may consume an arm.");
                }
                _activeLease = null;
                if (!retainPlan)
                    _armed = null;
            }
        }

        internal void Clear()
        {
            lock (_gate)
            {
                if (_activeLease != null)
                    throw new InvalidOperationException(
                        "An active native-plan lease cannot be cleared.");
                _native.Clear();
                _armed = null;
                _cleared = true;
            }
        }
    }
}
