using System;
using System.Collections.Generic;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionGenerationRootEvidence
    {
        internal ProductionProcessIdentityGraph Identities { get; }
        internal ProductionProtocolGraph Protocol { get; }
        internal ProductionGenerationSlots Generation { get; }

        internal ProductionGenerationRootEvidence(
            ProductionProcessIdentityGraph identities,
            ProductionProtocolGraph protocol,
            ProductionGenerationSlots generation)
        {
            Identities = identities
                ?? throw new ArgumentNullException(nameof(identities));
            Protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
            Generation = generation
                ?? throw new ArgumentNullException(nameof(generation));
        }
    }

    internal sealed class ProductionGenerationProviderBlocker
    {
        internal string ProviderId { get; }
        internal string RequiredOwnerType { get; }
        internal string DetailId { get; }

        internal ProductionGenerationProviderBlocker(
            string providerId,
            string requiredOwnerType,
            string detailId)
        {
            ProviderId = Require(providerId, nameof(providerId));
            RequiredOwnerType = Require(
                requiredOwnerType, nameof(requiredOwnerType));
            DetailId = Require(detailId, nameof(detailId));
        }

        private static string Require(string value, string parameter)
            => string.IsNullOrWhiteSpace(value)
                ? throw new ArgumentException(
                    "Generation composition diagnostic value is required.",
                    parameter)
                : value;
    }

    internal sealed class ProductionGenerationRootCompositionResult
    {
        internal IReadOnlyList<ProductionGenerationProviderBlocker> Blockers
            { get; }
        internal bool CanBindAtomically => Blockers.Count == 0;

        internal ProductionGenerationRootCompositionResult(
            IReadOnlyList<ProductionGenerationProviderBlocker> blockers)
        {
            if (blockers == null) throw new ArgumentNullException(nameof(blockers));
            var copy = new ProductionGenerationProviderBlocker[blockers.Count];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < blockers.Count; index++)
            {
                ProductionGenerationProviderBlocker blocker = blockers[index]
                    ?? throw new ArgumentException(
                        "Generation composition blocker is absent.",
                        nameof(blockers));
                if (!ids.Add(blocker.ProviderId))
                    throw new ArgumentException(
                        "Generation composition blocker ids must be unique.",
                        nameof(blockers));
                copy[index] = blocker;
            }
            Blockers = Array.AsReadOnly(copy);
        }
    }

    internal static class ProductionGenerationRootComposition
    {
        internal static ProductionGenerationRootCompositionResult Compose(
            ProductionGenerationRootEvidence evidence)
        {
            if (evidence == null) throw new ArgumentNullException(nameof(evidence));
            if (evidence.Generation.HasOperationalAssembly)
            {
                return new ProductionGenerationRootCompositionResult(
                    Array.Empty<ProductionGenerationProviderBlocker>());
            }

            var blockers = new List<ProductionGenerationProviderBlocker>();
            foreach (ProductionGenerationProviderRequirement requirement
                     in ProductionGenerationProviderRequirements.All)
            {
                if (!requirement.IsSatisfiedByEvidence(evidence))
                    blockers.Add(Blocked(
                        requirement.ProviderId,
                        requirement.RequiredOwnerType,
                        requirement.DetailId));
            }
            return new ProductionGenerationRootCompositionResult(blockers);
        }

        /// <summary>
        /// Translates an absent-provider construction fault into the same blocker
        /// shape the evidence gate reports. Construction-proven providers fail closed
        /// here rather than at a pre-gate that cannot evaluate them.
        /// </summary>
        internal static ProductionGenerationRootCompositionResult FromAbsentProvider(
            string providerId)
        {
            if (!ProductionGenerationProviderRequirements.TryResolve(
                    providerId,
                    out ProductionGenerationProviderRequirement requirement))
            {
                throw new InvalidOperationException(
                    "An unmapped production generation provider failed to construct: "
                    + providerId + ".");
            }
            return new ProductionGenerationRootCompositionResult(
                new[]
                {
                    Blocked(
                        requirement.ProviderId,
                        requirement.RequiredOwnerType,
                        requirement.DetailId)
                });
        }

        private static ProductionGenerationProviderBlocker Blocked(
            string providerId,
            string requiredOwnerType,
            string detailId)
            => new ProductionGenerationProviderBlocker(
                providerId, requiredOwnerType, detailId);
    }

    internal sealed class ProductionGenerationRootCompositionException
        : InvalidOperationException
    {
        internal ProductionGenerationRootCompositionResult Result { get; }

        internal ProductionGenerationRootCompositionException(
            ProductionGenerationRootCompositionResult result)
            : base(CreateMessage(result))
        {
            Result = result;
        }

        internal ProductionGenerationRootCompositionException(
            ProductionGenerationRootCompositionResult result,
            Exception inner)
            : base(CreateMessage(result), inner)
        {
            Result = result;
        }

        private static string CreateMessage(
            ProductionGenerationRootCompositionResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            var diagnostics = new string[result.Blockers.Count];
            for (int index = 0; index < result.Blockers.Count; index++)
            {
                ProductionGenerationProviderBlocker blocker =
                    result.Blockers[index];
                diagnostics[index] = blocker.ProviderId + " requires "
                    + blocker.RequiredOwnerType + " (" + blocker.DetailId + ")";
            }
            return "Production generation providers cannot bind atomically: "
                + string.Join("; ", diagnostics) + ".";
        }
    }
}
