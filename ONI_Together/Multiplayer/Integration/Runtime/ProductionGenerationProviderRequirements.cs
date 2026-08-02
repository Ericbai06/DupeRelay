using System;
using System.Collections.Generic;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    /// <summary>
    /// How a generation provider requirement is proven.
    /// </summary>
    internal enum ProductionGenerationProviderProof
    {
        /// <summary>
        /// The pre-root evidence graph already owns the value, so the requirement is
        /// checkable before any generation provider is constructed.
        /// </summary>
        Evidence,

        /// <summary>
        /// The requirement is proven by successfully constructing the provider from
        /// its exact owner. <see cref="ProductionGenerationProviderInputs"/> fails
        /// closed per provider id, and that construction fault is the blocker.
        /// A requirement of this kind is never satisfiable by inspecting evidence,
        /// so it must not be evaluated as a pre-construction gate.
        /// </summary>
        Construction
    }

    internal sealed class ProductionGenerationProviderRequirement
    {
        internal string ProviderId { get; }
        internal string RequiredOwnerType { get; }
        internal string DetailId { get; }
        internal ProductionGenerationProviderProof Proof { get; }

        internal ProductionGenerationProviderRequirement(
            string providerId,
            string requiredOwnerType,
            string detailId,
            ProductionGenerationProviderProof proof)
        {
            ProviderId = Require(providerId, nameof(providerId));
            RequiredOwnerType = Require(
                requiredOwnerType, nameof(requiredOwnerType));
            DetailId = Require(detailId, nameof(detailId));
            Proof = proof;
        }

        /// <summary>
        /// Evaluates the requirement against pre-root evidence. Only
        /// <see cref="ProductionGenerationProviderProof.Evidence"/> requirements can
        /// be decided here; construction-proven requirements report satisfied so the
        /// pre-gate cannot terminate a boot it is unable to evaluate.
        /// </summary>
        internal bool IsSatisfiedByEvidence(
            ProductionGenerationRootEvidence evidence)
        {
            if (evidence == null) throw new ArgumentNullException(nameof(evidence));
            return Proof != ProductionGenerationProviderProof.Evidence
                || evidence.Protocol.NativeLayout != null;
        }

        private static string Require(string value, string parameter)
            => string.IsNullOrWhiteSpace(value)
                ? throw new ArgumentException(
                    "Generation provider requirement value is required.",
                    parameter)
                : value;
    }

    internal static class ProductionGenerationProviderRequirements
    {
        private static readonly IReadOnlyList<ProductionGenerationProviderRequirement>
            Requirements = Create();

        internal static IReadOnlyList<ProductionGenerationProviderRequirement> All
            => Requirements;

        private static IReadOnlyList<ProductionGenerationProviderRequirement> Create()
        {
            var requirements = new[]
            {
                Required(
                    ProductionGenerationAssemblyProviderIds.SimulationFactory,
                    "IFreshGenesisNativeStepPlanSource and generation state owners",
                    "fresh_generation_plan_and_state_owners_unavailable"),
                Required(
                    ProductionGenerationAssemblyProviderIds.CommandPlaneFactory,
                    "persistent-root command-plane owners",
                    "persistent_root_command_plane_owners_unavailable"),
                Required(
                    ProductionGenerationAssemblyProviderIds.GenesisExecutor,
                    "persistent-root capture and control owners",
                    "persistent_root_genesis_owners_unavailable"),
                Required(
                    ProductionGenerationAssemblyProviderIds.FreshHostOrigins,
                    "generation tick and state-hash owners",
                    "fresh_origin_generation_owners_unavailable"),
                Required(
                    ProductionGenerationAssemblyProviderIds.FreshHostControlInputs,
                    "P13GenerationDependencies",
                    "p13_generation_dependencies_unavailable"),
                Required(
                    ProductionGenerationAssemblyProviderIds.ClientSessionStart,
                    "generation projection and root load owners",
                    "client_start_generation_owners_unavailable"),
                Required(
                    ProductionGenerationAssemblyProviderIds.ClientControlInputs,
                    "P13GenerationDependencies",
                    "p13_generation_dependencies_unavailable"),
                new ProductionGenerationProviderRequirement(
                    ProductionGenerationAssemblyProviderIds.NativeLayout,
                    "ICanonicalNativeLayoutPort",
                    "canonical_native_layout_owner_unavailable",
                    ProductionGenerationProviderProof.Evidence)
            };
            Validate(requirements);
            return Array.AsReadOnly(requirements);
        }

        /// <summary>
        /// Resolves the requirement a construction fault belongs to, so an absent
        /// owner surfaces with the same provider id and detail id the root gate uses.
        /// </summary>
        internal static bool TryResolve(
            string providerId,
            out ProductionGenerationProviderRequirement requirement)
        {
            foreach (ProductionGenerationProviderRequirement candidate in Requirements)
            {
                if (string.Equals(
                        candidate.ProviderId, providerId, StringComparison.Ordinal))
                {
                    requirement = candidate;
                    return true;
                }
            }
            requirement = null;
            return false;
        }

        private static ProductionGenerationProviderRequirement Required(
            string providerId,
            string ownerType,
            string detailId)
            => new ProductionGenerationProviderRequirement(
                providerId,
                ownerType,
                detailId,
                ProductionGenerationProviderProof.Construction);

        private static void Validate(
            IReadOnlyList<ProductionGenerationProviderRequirement> requirements)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (ProductionGenerationProviderRequirement requirement in requirements)
            {
                if (requirement == null || !ids.Add(requirement.ProviderId))
                    throw new InvalidOperationException(
                        "Generation provider requirements must be unique.");
            }
            if (ids.Count != ProductionGenerationAssemblyProviderIds.RootBlockers.Count)
                throw new InvalidOperationException(
                    "Generation provider requirements are not closed over root blockers.");
            foreach (string providerId in ProductionGenerationAssemblyProviderIds.RootBlockers)
            {
                if (!ids.Contains(providerId))
                    throw new InvalidOperationException(
                        "Generation provider requirement is missing: " + providerId + ".");
            }
        }
    }
}
