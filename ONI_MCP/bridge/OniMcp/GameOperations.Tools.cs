using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class GameOperations
    {
        private static readonly string[] toolNames = { "dig", "cancel", "deconstruct", "sweep", "mop", "priority", "disinfect", "harvest", "empty_pipe", "build", "attack", "capture", "move", "copy_settings", "disconnect", "place" };

        private static DragTool NativeTool(string name)
        {
            switch (name)
            {
                case "dig": return DigTool.Instance;
                case "cancel": return CancelTool.Instance;
                case "deconstruct": return DeconstructTool.Instance;
                case "sweep": return ClearTool.Instance;
                case "mop": return MopTool.Instance;
                case "priority": return PrioritizeTool.Instance;
                case "disinfect": return DisinfectTool.Instance;
                case "harvest": return HarvestTool.Instance;
                case "empty_pipe": return EmptyPipeTool.Instance;
                default: throw new BridgeException("invalid_argument", "Unknown tool. Supported tools: " + string.Join(", ", toolNames));
            }
        }

        private static JObject Tool(JObject args)
        {
            string name = RequiredString(args, "tool");
            if (DebugHandler.InstantBuildMode || Game.Instance.SandboxModeActive)
                throw new BridgeException("normal_gameplay_required", "Semantic tools require normal gameplay with sandbox and instant-build mode disabled.");
            if (name == "build") return Build(args);
            if (name == "move") return MoveObject(args);
            if (name == "copy_settings") return CopySettings(args);
            if (name == "disconnect") return Disconnect(args);
            if (name == "place") return Place(args);
            bool areaMark = name == "attack" || name == "capture";
            DragTool native = areaMark ? null : NativeTool(name);
            if ((!areaMark && native == null) || ToolMenu.Instance?.PriorityScreen == null) throw new BridgeException("unavailable", "Native tool is not ready.");
            if (name == "attack" && FactionManager.Instance == null) throw new BridgeException("unavailable", "Native faction manager is unavailable.");
            if (name == "dig" && !(InterfaceTool.ActiveConfig.DigAction is Klei.Input.MarkCellDigAction))
                throw new BridgeException("normal_gameplay_required", "Digging requires the game's normal mark-for-dig action; release any debug modifier.");

            List<int> cells = ToolCells(args);
            int priority = Int(args, "priority", 5, 1, 9);
            bool harvest = Bool(args, "harvest", true);
            bool mark = Bool(args, "mark", true);

            FieldInfo priorityField = typeof(PriorityScreen).GetField("lastSelectedPriority", BindingFlags.Instance | BindingFlags.NonPublic);
            if (priorityField == null) throw new BridgeException("unsupported_game_version", "Native tool priority field is unavailable.");
            FieldInfo filterField = native is FilteredDragTool
                ? typeof(FilteredDragTool).GetField("currentFilters", BindingFlags.Instance | BindingFlags.NonPublic) : null;
            FieldInfo harvestField = name == "harvest" ? typeof(HarvestTool).GetField("options", BindingFlags.Instance | BindingFlags.NonPublic) : null;
            if (native is FilteredDragTool && filterField == null || name == "harvest" && harvestField == null)
                throw new BridgeException("unsupported_game_version", "Native tool filter fields are unavailable.");
            object previousPriority = priorityField.GetValue(ToolMenu.Instance.PriorityScreen);
            object previousFilters = filterField?.GetValue(native);
            object previousHarvest = harvestField?.GetValue(native);
            ToolParameterMenu.ToggleData[] filters = null;
            if (filterField != null)
                filters = ToolFilters((FilteredDragTool)native, args);
            else if (args["filters"] != null) throw new BridgeException("invalid_argument", "This tool does not support filters.");

            var outcomes = new JArray();
            bool allDispatched = true;
            try
            {
                priorityField.SetValue(ToolMenu.Instance.PriorityScreen, new PrioritySetting(PriorityScreen.PriorityClass.basic, priority));
                if (filterField != null) filterField.SetValue(native, filters);
                if (harvestField != null)
                    harvestField.SetValue(native, new[] {
                        new ToolParameterMenu.ToggleData("HARVEST_WHEN_READY", harvest ? ToolParameterMenu.ToggleState.On : ToolParameterMenu.ToggleState.Off),
                        new ToolParameterMenu.ToggleData("DO_NOT_HARVEST", harvest ? ToolParameterMenu.ToggleState.Off : ToolParameterMenu.ToggleState.On) });
                foreach (int cell in cells)
                {
                    try
                    {
                        if (areaMark)
                        {
                            Vector2I xy = Grid.CellToXY(cell);
                            var min = new Vector2(xy.x, xy.y);
                            var max = new Vector2(xy.x + 1, xy.y + 1);
                            if (name == "attack") AttackTool.MarkForAttack(min, max, mark);
                            else CaptureTool.MarkForCapture(min, max, mark);
                        }
                        else InvokeKnown(native, "OnDragTool", new[] { typeof(int), typeof(int) }, new object[] { cell, 0 });
                        // CancelTool also cancels attack/capture marks in its native release callback.
                        if (name == "cancel")
                        {
                            Vector3 position = Grid.CellToPosCBC(cell, Grid.SceneLayer.Move);
                            InvokeKnown(native, "OnDragComplete", new[] { typeof(Vector3), typeof(Vector3) }, new object[] { position, position });
                        }
                        var outcome = new JObject { ["cell"] = cell, ["dispatched"] = true,
                            ["digOrdered"] = Grid.Objects[cell, (int)ObjectLayer.DigPlacer] != null,
                            ["mopOrdered"] = Grid.Objects[cell, (int)ObjectLayer.MopPlacer] != null };
                        if (areaMark) outcome["targets"] = MarkedTargets(cell, name);
                        outcomes.Add(outcome);
                    }
                    catch (Exception ex)
                    {
                        // Earlier cells may already have orders; return an explicit partial outcome and never retry.
                        outcomes.Add(new JObject { ["cell"] = cell, ["dispatched"] = false, ["error"] = ex.Message,
                            ["effectMayHaveOccurred"] = true });
                        allDispatched = false;
                        break;
                    }
                }
            }
            finally
            {
                priorityField.SetValue(ToolMenu.Instance.PriorityScreen, previousPriority);
                if (filterField != null) filterField.SetValue(native, previousFilters);
                if (harvestField != null) harvestField.SetValue(native, previousHarvest);
            }
            return new JObject { ["tool"] = name, ["allDispatched"] = allDispatched, ["requestedCells"] = cells.Count,
                ["attemptedCells"] = outcomes.Count, ["outcomes"] = outcomes,
                ["result"] = "Native tool callbacks dispatched. The game can refuse or ignore an inapplicable cell. Orders require duplicant work; read state.cells/state.objects to verify resulting state." };
        }

        private static List<int> ToolCells(JObject args)
        {
            if (args["cells"] == null) return new List<int> { RequireCell(args) };
            if (args["cell"] != null || args["x"] != null || args["y"] != null)
                throw new BridgeException("invalid_argument", "Supply either cells or a single cell/x/y position.");
            if (!(args["cells"] is JArray values) || values.Count == 0 || values.Count > 256)
                throw new BridgeException("invalid_argument", "cells must contain between 1 and 256 integer cell indices.");
            return values.Select(value => RequireCell(new JObject { ["cell"] = value.DeepClone() })).Distinct().ToList();
        }

        private static JObject Place(JObject args)
        {
            foreach (JProperty property in args.Properties())
                if (property.Name != "tool" && property.Name != "cell" && property.Name != "x" && property.Name != "y")
                    throw new BridgeException("invalid_argument", "place accepts only one cell or x/y position for the currently active placement workflow.");
            PlaceTool tool = PlaceTool.Instance;
            if (tool == null || PlayerController.Instance == null || PlayerController.Instance.ActiveTool != tool || !tool.isActiveAndEnabled)
                throw new BridgeException("placement_inactive", "Open the normal deployment/placement control first; the native PlaceTool must be active.");
            if (tool.Dragging) throw new BridgeException("input_busy", "Finish the current physical placement drag before submitting a placement.");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo sourceField = typeof(PlaceTool).GetField("source", flags);
            FieldInfo activeField = typeof(PlaceTool).GetField("active", flags);
            FieldInfo callbackField = typeof(PlaceTool).GetField("onPlacedCallback", flags);
            if (sourceField == null || activeField == null || callbackField == null)
                throw new BridgeException("unsupported_game_version", "Native active placement fields are unavailable.");
            var source = sourceField.GetValue(tool) as Placeable;
            if (source == null || !(bool)activeField.GetValue(tool) || !(callbackField.GetValue(tool) is Delegate))
                throw new BridgeException("placement_inactive", "The native placement workflow has no current source or completion callback.");
            // Landers are held in rocket storage and can target a newly visited surface.
            // Preserve Placeable's world, foundation and sky checks instead of imposing
            // the normal dig/build visibility restriction on this separate workflow.
            int cell = RequireCell(args, revealed: false);
            if (!source.IsValidPlaceLocation(cell, out string reason))
                throw new BridgeException("invalid_placement", "The native placement rules reject this cell: " + reason);
            string sourceName = source.GetComponent<KPrefabID>()?.PrefabTag.ToString() ?? source.name;
            var result = new JObject {
                ["tool"] = "place", ["cell"] = cell, ["worldId"] = Grid.WorldIdx[cell],
                ["revealed"] = Grid.IsVisible(cell), ["sourcePrefab"] = sourceName,
                ["placementValid"] = true, ["readbackRequired"] = true
            };
            try
            {
                InvokeKnown(tool, "OnDragTool", new[] { typeof(int), typeof(int) }, new object[] { cell, 0 });
                result["dispatched"] = true;
                result["placementToolExited"] = !tool || PlayerController.Instance == null || PlayerController.Instance.ActiveTool != tool;
                result["note"] = "The active native placement callback was dispatched. Deployment and any required crew work still complete through the normal game simulation.";
            }
            catch (Exception error)
            {
                result["dispatched"] = false;
                result["error"] = error.Message;
                result["effectMayHaveOccurred"] = true;
            }
            return result;
        }

        private static ToolParameterMenu.ToggleData[] ToolFilters(FilteredDragTool native, JObject args)
        {
            object[] parameters = { null };
            InvokeKnown(native, "GetDefaultFilters", new[] { typeof(ToolParameterMenu.ToggleData[]).MakeByRefType() }, parameters);
            var filters = (ToolParameterMenu.ToggleData[])parameters[0];
            if (args["filters"] == null) return filters;
            if (!(args["filters"] is JArray values) || values.Count == 0 || values.Count > 16 || values.Any(v => v.Type != JTokenType.String))
                throw new BridgeException("invalid_argument", "filters must be a nonempty array of filter names. See system.capabilities.");
            var requested = new HashSet<string>(values.Values<string>(), StringComparer.Ordinal);
            string unknown = requested.FirstOrDefault(f => !filters.Any(known => known.name == f));
            if (unknown != null) throw new BridgeException("invalid_argument", "Unknown filter " + unknown + ". Allowed: " + string.Join(", ", filters.Select(f => f.name)));
            foreach (var filter in filters) filter.state = requested.Contains(filter.name) ? ToolParameterMenu.ToggleState.On : ToolParameterMenu.ToggleState.Off;
            return filters;
        }

        private static JArray MarkedTargets(int cell, string tool)
        {
            var result = new JArray();
            if (tool == "attack")
            {
                foreach (var target in Components.FactionAlignments.Items.Where(t => t != null && Grid.PosToCell(t) == cell).Take(100))
                    result.Add(new JObject { ["objectRef"] = Reference(target.gameObject), ["name"] = target.GetComponent<KSelectable>()?.GetName(),
                        ["attackOrdered"] = target.IsPlayerTargeted() });
            }
            else
            {
                foreach (var target in Components.Capturables.Items.Where(t => t != null && Grid.PosToCell(t) == cell).Take(100))
                    result.Add(new JObject { ["objectRef"] = Reference(target.gameObject), ["name"] = target.GetComponent<KSelectable>()?.GetName(),
                        ["captureOrdered"] = target.IsMarkedForCapture, ["capturable"] = target.IsCapturable() });
            }
            return result;
        }

        private static JObject Disconnect(JObject args)
        {
            if (args["fromCell"] == null || args["toCell"] == null)
                throw new BridgeException("invalid_argument", "disconnect requires fromCell and toCell: two orthogonally adjacent revealed cell indices.");
            int from = RequireCell(new JObject { ["cell"] = args["fromCell"].DeepClone() });
            int to = RequireCell(new JObject { ["cell"] = args["toCell"].DeepClone() });
            Vector2I a = Grid.CellToXY(from), b = Grid.CellToXY(to);
            if (Math.Abs(a.x - b.x) + Math.Abs(a.y - b.y) != 1)
                throw new BridgeException("invalid_argument", "Disconnect endpoints must be orthogonally adjacent.");
            var tool = DisconnectTool.Instance;
            if (tool == null) throw new BridgeException("unavailable", "Native disconnect tool is unavailable.");
            if (tool.Dragging) throw new BridgeException("input_busy", "Finish the current disconnect drag before issuing another operation.");
            FieldInfo filtersField = typeof(FilteredDragTool).GetField("currentFilters", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo downField = typeof(DragTool).GetField("downPos", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo axisField = typeof(DragTool).GetField("dragAxis", BindingFlags.Instance | BindingFlags.NonPublic);
            if (filtersField == null || downField == null || axisField == null)
                throw new BridgeException("unsupported_game_version", "Native disconnect drag fields are unavailable.");
            var filters = ToolFilters(tool, args);
            object previousFilters = filtersField.GetValue(tool), previousDown = downField.GetValue(tool), previousAxis = axisField.GetValue(tool);
            var result = new JObject { ["tool"] = "disconnect", ["fromCell"] = from, ["toCell"] = to, ["readbackRequired"] = true };
            try
            {
                filtersField.SetValue(tool, filters);
                Vector3 start = Grid.CellToPosCCC(from, Grid.SceneLayer.Move);
                Vector3 end = Grid.CellToPosCCC(to, Grid.SceneLayer.Move);
                // Native SnapToLine reads these fields, even when OnDragComplete receives positions.
                downField.SetValue(tool, start);
                axisField.SetValue(tool, Enum.ToObject(axisField.FieldType, -1));
                result["before"] = ConnectionsAt(tool, from, to);
                try
                {
                    InvokeKnown(tool, "OnDragComplete", new[] { typeof(Vector3), typeof(Vector3) }, new object[] { start, end });
                    result["dispatched"] = true;
                }
                catch (Exception ex)
                {
                    result["dispatched"] = false;
                    result["effectMayHaveOccurred"] = true;
                    result["error"] = ex.Message;
                }
                result["after"] = ConnectionsAt(tool, from, to);
            }
            finally
            {
                filtersField.SetValue(tool, previousFilters);
                downField.SetValue(tool, previousDown);
                axisField.SetValue(tool, previousAxis);
            }
            result["result"] = "Native disconnect callback processed the selected edge. Network rebuilding follows the game's update cycle; no buildings are deleted.";
            return result;
        }

        private static JArray ConnectionsAt(DisconnectTool tool, int first, int second)
        {
            var result = new JArray();
            foreach (int cell in new[] { first, second })
            {
                int other = cell == first ? second : first;
                Vector2I a = Grid.CellToXY(cell), b = Grid.CellToXY(other);
                UtilityConnections edge = b.x > a.x ? UtilityConnections.Right : b.x < a.x ? UtilityConnections.Left : b.y > a.y ? UtilityConnections.Up : UtilityConnections.Down;
                for (int layer = 0; layer < (int)ObjectLayer.NumLayers; layer++)
                {
                    GameObject obj = Grid.Objects[cell, layer];
                    if (obj == null || !tool.IsActiveLayer(tool.GetFilterLayerFromGameObject(obj))) continue;
                    Building building = obj.GetComponent<Building>();
                    var utility = building?.Def?.BuildingComplete?.GetComponent<IHaveUtilityNetworkMgr>();
                    if (utility.IsNullOrDestroyed()) continue;
                    UtilityConnections connections = utility.GetNetworkManager().GetConnections(cell, false);
                    result.Add(new JObject { ["cell"] = cell, ["layer"] = ((ObjectLayer)layer).ToString(), ["objectRef"] = Reference(obj),
                        ["connections"] = connections.ToString(), ["edgeConnected"] = (connections & edge) != 0,
                        ["hasTileVisualizer"] = obj.GetComponent<KAnimGraphTileVisualizer>() != null });
                }
            }
            return result;
        }
    }
}
