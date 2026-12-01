using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OniAgentMcp
{
    /// <summary>Bounded observations and native UI callbacks, always called on the Unity thread.</summary>
    public static partial class UiOperations
    {
        private const int MaxNodes = 16000;
        private const int MaxElements = 2000;
        private const double SnapshotLifetimeSeconds = 30;
        private static readonly Dictionary<string, Snapshot> Snapshots = new Dictionary<string, Snapshot>();

        private sealed class Element
        {
            public Component Target;
            public JObject Description;
            public string Fingerprint;
        }

        private sealed class Snapshot
        {
            public string Id;
            public string Session;
            public string Generation;
            public System.DateTime Created;
            public List<Element> Elements = new List<Element>();
            public bool Truncated;
            public int Width;
            public int Height;
            public JObject Context;
        }

        public static JObject Execute(string method, JObject args)
        {
            args = args ?? new JObject();
            switch (method)
            {
                case "ui.snapshot": return ReadSnapshot(args);
                case "ui.action": return Act(args);
                case "ui.pointer": return Pointer(args);
                // Caller must defer this operation until WaitForEndOfFrame has resumed.
                case "ui.screenshot": return Screenshot(args);
                default: throw new BridgeException("unsupported_method", "Unknown UI operation: " + method);
            }
        }

        public static JObject Capabilities()
        {
            return JObject.Parse(@"{
              'operations': {
                'ui.snapshot': {
                  'description':'Read active canvas controls, labels and cached tooltip accessibility hints. Reuse snapshotId for stable pagination.',
                  'parameters':{'snapshotId':'optional string','offset':'integer >= 0, default 0','limit':'integer 1..200, default 100','query':'optional initial text/path filter, max 256 chars'},
                  'limits':{'elements':2000,'traversedNodes':16000,'snapshotSeconds':30,'retainedSnapshots':3}
                },
                'ui.action': {
                  'description':'Invoke an advertised native control action after reference, state and raycast validation. A fresh snapshot is required after each mutation.',
                  'parameters':{'snapshotId':'required string','elementId':'required snapshot element ID','action':'click | toggle | input | slider | dropdown | scroll','value':'toggle: boolean; input: string <= 1024; slider: finite number; dropdown: zero-based index; scroll: {x:number,y:number}'}
                },
                'ui.pointer': {
                  'description':'Dispatch Unity UI event-system callbacks at screen coordinates, including tooltip hover. Does not inject OS input or operate ONI world tools.',
                  'parameters':{'action':'click | scroll | drag | hover','x':'screen x; optional for hover exit','y':'screen y, bottom-left origin; optional for hover exit','phase':'hover only: enter | move | exit; default move','button':'left | right | middle; default left','deltaX':'scroll only, -100..100','deltaY':'scroll only, -100..100','endX':'drag only','endY':'drag only','steps':'drag only, 1..32, default 8'}
                },
                'ui.screenshot': {
                  'description':'Capture the composed frame at end of frame, as PNG base64.',
                  'parameters':{'maxWidth':'optional integer 320..1920, default 1280'}
                }
              },
              'coordinates':'Unity screen pixels, origin bottom-left; screenshot PNG viewer origin is top-left',
              'limitations':[
                'KToggle and raw pointer operations require game focus. Semantic KButton SignalClick and MultiToggle OnPointerClick work without focus.',
                'Visible means active canvas, nonzero alpha and bounds intersecting the screen; action additionally requires an unobstructed UI raycast sample.',
                'UI layout/value changes, selected game/details/map targets, active world/tool, planned building, scene/world changes, and bridge UI mutations invalidate affected references.',
                'Custom controls without supported Unity handlers and world-space gameplay tools need dedicated game operations.',
                'Pointer drags are synchronous event sequences. Hover tracks one synthetic UI pointer until moved or exited; physical mouse input may replace tooltip state.',
                'Cached tooltip reads never execute dynamic callbacks. Hover uses native enter/move/exit callbacks to refresh tooltips; visual layout may require two rendered frames.',
                'Generic semantic clicks are limited to explicitly recognized native types; delayed native controls require a later observation.',
                'ONI KScrollRect uses scroll delta y for both horizontal and vertical lists; movement is applied on a later frame.',
                'Text-link clicking, KButtonDrag asteroid carousels and ButtonLock range controls require a physical cursor workflow and are rejected. Use ordinary buttons and individual slider values.',
                'Input commits use the native field end-edit path; password fields are redacted and cannot be edited through the bridge.'
              ]
            }");
        }

        private static JObject ReadSnapshot(JObject args)
        {
            PruneSnapshots();
            int offset = Integer(args, "offset", 0, 0, MaxElements);
            int limit = Integer(args, "limit", 100, 1, 200);
            string requested = (string)args["snapshotId"];
            Snapshot snapshot;
            if (string.IsNullOrEmpty(requested))
            {
                string query = (string)args["query"] ?? "";
                if (query.Length > 256) throw Invalid("query is limited to 256 characters.");
                snapshot = Capture(query);
                if (Snapshots.Count >= 3)
                    Snapshots.Remove(Snapshots.Values.OrderBy(x => x.Created).First().Id);
                Snapshots.Add(snapshot.Id, snapshot);
            }
            else
            {
                snapshot = GetSnapshot(requested);
                if (args["query"] != null) throw Invalid("query is only accepted when creating a snapshot.");
            }
            var page = new JArray(snapshot.Elements.Skip(offset).Take(limit).Select(x => x.Description.DeepClone()));
            return new JObject
            {
                ["snapshotId"] = snapshot.Id,
                ["createdAtUtc"] = snapshot.Created.ToString("o"),
                ["expiresAfterSeconds"] = SnapshotLifetimeSeconds,
                ["screen"] = new JObject { ["width"] = snapshot.Width, ["height"] = snapshot.Height, ["origin"] = "bottom-left" },
                ["context"] = snapshot.Context.DeepClone(),
                ["focused"] = KInputManager.isFocused,
                ["elements"] = page,
                ["offset"] = offset,
                ["total"] = snapshot.Elements.Count,
                ["nextOffset"] = offset + page.Count < snapshot.Elements.Count ? new JValue(offset + page.Count) : JValue.CreateNull(),
                ["truncated"] = snapshot.Truncated
            };
        }

        private static Snapshot Capture(string query)
        {
            Canvas.ForceUpdateCanvases();
            var snapshot = new Snapshot
            {
                Id = Guid.NewGuid().ToString("N"), Session = Convert.ToString(BridgeRuntime.SessionId),
                Generation = Convert.ToString(BridgeRuntime.WorldGeneration), Created = System.DateTime.UtcNow,
                Width = Screen.width, Height = Screen.height, Context = ReadContext()
            };
            var roots = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.InstanceID)
                .Where(c => c.isActiveAndEnabled && c.rootCanvas == c)
                .OrderBy(c => c.sortingOrder).ThenBy(c => c.GetInstanceID());
            var visited = new HashSet<int>();
            var stack = new Stack<Transform>(roots.Select(c => c.transform).Reverse());
            int nodes = 0;
            while (stack.Count > 0)
            {
                if (++nodes > MaxNodes || snapshot.Elements.Count >= MaxElements)
                {
                    snapshot.Truncated = true;
                    break;
                }
                Transform transform = stack.Pop();
                if (!transform || !transform.gameObject.activeInHierarchy || !visited.Add(transform.GetInstanceID())) continue;
                for (int child = transform.childCount - 1; child >= 0; child--) stack.Push(transform.GetChild(child));
                Component target = Control(transform.gameObject);
                if (!target)
                {
                    target = transform.GetComponent<TMP_Text>();
                    if (!target) target = transform.GetComponent<Text>();
                    Component labelOwner = target ? ParentControl(transform.parent) : null;
                    if (labelOwner && !(labelOwner is ScrollRect)) continue;
                }
                if (!target || !Visible(target, out Rect bounds)) continue;
                JObject description = Describe(target, bounds);
                if (query.Length > 0 && (description["path"].ToString() + " " + description["text"] + " " + description["accessibleName"] + " " + description["tooltip"]).IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string id = "e" + snapshot.Elements.Count;
                string fingerprint = description.ToString(Formatting.None);
                description["elementId"] = id;
                snapshot.Elements.Add(new Element { Target = target, Description = description, Fingerprint = fingerprint });
            }
            return snapshot;
        }

        private static Component Control(GameObject obj)
        {
            Component component = obj.GetComponent<KButton>();
            if (!component) component = obj.GetComponent<MultiToggle>();
            if (!component) component = obj.GetComponent<TMP_InputField>();
            if (!component) component = obj.GetComponent<InputField>();
            if (!component) component = obj.GetComponent<TMP_Dropdown>();
            if (!component) component = obj.GetComponent<Dropdown>();
            if (!component) component = obj.GetComponent<Toggle>();
            if (!component) component = obj.GetComponent<Slider>();
            if (!component) component = obj.GetComponent<Button>();
            if (!component) component = obj.GetComponent<ScrollRect>();
            if (!component) component = NativeInterfaceControl(obj);
            if (!component) component = obj.GetComponent<ToolTip>();
            return component;
        }

        private static Component ParentControl(Transform transform)
        {
            Component tooltip = null;
            while (transform)
            {
                Component control = Control(transform.gameObject);
                if (control && !(control is ToolTip)) return control;
                if (control && !tooltip) tooltip = control;
                transform = transform.parent;
            }
            return tooltip;
        }

        private static JObject Describe(Component target, Rect bounds)
        {
            JArray actions = Actions(target);
            var result = new JObject
            {
                ["path"] = Path(target.transform), ["type"] = target.GetType().Name,
                ["text"] = Label(target), ["interactable"] = Interactable(target), ["actions"] = actions,
                ["bounds"] = new JObject { ["x"] = Math.Round(bounds.x, 1), ["y"] = Math.Round(bounds.y, 1), ["width"] = Math.Round(bounds.width, 1), ["height"] = Math.Round(bounds.height, 1) }
            };
            if (target is MultiToggle multiToggle)
            {
                result["stateIndex"] = multiToggle.CurrentState;
                result["stateCount"] = multiToggle.states == null ? 0 : multiToggle.states.Length;
            }
            else if (target is Toggle toggle) result["value"] = toggle.isOn;
            else if (target is Slider slider)
            {
                result["value"] = slider.value; result["min"] = slider.minValue; result["max"] = slider.maxValue; result["wholeNumbers"] = slider.wholeNumbers;
            }
            else if (target is InputField input) result["value"] = Password(input) ? "[redacted]" : Clip(input.text);
            else if (target is TMP_InputField tmpInput) result["value"] = Password(tmpInput) ? "[redacted]" : Clip(tmpInput.text);
            else if (target is Dropdown dropdown)
            {
                result["value"] = dropdown.value; result["options"] = new JArray(dropdown.options.Take(200).Select(o => Clip(o.text))); result["optionCount"] = dropdown.options.Count;
            }
            else if (target is TMP_Dropdown tmpDropdown)
            {
                result["value"] = tmpDropdown.value; result["options"] = new JArray(tmpDropdown.options.Take(200).Select(o => Clip(o.text))); result["optionCount"] = tmpDropdown.options.Count;
            }
            else if (target is ScrollRect scroll) result["value"] = new JObject { ["x"] = scroll.horizontalNormalizedPosition, ["y"] = scroll.verticalNormalizedPosition };
            AddAccessibility(target, result);
            return result;
        }

        private static JArray Actions(Component target)
        {
            if (target is InputField input) return Password(input) || input.readOnly ? new JArray() : new JArray("input");
            if (target is TMP_InputField tmpInput) return Password(tmpInput) || tmpInput.readOnly ? new JArray() : new JArray("input");
            if (target is Dropdown || target is TMP_Dropdown) return new JArray("click", "dropdown");
            if (target is Toggle) return new JArray("click", "toggle");
            if (target is Slider) return new JArray("slider");
            if (target is MultiToggle multiToggle)
                return multiToggle.onClick != null || target.GetType() != typeof(MultiToggle) ? new JArray("click") : new JArray();
            if (target is Button || target is KButton) return new JArray("click");
            if (target is ScrollRect) return new JArray("scroll");
            if (AllowedNativeClick(target)) return new JArray("click");
            return new JArray();
        }

        private static string Label(Component target)
        {
            if (target is InputField input && Password(input) || target is TMP_InputField tmp && Password(tmp)) return "[redacted]";
            if (target is TMP_Text label) return Clip(label.text);
            if (target is Text text) return Clip(text.text);
            var labels = target.GetComponentsInChildren<TMP_Text>(false).Take(8).Select(t => t.text).ToList();
            labels.AddRange(target.GetComponentsInChildren<Text>(false).Take(Math.Max(0, 8 - labels.Count)).Select(t => t.text));
            return Clip(string.Join(" | ", labels.Where(t => !string.IsNullOrEmpty(t))));
        }

        private static bool Password(InputField input) => input.inputType == InputField.InputType.Password;
        private static bool Password(TMP_InputField input) => input.inputType == TMP_InputField.InputType.Password;
        private static string Clip(string text) => string.IsNullOrEmpty(text) ? "" : text.Length <= 512 ? text : text.Substring(0, 512) + "…";

        private static string Path(Transform transform)
        {
            var segments = new List<string>();
            while (transform && segments.Count < 48)
            {
                segments.Add(transform.name + "[" + transform.GetSiblingIndex() + "]");
                transform = transform.parent;
            }
            segments.Reverse();
            return string.Join("/", segments);
        }

        private static bool Visible(Component target, out Rect bounds)
        {
            bounds = default;
            if (!target || !target.gameObject.activeInHierarchy || target is Behaviour b && !b.isActiveAndEnabled) return false;
            RectTransform rect = target.transform as RectTransform;
            Canvas canvas = target.GetComponentInParent<Canvas>();
            if (!rect || !canvas || !canvas.isActiveAndEnabled) return false;
            if (!CanvasGroups(target.transform, false)) return false;
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity, maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            foreach (Vector3 corner in corners)
            {
                Vector2 point = RectTransformUtility.WorldToScreenPoint(camera, corner);
                minX = Mathf.Min(minX, point.x); minY = Mathf.Min(minY, point.y); maxX = Mathf.Max(maxX, point.x); maxY = Mathf.Max(maxY, point.y);
            }
            minX = Mathf.Max(0, minX); minY = Mathf.Max(0, minY); maxX = Mathf.Min(Screen.width, maxX); maxY = Mathf.Min(Screen.height, maxY);
            bounds = Rect.MinMaxRect(minX, minY, maxX, maxY);
            return maxX > minX && maxY > minY;
        }

        private static bool CanvasGroups(Transform transform, bool checkInteraction)
        {
            float alpha = 1;
            while (transform)
            {
                bool stop = false;
                foreach (CanvasGroup group in transform.GetComponents<CanvasGroup>())
                {
                    if (!group.enabled) continue;
                    alpha *= group.alpha;
                    if (checkInteraction && (!group.interactable || !group.blocksRaycasts)) return false;
                    stop |= group.ignoreParentGroups;
                }
                if (alpha <= 0.01f) return false;
                if (stop) break;
                transform = transform.parent;
            }
            return true;
        }

        private static bool Interactable(Component target)
        {
            if (!target || !target.gameObject.activeInHierarchy || target is Behaviour b && !b.isActiveAndEnabled) return false;
            if (target is KButton button && !button.isInteractable) return false;
            if (target is Selectable selectable && !selectable.IsInteractable()) return false;
            if (!NativeContextValid(target)) return false;
            return CanvasGroups(target.transform, true);
        }

        private static Snapshot GetSnapshot(string id)
        {
            if (!Snapshots.TryGetValue(id, out Snapshot snapshot) || snapshot.Session != Convert.ToString(BridgeRuntime.SessionId) || snapshot.Generation != Convert.ToString(BridgeRuntime.WorldGeneration) || (System.DateTime.UtcNow - snapshot.Created).TotalSeconds > SnapshotLifetimeSeconds)
                throw new BridgeException("stale_snapshot", "Take a fresh ui.snapshot before acting or continuing pagination.");
            if (snapshot.Width != Screen.width || snapshot.Height != Screen.height) throw new BridgeException("stale_snapshot", "Screen dimensions changed; take a fresh snapshot.");
            if (!JToken.DeepEquals(snapshot.Context, ReadContext()))
                throw new BridgeException("stale_snapshot", "The game selection, side-panel target, world, tool or build/map context changed; take a fresh snapshot before acting or continuing pagination.");
            return snapshot;
        }

        private static JObject ReadContext()
        {
            // Side panels reuse the same control components for different game objects.
            // Binding to native selection prevents an old same-value slider reference
            // from silently editing a newly selected building.
            KSelectable selected = SelectTool.Instance ? SelectTool.Instance.selected : null;
            InterfaceTool activeTool = PlayerController.Instance ? PlayerController.Instance.ActiveTool : null;
            GameObject detailsTarget = DetailsScreen.Instance ? DetailsScreen.Instance.target : null;
            KSelectable mapSelected = ClusterMapSelectTool.Instance ? ClusterMapSelectTool.Instance.GetSelected() : null;
            PlanScreen plan = PlanScreen.Instance;
            BuildingDef plannedDef = plan && plan.ProductInfoScreen ? plan.ProductInfoScreen.currentDef : null;
            GameObject planButton = plan ? plan.SelectedBuildingGameObject : null;
            BuildingDef hotkeyBuilding = BuildMenu.Instance ? BuildMenu.Instance.SelectedBuildingDef : null;
            return new JObject
            {
                ["selectedInstanceId"] = selected ? new JValue(selected.GetInstanceID()) : JValue.CreateNull(),
                ["activeWorldId"] = ClusterManager.Instance ? new JValue(ClusterManager.Instance.activeWorldId) : JValue.CreateNull(),
                ["activeToolInstanceId"] = activeTool ? new JValue(activeTool.GetInstanceID()) : JValue.CreateNull(),
                ["activeToolType"] = activeTool ? activeTool.GetType().Name : null,
                ["detailsTargetInstanceId"] = detailsTarget ? new JValue(detailsTarget.GetInstanceID()) : JValue.CreateNull(),
                ["mapSelectedInstanceId"] = mapSelected ? new JValue(mapSelected.GetInstanceID()) : JValue.CreateNull(),
                ["plannedBuildingId"] = plannedDef ? plannedDef.PrefabID : null,
                ["plannedDefinitionInstanceId"] = plannedDef ? new JValue(plannedDef.GetInstanceID()) : JValue.CreateNull(),
                ["planButtonInstanceId"] = planButton ? new JValue(planButton.GetInstanceID()) : JValue.CreateNull(),
                ["hotkeyBuildingId"] = hotkeyBuilding ? hotkeyBuilding.PrefabID : null,
                ["hotkeyDefinitionInstanceId"] = hotkeyBuilding ? new JValue(hotkeyBuilding.GetInstanceID()) : JValue.CreateNull()
            };
        }

        private static void PruneSnapshots()
        {
            foreach (string id in Snapshots.Where(pair => (System.DateTime.UtcNow - pair.Value.Created).TotalSeconds > SnapshotLifetimeSeconds || pair.Value.Generation != Convert.ToString(BridgeRuntime.WorldGeneration)).Select(pair => pair.Key).ToArray()) Snapshots.Remove(id);
        }

        private static int Integer(JObject args, string key, int fallback, int min, int max)
        {
            JToken token = args[key];
            if (token == null) return fallback;
            if (token.Type != JTokenType.Integer || !long.TryParse(token.ToString(), out long value) || value < min || value > max) throw Invalid(key + " must be an integer from " + min + " to " + max + ".");
            return (int)value;
        }

        private static float Number(JObject args, string key, float fallback, float min, float max)
        {
            JToken token = args[key];
            if (token == null) return fallback;
            if ((token.Type != JTokenType.Integer && token.Type != JTokenType.Float) || !double.TryParse(token.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value) || double.IsNaN(value) || double.IsInfinity(value) || value < min || value > max) throw Invalid(key + " must be finite and between " + min + " and " + max + ".");
            return (float)value;
        }

        private static BridgeException Invalid(string message) => new BridgeException("invalid_arguments", message);
    }
}
