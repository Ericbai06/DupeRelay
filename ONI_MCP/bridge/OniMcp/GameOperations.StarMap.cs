using System;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class GameOperations
    {
        private static JObject StarMap(JObject args)
        {
            string action = args["action"] == null ? "status" : RequiredString(args, "action");
            if (action != "status" && action != "zoom" && action != "focus")
                throw new BridgeException("invalid_argument", "Star-map action must be status, zoom or focus.");
            foreach (JProperty property in args.Properties())
                if (property.Name != "action" && !(action == "zoom" && property.Name == "zoom") &&
                    !(action == "focus" && (property.Name == "r" || property.Name == "q")) &&
                    !(action == "status" && (property.Name == "offset" || property.Name == "limit")))
                    throw new BridgeException("invalid_argument", "Unexpected argument for star-map " + action + ": " + property.Name);
            ClusterMapScreen screen = ClusterMapScreen.Instance;
            if (screen == null || ClusterGrid.Instance == null || !screen.IsScreenActive() || !screen.isActiveAndEnabled)
                throw new BridgeException("starmap_inactive", "Open the Spaced Out star map with the normal UI or ManageStarmap action first.");
            if (action == "status")
            {
                JObject status = StarMapStatus(screen);
                AddRevealedHexes(status, args);
                return status;
            }
            if (action == "focus")
            {
                // Native animated focus eventually calls SelectHex. Apply its final
                // view and selection synchronously, so changing to destination mode
                // on a later request cannot turn an old focus into a rocket order.
                if (screen.GetMode() != ClusterMapScreen.Mode.Default)
                    throw new BridgeException("starmap_selection_active", "Finish or cancel destination selection before focusing; native focus automatically selects the target hex.");
                if (args["r"] == null || args["q"] == null)
                    throw new BridgeException("invalid_argument", "focus requires integer axial coordinates r and q.");
                var location = new AxialI(Int(args, "r", 0, -10000, 10000), Int(args, "q", 0, -10000, 10000));
                if (!ClusterGrid.Instance.IsValidCell(location))
                    throw new BridgeException("invalid_hex", "The axial coordinates are outside the star-map grid.");
                if (ClusterGrid.Instance.GetCellRevealLevel(location) == ClusterRevealLevel.Hidden)
                    throw new BridgeException("unrevealed_hex", "Focus is limited to revealed or partially revealed star-map hexes.");
                ClusterMapHex hex = screen.GetClusterMapHexAtLocation(location);
                if (hex == null) throw new BridgeException("starmap_unavailable", "The target star-map hex has no active native visual.");
                StarMapZoom(screen, 150f);
                var map = StarMapRead<KScrollRect>(screen, "mapScrollRect");
                Vector3 worldPosition = AxialUtil.AxialToWorld(location.R, location.Q);
                map.content.localPosition = new Vector3(-worldPosition.x * 150f, -worldPosition.y * 150f, worldPosition.z);
                if (StarMapRead<ClusterMapHex>(screen, "m_selectedHex") != hex) screen.SelectHex(hex);
                JObject result = StarMapStatus(screen);
                result["action"] = action;
                result["requestedFocus"] = AxialPosition(location);
                result["dispatched"] = true;
                result["readbackRequired"] = true;
                result["sideEffects"] = "Focus immediately applies the native final view position at zoom 150 and invokes normal hex selection in Default mode. It cancels pending focus animation, selects the hex and its normal selectable entity, and does not issue a rocket destination order.";
                return result;
            }

            if (args["zoom"] == null) throw new BridgeException("invalid_argument", "zoom requires a native scale from 50 to 150.");
            return StarMapZoom(screen, StarMapZoomValue(args["zoom"]));
        }

        private static JObject StarMapZoom(ClusterMapScreen screen, float zoom)
        {
            FieldInfo currentField = StarMapField("m_currentZoomScale", typeof(float));
            FieldInfo targetField = StarMapField("m_targetZoomScale", typeof(float));
            FieldInfo movingField = StarMapField("movingToTargetNISPosition", typeof(bool));
            FieldInfo routineField = StarMapField("activeMoveToTargetRoutine", typeof(Coroutine));
            var scroll = StarMapRead<KScrollRect>(screen, "mapScrollRect");
            if (scroll == null || scroll.content == null)
                throw new BridgeException("starmap_unavailable", "The native star-map scroll view is unavailable.");
            RectTransform viewport = scroll.viewport != null ? scroll.viewport : scroll.transform as RectTransform;
            if (viewport == null) throw new BridgeException("starmap_unavailable", "The native star-map viewport is unavailable.");
            // Validate the fields used for the resulting observation before mutating.
            JObject before = StarMapStatus(screen);
            bool wasMoving = (bool)movingField.GetValue(screen);
            var routine = routineField.GetValue(screen) as Coroutine;
            if (routine != null) screen.StopCoroutine(routine);
            routineField.SetValue(screen, null);
            movingField.SetValue(screen, false);
            Canvas.ForceUpdateCanvases();
            Vector3 anchor = viewport.TransformPoint(viewport.rect.center);
            Vector3 previousLocalAnchor = scroll.content.InverseTransformPoint(anchor);
            currentField.SetValue(screen, zoom);
            targetField.SetValue(screen, zoom);
            scroll.content.localScale = new Vector3(zoom, zoom, 1f);
            Vector3 newLocalAnchor = scroll.content.InverseTransformPoint(anchor);
            scroll.content.localPosition += (newLocalAnchor - previousLocalAnchor) * zoom;
            JObject after = StarMapStatus(screen);
            after["action"] = "zoom";
            after["requestedZoom"] = zoom;
            after["previousZoom"] = before["zoom"];
            after["dispatched"] = true;
            after["readbackRequired"] = true;
            after["focusMovementWasActive"] = wasMoving;
            after["sideEffects"] = "Zoom is applied immediately around the star-map viewport center. Any pending native focus animation is canceled; the current selected hex is preserved.";
            return after;
        }

        private static float StarMapZoomValue(JToken token)
        {
            if (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)
                throw new BridgeException("invalid_argument", "zoom must be a finite number from 50 to 150.");
            double value = token.Value<double>();
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 50 || value > 150)
                throw new BridgeException("invalid_argument", "zoom must be a finite number from 50 to 150.");
            return (float)value;
        }

        private static JObject StarMapStatus(ClusterMapScreen screen)
        {
            var selectedHex = StarMapRead<ClusterMapHex>(screen, "m_selectedHex");
            var selected = StarMapRead<ClusterGridEntity>(screen, "m_selectedEntity");
            bool moving = StarMapRead<bool>(screen, "movingToTargetNISPosition");
            AxialI focusTarget = StarMapRead<AxialI>(screen, "selectOnMoveNISComplete");
            var scroll = StarMapRead<KScrollRect>(screen, "mapScrollRect");
            JToken selection = JValue.CreateNull();
            if (selected != null && ClusterGrid.Instance.IsValidCell(selected.Location) &&
                ClusterGrid.Instance.GetVisibleEntitiesAtCell(selected.Location).Contains(selected))
                selection = new JObject {
                    ["name"] = selected.GetComponent<KSelectable>()?.GetName() ?? selected.name,
                    ["location"] = AxialPosition(selected.Location), ["layer"] = selected.Layer.ToString()
                };
            return new JObject {
                ["active"] = true, ["mode"] = screen.GetMode().ToString(),
                ["zoom"] = StarMapRead<float>(screen, "m_currentZoomScale"),
                ["targetZoom"] = StarMapRead<float>(screen, "m_targetZoomScale"),
                ["zoomMin"] = 50, ["zoomMax"] = 150, ["focusMoving"] = moving,
                ["focusTarget"] = moving ? (JToken)AxialPosition(focusTarget) : JValue.CreateNull(),
                ["selectedHex"] = selectedHex != null ? (JToken)AxialPosition(selectedHex.location) : JValue.CreateNull(),
                ["selectedEntity"] = selection,
                ["viewOffset"] = scroll != null && scroll.content != null ? new JObject {
                    ["x"] = scroll.content.localPosition.x, ["y"] = scroll.content.localPosition.y
                } : null,
                ["coordinates"] = "Star-map axial r/q coordinates, distinct from colony x/y grid cells. Hidden entity contents are omitted."
            };
        }

        private static JObject AxialPosition(AxialI location)
        {
            var result = new JObject { ["r"] = location.R, ["q"] = location.Q };
            if (ClusterGrid.Instance != null && ClusterGrid.Instance.IsValidCell(location))
                result["revealLevel"] = ClusterGrid.Instance.GetCellRevealLevel(location).ToString();
            return result;
        }

        private static void AddRevealedHexes(JObject result, JObject args)
        {
            int offset = Int(args, "offset", 0, 0, 1000000);
            int limit = Int(args, "limit", 500, 1, 500);
            ClusterGrid grid = ClusterGrid.Instance;
            AxialI[] revealed = grid.cellContents.Keys
                .Where(location => grid.GetCellRevealLevel(location) != ClusterRevealLevel.Hidden)
                .OrderBy(location => location.R).ThenBy(location => location.Q).ToArray();
            var hexes = new JArray();
            foreach (AxialI location in revealed.Skip(offset).Take(limit))
            {
                // GetVisibleEntitiesAtCell applies the game's reveal and entity
                // visibility rules; never inspect the unfiltered cell contents.
                var visible = grid.GetVisibleEntitiesAtCell(location).Where(entity => entity != null).ToArray();
                var entities = new JArray();
                foreach (ClusterGridEntity entity in visible.Take(16))
                {
                    string name = entity.GetComponent<KSelectable>()?.GetName() ?? entity.name ?? "";
                    entities.Add(new JObject {
                        ["name"] = name.Length <= 256 ? name : name.Substring(0, 256),
                        ["layer"] = entity.Layer.ToString()
                    });
                }
                JObject hex = AxialPosition(location);
                hex["visibleEntities"] = entities;
                hex["visibleEntityCount"] = visible.Length;
                hex["entitiesTruncated"] = visible.Length > entities.Count;
                hexes.Add(hex);
            }
            int next = offset + hexes.Count;
            result["revealedHexes"] = hexes;
            result["total"] = revealed.Length;
            result["offset"] = offset;
            result["limit"] = limit;
            result["maxHexesPerPage"] = 500;
            result["nextOffset"] = next < revealed.Length ? (JToken)next : JValue.CreateNull();
            result["truncated"] = offset > 0 || next < revealed.Length;
            result["hexListing"] = "Revealed/partially revealed hexes, sorted by r then q; use these coordinates for focus. Each hex includes at most 16 native-visible entity names/layers. Hidden hexes and hidden entity contents are omitted.";
        }

        private static FieldInfo StarMapField(string name, Type type)
        {
            FieldInfo field = typeof(ClusterMapScreen).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null || field.FieldType != type)
                throw new BridgeException("unsupported_game_version", "Native star-map field is unavailable: " + name);
            return field;
        }

        private static T StarMapRead<T>(ClusterMapScreen screen, string name)
            => (T)StarMapField(name, typeof(T)).GetValue(screen);
    }
}
