using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.GameBridge.Native.World
{
    public sealed class WorldHarmonyIngressBindings
    {
        private readonly IReadOnlyDictionary<string, HarmonyIngressBinding> _bindings;
        private readonly IReadOnlyList<HarmonyIngressBinding> _snapshot;

        public IReadOnlyList<HarmonyIngressBinding> Bindings => _snapshot;
        public IReadOnlyList<HarmonyIngressBinding> Snapshot => _snapshot;

        public WorldHarmonyIngressBindings(IEnumerable<HarmonyIngressBinding> bindings)
        {
            if (bindings == null) throw new ArgumentNullException(nameof(bindings));
            var indexed = new Dictionary<string, HarmonyIngressBinding>(StringComparer.Ordinal);
            foreach (HarmonyIngressBinding binding in bindings)
            {
                if (binding == null || !indexed.TryAdd(binding.TargetId, binding))
                    throw new InvalidOperationException(
                        "World Harmony ingress bindings must be non-null and unique.");
            }
            _bindings = indexed;
            _snapshot = Array.AsReadOnly(indexed.Values
                .OrderBy(binding => binding.TargetId, StringComparer.Ordinal)
                .ToArray());
            RequireCompleteCatalog();
        }

        public HarmonyIngressBinding Require(string targetId)
            => _bindings.TryGetValue(targetId, out HarmonyIngressBinding binding)
                ? binding
                : throw new InvalidOperationException(
                    "Missing exact World Harmony ingress binding '" + targetId + "'.");

        private void RequireCompleteCatalog()
        {
            foreach (string targetId in NativeWorldIngressCatalog.TargetIds)
                _ = Require(targetId);
            if (_bindings.Count != NativeWorldIngressCatalog.TargetIds.Count)
                throw new InvalidOperationException(
                    "World Harmony ingress catalog contains unknown bindings.");
        }
    }

    public sealed class NativeWorldRuntimeDependencies
    {
        public LifecycleRegistry Lifecycles { get; }
        public NativeMutationGate MutationGate { get; }
        public NativeTargetHandlePort NativeTargets { get; }

        public NativeWorldRuntimeDependencies(
            LifecycleRegistry lifecycles,
            NativeMutationGate mutationGate,
            NativeTargetHandlePort nativeTargets)
        {
            Lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            MutationGate = mutationGate ?? throw new ArgumentNullException(nameof(mutationGate));
            NativeTargets = nativeTargets ?? throw new ArgumentNullException(nameof(nativeTargets));
        }
    }

    public sealed class NativeWorldHarmonyDependencies
    {
        public IHarmonyExecutionPermitIssuer PermitIssuer { get; }
        public WorldHarmonyIngressBindings IngressBindings { get; }

        public NativeWorldHarmonyDependencies(
            IHarmonyExecutionPermitIssuer permitIssuer,
            WorldHarmonyIngressBindings ingressBindings)
        {
            PermitIssuer = permitIssuer ?? throw new ArgumentNullException(nameof(permitIssuer));
            IngressBindings = ingressBindings
                ?? throw new ArgumentNullException(nameof(ingressBindings));
        }
    }

    public sealed class NativeWorldModuleDependencies
    {
        public LifecycleRegistry Lifecycles { get; }
        public NativeMutationGate MutationGate { get; }
        public NativeTargetHandlePort NativeTargets { get; }
        public IHarmonyExecutionPermitIssuer PermitIssuer { get; }
        public WorldHarmonyIngressBindings IngressBindings { get; }

        public NativeWorldModuleDependencies(
            NativeWorldRuntimeDependencies runtime,
            NativeWorldHarmonyDependencies harmony)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            if (harmony == null) throw new ArgumentNullException(nameof(harmony));
            Lifecycles = runtime.Lifecycles;
            MutationGate = runtime.MutationGate;
            NativeTargets = runtime.NativeTargets;
            PermitIssuer = harmony.PermitIssuer;
            IngressBindings = harmony.IngressBindings;
        }
    }

    public static class NativeWorldIngressCatalog
    {
        private const string IncubationStartTargetId = "world.incubation.go-to";
        private const string IncubationCompleteTargetId = "world.incubation.spawn-baby";

        internal static readonly IReadOnlyList<string> ProposalTargetIds = new[]
        {
            "world.assignment.change",
            "world.assignment.assign-default",
            "world.assignment.assign-slot",
            "world.assignment.unassign",
            "world.name.minion-set",
            "world.name.user-set",
            "world.research.click",
            "world.research.set-active",
            "world.red-alert.click",
            "world.speed.set",
            "world.speed.toggle-pause",
            "world.speed.unpause",
            "world.speed.pause",
            "world.config.filter-click",
            "world.config.filter-set",
            "world.config.mask-initial-request",
            "world.config.mask-initial-none",
            "world.config.mask-regular-request",
            "world.config.mask-request",
            "world.config.mask-cancel",
            "world.config.slider-set",
            "world.config.capacity",
            "world.config.threshold",
            "world.config.threshold-direction",
            "world.config.massage-activate",
            "world.config.massage-deactivate",
            "world.config.battery-activate",
            "world.config.battery-deactivate",
            "world.config.reservoir-activate",
            "world.config.reservoir-deactivate",
            "world.config.timer",
            "world.config.time-range",
            "world.config.storage-sweep",
            "world.config.queue-toggle",
            "world.config.receptacle-order",
            "world.config.plantable-order",
            "world.config.receptacle-cancel",
            "world.config.door-unseal",
            "world.config.uproot",
            "world.config.uproot-cancel",
            "world.config.recipe-increment",
            "world.config.recipe-decrement",
            "world.config.recipe-queue"
        };

        internal static readonly IReadOnlyList<string> TargetIds =
            new List<string>(ProposalTargetIds)
            {
                IncubationStartTargetId,
                IncubationCompleteTargetId
            };

        public static WorldHarmonyIngressBindings Bind(NativeHarmonyTargetCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var bindings = new List<HarmonyIngressBinding>(TargetIds.Count);
            foreach (string targetId in ProposalTargetIds)
            {
                (var proposalId, var executionId) = Route(targetId);
                bindings.Add(catalog.Bind(
                    targetId,
                    catalog.Describe(targetId),
                    proposalId,
                    executionId));
            }
            BindObservation(
                catalog,
                bindings,
                IncubationStartTargetId,
                WorldContractIds.IncubationStartReturnAdapter);
            BindObservation(catalog, bindings, IncubationCompleteTargetId);
            return new WorldHarmonyIngressBindings(bindings);
        }

        private static void BindObservation(
            NativeHarmonyTargetCatalog catalog,
            ICollection<HarmonyIngressBinding> bindings,
            string targetId,
            string proposalReturnAdapterId = "")
            => bindings.Add(catalog.BindHostNativeObservation(
                targetId,
                catalog.Describe(targetId, proposalReturnAdapterId),
                WorldContractIds.IncubationTransitionCommit));

        private static (ProposalRegistryId ProposalId, RegistryId ExecutionId) Route(
            string targetId)
        {
            if (targetId.StartsWith("world.assignment.", StringComparison.Ordinal))
                return (WorldContractIds.AssignmentProposal, WorldContractIds.AssignmentCommit);
            if (targetId.StartsWith("world.name.", StringComparison.Ordinal))
                return (WorldContractIds.EntityNameProposal, WorldContractIds.EntityNameCommit);
            if (targetId.StartsWith("world.research.", StringComparison.Ordinal))
                return (WorldContractIds.ResearchProposal, WorldContractIds.ResearchCommit);
            if (targetId == "world.red-alert.click")
                return (WorldContractIds.RedAlertProposal, WorldContractIds.RedAlertCommit);
            if (targetId.StartsWith("world.speed.", StringComparison.Ordinal))
                return (WorldContractIds.GameplaySpeedProposal, WorldContractIds.GameplaySpeedCommit);
            if (targetId.StartsWith("world.config.", StringComparison.Ordinal))
                return (WorldContractIds.BuildingConfigProposal,
                    WorldContractIds.BuildingConfigCommit);
            throw new InvalidOperationException("Unknown World Harmony ingress target: " + targetId);
        }
    }
}
