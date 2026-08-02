using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Host.Simulation;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class FreshGenerationSimulationBindings
    {
        internal CanonicalNativeStepPlan GenesisPlan { get; }
        internal FreshGenesisTickPorts TickPorts { get; }

        internal FreshGenerationSimulationBindings(
            CanonicalNativeStepPlan genesisPlan,
            FreshGenesisTickPorts tickPorts)
        {
            GenesisPlan = genesisPlan
                ?? throw new ArgumentNullException(nameof(genesisPlan));
            TickPorts = tickPorts
                ?? throw new ArgumentNullException(nameof(tickPorts));
        }
    }

    public sealed class GenerationSimulationAggregateOwner : IDisposable
    {
        private readonly object _gate = new object();
        private bool _disposed;

        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public GenerationSimulationAggregate Aggregate { get; }
        public GenesisSimulationAggregate Genesis { get; }
        internal GenerationSimulationDriver Driver { get; }
        internal GenerationSimulationServices Services { get; }
        internal GenerationNativeStepPlanState NativeStepPlans { get; }
        internal GenerationRoleSimulationLoopSlot RoleLoop { get; }
        internal FreshGenesisTickTransaction FreshGenesisTickTransaction { get; }

        private GenerationSimulationAggregateOwner(
            CanonicalEpochGeneration generation,
            GenerationSimulationParts parts)
        {
            CanonicalGeneration = generation.Value > 0
                ? generation
                : throw new ArgumentOutOfRangeException(nameof(generation));
            if (parts == null) throw new ArgumentNullException(nameof(parts));
            Driver = parts.Driver;
            Services = parts.Services;
            NativeStepPlans = parts.NativePlans;
            RoleLoop = parts.RoleLoop;
            Aggregate = new GenerationSimulationAggregate(
                this, generation, parts);
        }

        private GenerationSimulationAggregateOwner(
            FreshHostGenesisOrigin origin,
            GenerationSimulationParts parts,
            FreshGenerationSimulationBindings bindings)
        {
            if (origin == null) throw new ArgumentNullException(nameof(origin));
            if (parts == null) throw new ArgumentNullException(nameof(parts));
            if (bindings == null) throw new ArgumentNullException(nameof(bindings));
            CanonicalEpochGeneration generation = origin.CanonicalGeneration;
            CanonicalGeneration = generation.Value > 0
                ? generation
                : throw new ArgumentOutOfRangeException(nameof(origin));
            Driver = parts.Driver;
            Services = parts.Services;
            NativeStepPlans = parts.NativePlans;
            RoleLoop = parts.RoleLoop;
            Genesis = new GenesisSimulationAggregate(
                this,
                origin,
                new FreshGenesisSimulationViewParts(
                    parts,
                    bindings.GenesisPlan));
            Aggregate = Genesis;
            FreshGenesisTickTransaction = new FreshGenesisTickTransaction(
                this,
                bindings.TickPorts);
        }

        internal static GenerationSimulationAggregateOwner CreateFresh(
            FreshHostGenesisOrigin origin,
            GenerationSimulationParts parts,
            FreshGenerationSimulationBindings bindings)
            => new GenerationSimulationAggregateOwner(
                origin,
                parts,
                bindings);

        internal static GenerationSimulationAggregateOwner CreateClient(
            CanonicalEpochGeneration generation,
            GenerationSimulationParts parts)
            => new GenerationSimulationAggregateOwner(
                generation,
                parts);

        internal GenesisSimulationAggregate RequireFreshGenesis()
        {
            lock (_gate)
            {
                RequireLive();
                return Genesis ?? throw new InvalidOperationException(
                    "Client generation owner has no fresh genesis view.");
            }
        }

        internal void DisposeExact(GenerationSimulationAggregate aggregate)
        {
            if (!ReferenceEquals(Aggregate, aggregate))
                throw new InvalidOperationException(
                    "Only the exact owned simulation aggregate may release this generation.");
            Dispose();
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                Driver.Dispose();
                Services.RandomState.ResetSessionBinding();
                _disposed = true;
            }
        }

        private void RequireLive()
        {
            if (_disposed)
                throw new ObjectDisposedException(
                    nameof(GenerationSimulationAggregateOwner));
        }
    }
}
