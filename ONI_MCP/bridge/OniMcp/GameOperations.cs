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
        private static readonly Dictionary<string, WeakReference<GameObject>> references = new Dictionary<string, WeakReference<GameObject>>();
        private static readonly Queue<string> referenceOrder = new Queue<string>();
        private static string referenceScope;

        public static JObject Execute(string method, JObject args)
        {
            args = args ?? new JObject();
            if (method == "game.input") return Input(args);
            BridgeRuntime.RequireWorld();
            switch (method)
            {
                case "state.overview": return Overview();
                case "state.cells": return Cells(args);
                case "state.objects": return Objects(args);
                case "state.inspect": return Inspect(args);
                case "state.buildings": return Buildings(args);
                case "game.pause": return Pause(args);
                case "game.speed": return Speed(args);
                case "game.camera": return Camera(args);
                case "game.select": return Select(args);
                case "game.starmap": return StarMap(args);
                case "game.tool": return Tool(args);
                case "game.research": return ResearchOperation(args);
                default: throw new BridgeException("unknown_method", "Unsupported game operation: " + method);
            }
        }

        private static int Int(JObject args, string name, int fallback, int min, int max)
        {
            JToken token = args[name];
            if (token == null) return fallback;
            if (token.Type != JTokenType.Integer || !long.TryParse(token.ToString(), out long value) || value < min || value > max)
                throw new BridgeException("invalid_argument", name + " must be an integer between " + min + " and " + max + ".");
            return (int)value;
        }

        private static bool Bool(JObject args, string name, bool fallback)
        {
            JToken token = args[name];
            if (token == null) return fallback;
            if (token.Type != JTokenType.Boolean) throw new BridgeException("invalid_argument", name + " must be boolean.");
            return token.Value<bool>();
        }

        private static string RequiredString(JObject args, string name)
        {
            JToken token = args[name];
            if (token == null || token.Type != JTokenType.String || string.IsNullOrWhiteSpace(token.Value<string>()) || token.Value<string>().Length > 256)
                throw new BridgeException("invalid_argument", name + " must be a nonempty string of at most 256 characters.");
            return token.Value<string>();
        }

        private static int RequireCell(JObject args, bool revealed = true)
        {
            int cell;
            if (args["cell"] != null)
            {
                if (args["x"] != null || args["y"] != null) throw new BridgeException("invalid_argument", "Supply either cell or x/y, not both.");
                cell = Int(args, "cell", -1, 0, Grid.CellCount - 1);
            }
            else
            {
                if (args["x"] == null || args["y"] == null) throw new BridgeException("invalid_argument", "Supply cell or both x and y in global grid coordinates.");
                int x = Int(args, "x", -1, 0, Grid.WidthInCells - 1);
                int y = Int(args, "y", -1, 0, Grid.HeightInCells - 1);
                cell = Grid.XYToCell(x, y);
            }
            if (!Grid.IsValidCell(cell) || Grid.WorldIdx[cell] != ClusterManager.Instance.activeWorldId)
                throw new BridgeException("invalid_cell", "Cell must belong to the active world.");
            if (revealed && !Grid.IsVisible(cell)) throw new BridgeException("unrevealed_cell", "Cell has not been revealed in normal gameplay.");
            return cell;
        }

        private static string Reference(GameObject obj)
        {
            string scope = BridgeRuntime.SessionId + ":" + BridgeRuntime.WorldGeneration + ":";
            if (referenceScope != scope)
            {
                referenceScope = scope;
                references.Clear();
                referenceOrder.Clear();
            }
            string key = scope + obj.GetInstanceID();
            if (!references.ContainsKey(key))
            {
                while (references.Count >= 8192) references.Remove(referenceOrder.Dequeue());
                references[key] = new WeakReference<GameObject>(obj);
                referenceOrder.Enqueue(key);
            }
            return key;
        }

        private static GameObject Resolve(JObject args)
        {
            string key = RequiredString(args, "objectRef");
            string scope = BridgeRuntime.SessionId + ":" + BridgeRuntime.WorldGeneration + ":";
            if (!key.StartsWith(scope, StringComparison.Ordinal) || !references.TryGetValue(key, out var weak) || !weak.TryGetTarget(out GameObject obj) || obj == null)
                throw new BridgeException("stale_reference", "Object reference has expired, been destroyed, or belongs to another session/world generation. Read state.objects again.");
            int cell = Grid.PosToCell(obj);
            if (!obj.activeInHierarchy || !Grid.IsValidCell(cell) || Grid.WorldIdx[cell] != ClusterManager.Instance.activeWorldId || !Grid.IsVisible(cell))
                throw new BridgeException("object_unavailable", "Object is not active and revealed in the current world.");
            return obj;
        }

        internal static GameObject ResolveObject(JObject args) => Resolve(args);

        internal static JObject DescribeObject(GameObject obj) => Describe(obj);

        // Reflection is restricted to names written into this bridge; no caller chooses a method or type.
        private static object InvokeKnown(object target, string method, Type[] types, object[] values)
        {
            if (target == null) throw new BridgeException("unavailable", "Native game control is unavailable.");
            MethodInfo callback = target.GetType().GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, types, null);
            if (callback == null) throw new BridgeException("unsupported_game_version", "Native callback is unavailable: " + target.GetType().Name + "." + method);
            try { return callback.Invoke(target, values); }
            catch (TargetInvocationException ex)
            {
                Exception cause = ex.InnerException ?? ex;
                throw new BridgeException("native_action_failed", target.GetType().Name + "." + method + ": " + cause.Message, cause);
            }
        }

        private static JObject Speed(JObject args)
        {
            if (args["speed"] == null) throw new BridgeException("invalid_argument", "speed is required (1, 2, or 3).");
            var screen = SpeedControlScreen.Instance;
            if (screen == null) throw new BridgeException("unavailable", "Speed control is unavailable.");
            screen.SetSpeed(Int(args, "speed", 1, 1, 3) - 1);
            return SpeedState();
        }

        private static JObject Camera(JObject args)
        {
            // Normal camera movement can pan across unrevealed cells without revealing them.
            int cell = RequireCell(args, revealed: false);
            CameraController camera = CameraController.Instance;
            if (camera == null) throw new BridgeException("unavailable", "Camera is unavailable.");
            Vector2I xy = Grid.CellToXY(cell);
            WorldContainer world = ClusterManager.Instance.activeWorld;
            if (xy.x < world.minimumBounds.x || xy.y < world.minimumBounds.y || xy.x > world.maximumBounds.x || xy.y > world.maximumBounds.y)
                throw new BridgeException("invalid_cell", "Camera target must be inside the active world's camera bounds.");
            // ZoomIn/ZoomOut use these exact native normal-play limits. The maximum
            // is mutable through SetMaxOrthographicSize, so the default constant is insufficient.
            FieldInfo maximumField = typeof(CameraController).GetField("maxOrthographicSize", BindingFlags.Instance | BindingFlags.NonPublic);
            if (maximumField == null) throw new BridgeException("unsupported_game_version", "Native camera zoom limits are unavailable.");
            float minimum = camera.minOrthographicSize;
            float maximum = (float)maximumField.GetValue(camera);
            if (float.IsNaN(minimum) || float.IsInfinity(minimum) || float.IsNaN(maximum) || float.IsInfinity(maximum) || maximum < minimum)
                throw new BridgeException("unavailable", "Native camera zoom limits are not initialized.");
            float zoom = Mathf.Clamp(camera.targetOrthographicSize, minimum, maximum);
            if (args["zoom"] != null)
            {
                JToken token = args["zoom"];
                if ((token.Type != JTokenType.Float && token.Type != JTokenType.Integer) ||
                    !double.TryParse(token.ToString(Newtonsoft.Json.Formatting.None), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double requested) ||
                    double.IsNaN(requested) || double.IsInfinity(requested) || requested < minimum || requested > maximum)
                    throw new BridgeException("invalid_argument", "zoom must be a finite number within the native limits [" +
                        minimum.ToString(System.Globalization.CultureInfo.InvariantCulture) + ", " + maximum.ToString(System.Globalization.CultureInfo.InvariantCulture) + "].");
                zoom = (float)requested;
            }
            if (float.IsNaN(zoom) || float.IsInfinity(zoom))
                throw new BridgeException("unavailable", "Native camera target zoom is not initialized.");
            camera.SetTargetPos(Grid.CellToPosCBC(cell, Grid.SceneLayer.Move), zoom, false);
            return new JObject { ["targetCell"] = cell, ["targetZoom"] = camera.targetOrthographicSize,
                ["zoomBounds"] = new JObject { ["minimum"] = minimum, ["maximum"] = maximum },
                ["transitioning"] = camera.isTargetPosSet };
        }

        private static JObject Select(JObject args)
        {
            var tool = SelectTool.Instance;
            if (tool == null) throw new BridgeException("unavailable", "Selection tool is unavailable.");
            if (Bool(args, "clear", false))
            {
                tool.Select(null, true);
                return new JObject { ["selected"] = null };
            }
            GameObject obj = Resolve(args);
            KSelectable selectable = obj.GetComponent<KSelectable>();
            if (selectable == null || !selectable.IsSelectable) throw new BridgeException("not_selectable", "Object is not currently selectable.");
            tool.Activate();
            tool.Select(selectable, true);
            if (Bool(args, "focus", true)) CameraController.Instance.CameraGoTo(obj.transform.position, 2f, false);
            return new JObject { ["selected"] = tool.selected == null ? null : Describe(tool.selected.gameObject) };
        }
    }
}
