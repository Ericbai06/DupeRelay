using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Genesis;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class ProductionFreshGenesisNativeStepPlanSource
        : IFreshGenesisNativeStepPlanSource
    {
        public CanonicalNativeStepPlan Create(
            FreshHostGenesisOrigin origin,
            PreGenerationNativeTickFacts facts)
        {
            if (origin == null) throw new ArgumentNullException(nameof(origin));
            if (facts == null) throw new ArgumentNullException(nameof(facts));
            if (!ReferenceEquals(facts.WorldCompletion, origin.NativeCompletion)
                || facts.CanonicalGeneration != origin.CanonicalGeneration
                || facts.CutTick != origin.CutTick
                || string.IsNullOrWhiteSpace(
                    facts.NativeTimingAbiFingerprint)
                || facts.SourceFingerprint == null)
            {
                throw new InvalidOperationException(
                    "Canonical native plan requires the exact authenticated pre-generation timing facts.");
            }
            return new CanonicalNativeStepPlan(
                PreGenerationNativeTickFacts.SchemaVersion,
                facts.DeltaTime);
        }
    }
}
