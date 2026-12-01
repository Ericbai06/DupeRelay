using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class GameOperations
    {
        private static JObject Buildings(JObject args)
        {
            var offset = Int(args, "offset", 0, 0, int.MaxValue);
            var limit = Int(args, "limit", 50, 1, 1000);
            var search = args["search"] == null ? "" : RequiredString(args, "search");
            var includeMaterials = Bool(args, "includeMaterials", true);
            var definitions = Assets.BuildingDefs.Where(def => def != null &&
                (search.Length == 0 || def.PrefabID.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                 def.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(def => def.PrefabID, StringComparer.Ordinal).ToArray();
            var rows = new JArray();
            foreach (var def in definitions.Skip(offset).Take(limit))
            {
                var blockers = BuildingBlockers(def);
                var row = new JObject {
                    ["buildingId"] = def.PrefabID, ["name"] = def.Name,
                    ["width"] = def.WidthInCells, ["height"] = def.HeightInCells,
                    ["layer"] = def.ObjectLayer.ToString(), ["placementRule"] = def.BuildLocationRule.ToString(),
                    ["researched"] = Db.Get().TechItems.IsTechItemComplete(def.PrefabID),
                    ["dlcAvailable"] = Game.IsCorrectDlcActiveForCurrentSave(def),
                    ["canOrder"] = blockers.Count == 0, ["blockers"] = blockers,
                    ["initialOrientation"] = def.InitialOrientation.ToString(),
                    ["orientations"] = new JArray(BuildingOrientations(def).Select(value => value.ToString())),
                    ["placementRequiresValidation"] = true
                };
                if (includeMaterials) row["ingredients"] = BuildingIngredients(def);
                rows.Add(row);
            }
            return new JObject {
                ["buildings"] = rows, ["offset"] = offset, ["total"] = definitions.Length,
                ["nextOffset"] = (long)offset + rows.Count < definitions.Length ? (JToken)(offset + rows.Count) : JValue.CreateNull(),
                ["allowInsufficientMaterials"] = MaterialSelector.AllowInsufficientMaterialBuild(),
                ["note"] = "canOrder describes menu requirements only. Location, selected material and rotation are checked when ordering."
            };
        }

        private static JObject Build(JObject args)
        {
            var buildingId = RequiredString(args, "buildingId");
            var def = Assets.GetBuildingDef(buildingId);
            if (def == null) throw new BridgeException("UNKNOWN_BUILDING", "Unknown buildingId. Read state.buildings for valid IDs.");
            if (def.isKAnimTile && def.isUtility) return BuildUtilityPath(args, def);
            if (args["cells"] != null)
                throw new BridgeException("INVALID_ARGUMENT", "cells paths are supported only for utility tiles such as wires and pipes; ordinary buildings require one cell/x/y.");
            var blockers = BuildingBlockers(def);
            if (blockers.Count != 0)
                throw new BridgeException("BUILD_UNAVAILABLE", "Building cannot currently be ordered: " + string.Join(", ", blockers.Values<string>()));
            var cell = RequireCell(args);
            var orientationText = args["orientation"] == null ? def.InitialOrientation.ToString() : RequiredString(args, "orientation");
            if (!Enum.TryParse<Orientation>(orientationText, false, out var orientation) ||
                orientation.ToString() != orientationText || !BuildingOrientations(def).Contains(orientation))
                throw new BridgeException("INVALID_ARGUMENT", "orientation must be one of the orientations returned by state.buildings.");
            var priority = Int(args, "priority", 5, 1, 9);
            if (args["facadeId"] != null)
                throw new BridgeException("UNSUPPORTED_ARGUMENT", "Facade selection is not supported by the build operation; use the native build UI.");
            var selected = SelectBuildMaterials(def, args["materials"] as JArray);
            foreach (var placementOffset in def.PlacementOffsets)
            {
                var rotated = Rotatable.GetRotatedCellOffset(placementOffset, orientation);
                if (!Grid.IsCellOffsetValid(cell, rotated))
                    throw new BridgeException("INVALID_LOCATION", "The building footprint extends outside the world.");
                RequireCell(new JObject { ["cell"] = Grid.OffsetCell(cell, rotated) });
            }
            if (BuildTool.Instance == null || PlayerController.Instance == null || SelectTool.Instance == null || ToolMenu.Instance?.PriorityScreen == null)
                throw new BridgeException("UI_UNAVAILABLE", "Native building tools are not ready.");
            var before = new HashSet<int>(ConstructionObjectsAt(cell, def).Select(go => go.GetInstanceID()));
            var priorityScreen = ToolMenu.Instance.PriorityScreen;
            var previousPriority = priorityScreen.GetLastSelectedPriority();
            var buildingPriorityScreen = PlanScreen.Instance.ProductInfoScreen?.materialSelectionPanel?.PriorityScreen;
            PrioritySetting? previousBuildingPriority = buildingPriorityScreen == null
                ? (PrioritySetting?)null : buildingPriorityScreen.GetLastSelectedPriority();
            // The native preview's position and rotation are required for logic-port validation.
            // Calling TryPlace with the prefab would validate its prefab position instead.
            var activated = false;
            GameObject placed = null;
            Prioritizable prioritizable = null;
            var result = NativeBuildDispatchResult.Run(
                () =>
                {
                    try
                    {
                        // Clear any existing preview using its original definition before switching.
                        SelectTool.Instance.Activate();
                        activated = true;
                        // The native menu initializes ProductInfoScreen and its material/priority
                        // panels. BuildTool.PostProcessBuild reads that priority panel even when
                        // the building has never previously been selected in this session.
                        PlanScreen.Instance.CopyBuildingOrder(def, "DEFAULT_FACADE");
                        var productScreen = PlanScreen.Instance.ProductInfoScreen;
                        buildingPriorityScreen = productScreen?.materialSelectionPanel?.PriorityScreen;
                        if (productScreen == null || productScreen.currentDef != def || buildingPriorityScreen == null)
                            throw new BridgeException("UI_UNAVAILABLE", "The native building menu could not initialize this building's material and priority controls.");
                        if (!previousBuildingPriority.HasValue)
                            previousBuildingPriority = buildingPriorityScreen.GetLastSelectedPriority();
                        buildingPriorityScreen.SetScreenPriority(new PrioritySetting(PriorityScreen.PriorityClass.basic, priority), false);
                        // Menu selection may choose a remembered material for its preview. Always
                        // replace it with the independently validated request before placing.
                        BuildTool.Instance.Activate(def, selected, "DEFAULT_FACADE");
                        BuildTool.Instance.SetToolOrientation(orientation);
                        BuildTool.Instance.OnMouseMove(Grid.CellToPosCBC(cell, Grid.SceneLayer.Building));
                        InvokeKnown(BuildTool.Instance, "OnDragTool", new[] { typeof(int), typeof(int) }, new object[] { cell, 0 });
                    }
                    finally
                    {
                        try
                        {
                            if (activated) BuildTool.Instance.Deactivate();
                        }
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
                },
                () =>
                {
                    placed = ConstructionObjectsAt(cell, def).FirstOrDefault(go => !before.Contains(go.GetInstanceID()));
                    if (placed == null) return null;
                    prioritizable = placed.GetComponent<Prioritizable>();
                    if (prioritizable != null)
                        prioritizable.SetMasterPriority(new PrioritySetting(PriorityScreen.PriorityClass.basic, priority));
                    return Describe(placed);
                });
            result["buildingId"] = def.PrefabID;
            result["cell"] = cell;
            result["orientation"] = orientation.ToString();
            result["materials"] = new JArray(selected.Select(tag => tag.ToString()));
            result["requestedPriority"] = priority;
            result["priority"] = prioritizable == null ? JValue.CreateNull() : (JToken)priority;
            result["materialsAvailable"] = def.MaterialsAvailable(selected, ClusterManager.Instance.activeWorld);
            return result;
        }

        private static JArray BuildingBlockers(BuildingDef def, bool ignoreMaterialAvailability = false)
        {
            var blockers = new JArray();
            if (def.Deprecated || def.DebugOnly || !def.ShouldShowInBuildMenu()) blockers.Add("not_in_normal_build_menu");
            if (!Game.IsCorrectDlcActiveForCurrentSave(def)) blockers.Add("dlc_unavailable");
            if (!Db.Get().TechItems.IsTechItemComplete(def.PrefabID)) blockers.Add("research_required");
            if (def.BuildingPreview == null || def.BuildingUnderConstruction == null || def.BuildingComplete == null || def.CraftRecipe == null)
                blockers.Add("construction_recipe_unavailable");
            if (DebugHandler.InstantBuildMode || Game.Instance.SandboxModeActive) blockers.Add("normal_gameplay_required");
            if (PlanScreen.Instance == null) blockers.Add("build_menu_unavailable");
            else if (def.BuildingComplete != null && def.CraftRecipe != null)
            {
                // Query the native rule evaluator instead of its periodically refreshed UI cache.
                var state = (PlanScreen.RequirementsState)InvokeKnown(PlanScreen.Instance, "GetBuildableStateForDef",
                    new[] { typeof(BuildingDef) }, new object[] { def });
                if (state != PlanScreen.RequirementsState.Complete &&
                    !(state == PlanScreen.RequirementsState.Materials && (MaterialSelector.AllowInsufficientMaterialBuild() || ignoreMaterialAvailability)))
                    blockers.Add("menu_" + state.ToString());
            }
            return blockers;
        }

        private static JArray BuildingIngredients(BuildingDef def)
        {
            var result = new JArray();
            if (def.CraftRecipe == null) return result;
            foreach (var ingredient in def.CraftRecipe.Ingredients)
            {
                var options = new JArray();
                foreach (var material in MaterialSelector.GetValidMaterials(ingredient.tag, true).Distinct())
                {
                    if (!DiscoveredResources.Instance.IsDiscovered(material)) continue;
                    options.Add(new JObject {
                        ["material"] = material.ToString(),
                        ["available"] = ClusterManager.Instance.activeWorld.worldInventory.GetAmount(material, includeRelatedWorlds: true)
                    });
                }
                result.Add(new JObject {
                    ["category"] = ingredient.tag.ToString(), ["amount"] = ingredient.amount,
                    ["discoveredMaterials"] = options
                });
            }
            return result;
        }

        private static List<Tag> SelectBuildMaterials(BuildingDef def, JArray requested, bool requireAvailable = true)
        {
            var ingredients = def.CraftRecipe.Ingredients;
            if (requested == null || requested.Count != ingredients.Count || requested.Count == 0)
                throw new BridgeException("INVALID_ARGUMENT", "materials must contain exactly one material ID for each catalog ingredient, in ingredient order.");
            var selected = new List<Tag>();
            for (var index = 0; index < ingredients.Count; index++)
            {
                if (requested[index].Type != JTokenType.String)
                    throw new BridgeException("INVALID_ARGUMENT", "Every material ID must be a string.");
                var id = requested[index].Value<string>();
                var material = MaterialSelector.GetValidMaterials(ingredients[index].tag, true)
                    .FirstOrDefault(tag => string.Equals(tag.ToString(), id, StringComparison.Ordinal));
                if (material == Tag.Invalid || !DiscoveredResources.Instance.IsDiscovered(material))
                    throw new BridgeException("INVALID_MATERIAL", "Material " + id + " is not a discovered material for ingredient " + index + ".");
                if (index == 0 && ElementLoader.GetElement(material) == null)
                    throw new BridgeException("INVALID_MATERIAL", "The primary construction material must be an element.");
                selected.Add(material);
            }
            if (requireAvailable && !MaterialSelector.AllowInsufficientMaterialBuild() && !def.MaterialsAvailable(selected, ClusterManager.Instance.activeWorld))
                throw new BridgeException("INSUFFICIENT_MATERIAL", "Selected materials are insufficient for this order under the current game setting.");
            return selected;
        }

        private static IEnumerable<Orientation> BuildingOrientations(BuildingDef def)
        {
            yield return def.InitialOrientation;
            var rotatable = def.BuildingPreview == null ? null : def.BuildingPreview.GetComponent<Rotatable>();
            if (rotatable == null || rotatable.permittedRotations == PermittedRotations.Unrotatable) yield break;
            var candidates = new List<Orientation> { Orientation.Neutral };
            switch (rotatable.permittedRotations)
            {
                case PermittedRotations.R90: candidates.Add(Orientation.R90); break;
                case PermittedRotations.R360:
                    candidates.AddRange(new[] { Orientation.R90, Orientation.R180, Orientation.R270 }); break;
                case PermittedRotations.FlipH: candidates.Add(Orientation.FlipH); break;
                case PermittedRotations.FlipV: candidates.Add(Orientation.FlipV); break;
            }
            foreach (var candidate in candidates)
                if (candidate != def.InitialOrientation) yield return candidate;
        }

        private static IEnumerable<GameObject> ConstructionObjectsAt(int cell, BuildingDef def)
        {
            // The native tool creates and activates the construction object immediately.
            // Rotatable construction registers Grid.Objects later in OnSpawn, so neither
            // the anchor nor a footprint scan can confirm the order in this callback.
            // Scene components also cover bridges whose grid entries are only at ports.
            foreach (var construction in UnityEngine.Object.FindObjectsByType<Constructable>(FindObjectsSortMode.None))
            {
                if (construction == null || !construction.gameObject.activeInHierarchy) continue;
                var go = construction.gameObject;
                var building = go.GetComponent<Building>();
                if (building != null && building.Def == def && Grid.PosToCell(go) == cell) yield return go;
            }
        }
    }
}
