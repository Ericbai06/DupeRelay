using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class GameOperations
    {
        private static JObject BuildUtilityPath(JObject args, BuildingDef def)
        {
            List<int> cells;
            if (args["cells"] == null) cells = new List<int> { RequireCell(args) };
            else
            {
                if (args["cell"] != null || args["x"] != null || args["y"] != null)
                    throw new BridgeException("INVALID_ARGUMENT", "Supply utility cells or one cell/x/y position.");
                if (!(args["cells"] is JArray requested) || requested.Count < 1 || requested.Count > 128)
                    throw new BridgeException("INVALID_ARGUMENT", "Utility cells must contain 1..128 integer cell indices.");
                cells = requested.Select(value => RequireCell(new JObject { ["cell"] = value.DeepClone() })).ToList();
            }
            UtilityPathContract.Validate(cells, Grid.WidthInCells);
            if (args["orientation"] != null && RequiredString(args, "orientation") != Orientation.Neutral.ToString())
                throw new BridgeException("INVALID_ARGUMENT", "Utility paths use the native Neutral orientation.");
            if (args["facadeId"] != null)
                throw new BridgeException("UNSUPPORTED_ARGUMENT", "Facade selection is not supported by the build operation; use the native build UI.");
            int priority = Int(args, "priority", 5, 1, 9);
            var availability = BuildingBlockers(def, ignoreMaterialAvailability: true);
            if (availability.Count != 0)
                throw new BridgeException("BUILD_UNAVAILABLE", "Utility cannot currently be ordered: " + string.Join(", ", availability.Values<string>()));
            // Validate the requested material even for reconnection, but do not require
            // unused inventory when every cell already has the same item and material.
            var selected = SelectBuildMaterials(def, args["materials"] as JArray, requireAvailable: false);
            bool requiresConstruction = UtilityPathContract.RequiresConstruction(cells.Select(cell => MatchingUtilityItem(cell, def, selected)).ToArray());
            var blockers = BuildingBlockers(def, ignoreMaterialAvailability: !requiresConstruction);
            if (blockers.Count != 0)
                throw new BridgeException("BUILD_UNAVAILABLE", "Utility cannot currently be ordered: " + string.Join(", ", blockers.Values<string>()));
            if (requiresConstruction && !MaterialSelector.AllowInsufficientMaterialBuild() && !def.MaterialsAvailable(selected, ClusterManager.Instance.activeWorld))
                throw new BridgeException("INSUFFICIENT_MATERIAL", "Selected materials are insufficient for new utility construction under the current game setting.");
            BaseUtilityBuildTool native = def.BuildingComplete.GetComponent<Wire>() != null
                ? (BaseUtilityBuildTool)WireBuildTool.Instance : UtilityBuildTool.Instance;
            if (native == null || PlayerController.Instance == null || SelectTool.Instance == null || ToolMenu.Instance?.PriorityScreen == null)
                throw new BridgeException("UI_UNAVAILABLE", "Native utility building tools are not ready.");
            if (PlayerController.Instance.ActiveTool is DragTool active && active.Dragging)
                throw new BridgeException("INPUT_BUSY", "Finish the current physical drag before ordering a utility path.");
            var priorityScreen = ToolMenu.Instance.PriorityScreen;
            var previousPriority = priorityScreen.GetLastSelectedPriority();
            var buildingPriorityScreen = PlanScreen.Instance.ProductInfoScreen?.materialSelectionPanel?.PriorityScreen;
            PrioritySetting? previousBuildingPriority = buildingPriorityScreen?.GetLastSelectedPriority();
            bool activated = false;
            try
            {
                SelectTool.Instance.Activate();
                activated = true;
                PlanScreen.Instance.CopyBuildingOrder(def, "DEFAULT_FACADE");
                var productScreen = PlanScreen.Instance.ProductInfoScreen;
                buildingPriorityScreen = productScreen?.materialSelectionPanel?.PriorityScreen;
                if (productScreen == null || productScreen.currentDef != def || buildingPriorityScreen == null)
                    throw new BridgeException("UI_UNAVAILABLE", "The native utility menu could not initialize its material and priority controls.");
                if (!previousBuildingPriority.HasValue) previousBuildingPriority = buildingPriorityScreen.GetLastSelectedPriority();
                buildingPriorityScreen.SetScreenPriority(new PrioritySetting(PriorityScreen.PriorityClass.basic, priority), false);
                activated = true;
                native.Activate(def, selected, "DEFAULT_FACADE");
                // A normal drag initializes native path validity and dispatches BuildPath
                // from OnLeftClickUp. The multiplayer mod captures that exact entry.
                native.OnMouseMove(Grid.CellToPosCBC(cells[0], Grid.SceneLayer.Building));
                native.OnLeftClickDown(Grid.CellToPosCBC(cells[0], Grid.SceneLayer.Building));
                foreach (int cell in cells.Skip(1))
                    InvokeKnown(native, "OnDragTool", new[] { typeof(int), typeof(int) }, new object[] { cell, 0 });
                native.OnLeftClickUp(Grid.CellToPosCBC(cells[cells.Count - 1], Grid.SceneLayer.Building));
            }
            finally
            {
                try { if (activated) SelectTool.Instance.Activate(); }
                finally
                {
                    try
                    {
                        if (buildingPriorityScreen != null && previousBuildingPriority.HasValue)
                            buildingPriorityScreen.SetScreenPriority(previousBuildingPriority.Value, false);
                    }
                    finally { priorityScreen.SetScreenPriority(previousPriority, false); }
                }
            }
            return new JObject {
                ["status"] = "native_path_dispatched", ["buildingId"] = def.PrefabID,
                ["cells"] = new JArray(cells), ["priority"] = priority,
                ["orientation"] = Orientation.Neutral.ToString(), ["materials"] = new JArray(selected.Select(tag => tag.ToString())),
                ["connectionOnly"] = !requiresConstruction,
                ["observations"] = new JArray(cells.Select(cell => new JObject {
                    ["cell"] = cell, ["matchingUtilityPresent"] = MatchingUtilityItem(cell, def, selected),
                    ["constructionPresent"] = ConstructionObjectsAt(cell, def).Any()
                })),
                ["note"] = "The native continuous utility drag was dispatched through BuildPath. Multiplayer may apply it later. Read state to verify connections and orders; new pieces require normal duplicant construction."
            };
        }

    }
}
