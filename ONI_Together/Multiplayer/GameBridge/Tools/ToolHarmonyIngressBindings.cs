using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.GameBridge.Harmony;

namespace ONI_Together.Multiplayer.GameBridge.Tools
{
    public sealed class ToolHarmonyIngressBindings
    {
        private readonly IReadOnlyDictionary<string, HarmonyIngressBinding> _bindings;
        private readonly IReadOnlyList<HarmonyIngressBinding> _snapshot;

        public IReadOnlyList<HarmonyIngressBinding> Bindings => _snapshot;
        public IReadOnlyList<HarmonyIngressBinding> Snapshot => _snapshot;

        public HarmonyIngressBinding Attack => Require("tool.attack");
        public HarmonyIngressBinding Capture => Require("tool.capture");
        public HarmonyIngressBinding Build => Require("tool.build");
        public HarmonyIngressBinding UtilityBuild => Require("tool.utility-build");
        public HarmonyIngressBinding CopySettings => Require("tool.copy-settings");
        public HarmonyIngressBinding Disconnect => Require("tool.disconnect");
        public HarmonyIngressBinding Dig => Require("tool.dig");
        public HarmonyIngressBinding Move => Require("tool.move");
        public HarmonyIngressBinding EntityPriority => Require("tool.entity-priority");
        public HarmonyIngressBinding CancelConstruction
            => Require("building.cancel-construction");

        public ToolHarmonyIngressBindings(IEnumerable<HarmonyIngressBinding> bindings)
        {
            if (bindings == null)
                throw new ArgumentNullException(nameof(bindings));
            var indexed = new Dictionary<string, HarmonyIngressBinding>(
                StringComparer.Ordinal);
            foreach (HarmonyIngressBinding binding in bindings)
            {
                if (binding == null || !indexed.TryAdd(binding.TargetId, binding))
                    throw new InvalidOperationException(
                        "Tool Harmony ingress bindings must be non-null and unique.");
            }
            _bindings = indexed;
            _snapshot = Array.AsReadOnly(indexed.Values
                .OrderBy(binding => binding.TargetId, StringComparer.Ordinal)
                .ToArray());
            RequireCompleteCatalog();
        }

        public HarmonyIngressBinding CellDrag(CellDragToolKind kind)
            => kind switch
            {
                CellDragToolKind.Cancel => Require("tool.cancel"),
                CellDragToolKind.Clear => Require("tool.clear"),
                CellDragToolKind.Deconstruct => Require("tool.deconstruct"),
                CellDragToolKind.Disinfect => Require("tool.disinfect"),
                CellDragToolKind.EmptyPipe => Require("tool.empty-pipe"),
                CellDragToolKind.Harvest => Require("tool.harvest"),
                CellDragToolKind.Mop => Require("tool.mop"),
                CellDragToolKind.Prioritize => Require("tool.prioritize"),
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };

        public HarmonyIngressBinding BuildingLifecycle(BuildingLifecycleAction action)
            => action switch
            {
                BuildingLifecycleAction.QueueDeconstruction =>
                    Require("building.queue-deconstruction"),
                BuildingLifecycleAction.CancelDeconstruction =>
                    Require("building.cancel-deconstruction"),
                BuildingLifecycleAction.CancelConstruction => CancelConstruction,
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };

        public IReadOnlyList<HarmonyIngressBinding> CellDragNestedIngresses(
            CellDragToolKind kind)
            => kind switch
            {
                CellDragToolKind.Deconstruct => new[]
                {
                    BuildingLifecycle(BuildingLifecycleAction.QueueDeconstruction)
                },
                CellDragToolKind.Cancel => new[]
                {
                    BuildingLifecycle(BuildingLifecycleAction.CancelDeconstruction),
                    BuildingLifecycle(BuildingLifecycleAction.CancelConstruction)
                },
                _ => Array.Empty<HarmonyIngressBinding>()
            };

        private HarmonyIngressBinding Require(string targetId)
            => _bindings.TryGetValue(targetId, out HarmonyIngressBinding binding)
                ? binding
                : throw new InvalidOperationException(
                    "Missing exact tool Harmony ingress binding '" + targetId + "'.");

        private void RequireCompleteCatalog()
        {
            _ = Attack;
            _ = Capture;
            _ = Build;
            _ = UtilityBuild;
            _ = CopySettings;
            _ = Disconnect;
            _ = Dig;
            _ = Move;
            _ = EntityPriority;
            _ = CancelConstruction;
            foreach (CellDragToolKind kind in Enum.GetValues(typeof(CellDragToolKind)))
                _ = CellDrag(kind);
            _ = BuildingLifecycle(BuildingLifecycleAction.QueueDeconstruction);
            _ = BuildingLifecycle(BuildingLifecycleAction.CancelDeconstruction);
            if (_bindings.Count != 20)
                throw new InvalidOperationException(
                    "Tool Harmony ingress catalog contains unknown bindings.");
        }
    }
}
