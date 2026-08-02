using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class FreshGenesisSimulationViewParts
    {
        internal GenerationSimulationParts Simulation { get; }
        internal CanonicalNativeStepPlan Plan { get; }

        internal FreshGenesisSimulationViewParts(
            GenerationSimulationParts simulation,
            CanonicalNativeStepPlan plan)
        {
            Simulation = simulation
                ?? throw new ArgumentNullException(nameof(simulation));
            Plan = plan ?? throw new ArgumentNullException(nameof(plan));
        }
    }

    public sealed class GenesisSimulationAggregate : GenerationSimulationAggregate
    {
        public FreshHostGenesisOrigin Origin { get; }
        public CanonicalNativeStepPlan GenesisPlan { get; }

        internal GenesisSimulationAggregate(
            GenerationSimulationAggregateOwner owner,
            FreshHostGenesisOrigin origin,
            FreshGenesisSimulationViewParts parts)
            : base(
                owner,
                origin?.CanonicalGeneration ?? default,
                parts?.Simulation)
        {
            Origin = origin ?? throw new ArgumentNullException(nameof(origin));
            GenesisPlan = parts.Plan;
        }
    }
}
