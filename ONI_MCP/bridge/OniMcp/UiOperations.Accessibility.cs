using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEventSystem = UnityEngine.EventSystems.EventSystem;

namespace OniAgentMcp
{
    public static partial class UiOperations
    {
        // This is intentionally a native type allowlist, not arbitrary interface invocation.
        // KButtonDrag/KImageButton and KScrollRect are already covered by their base types.
        private static readonly HashSet<Type> NativeClickTypes = new HashSet<Type>
        {
            typeof(KBasicToggle), typeof(CrewListEntry), typeof(SkillMinionWidget), typeof(SkillWidget)
        };
        private static readonly List<GameObject> HoveredObjects = new List<GameObject>();
        private static PointerEventData hoverPointer;
        private static int hoverGeneration = -1;

        private static Component NativeInterfaceControl(GameObject obj)
        {
            foreach (Component component in obj.GetComponents<Component>())
                if (component && AllowedNativeClick(component)) return component;
            return null;
        }

        private static bool AllowedNativeClick(Component component)
        {
            return component && component is IPointerClickHandler && NativeClickTypes.Contains(component.GetType());
        }

        private static void AddAccessibility(Component target, JObject description)
        {
            ToolTip tooltip = RelatedTooltip(target);
            JObject tooltipData = TooltipData(tooltip);
            description["tooltip"] = tooltipData;
            string label = PlainText((string)description["text"]);
            string hint = tooltipData == null ? "" : PlainText((string)((JArray)tooltipData["lines"]).FirstOrDefault());
            description["accessibleName"] = !string.IsNullOrWhiteSpace(label) ? label : !string.IsNullOrWhiteSpace(hint) ? hint : target.gameObject.name;
            description["accessibleNameSource"] = !string.IsNullOrWhiteSpace(label) ? "label" : !string.IsNullOrWhiteSpace(hint) ? "cached-tooltip" : "object-name";
            var pointerActions = new JArray();
            if (target is IPointerClickHandler && Actions(target).Values<string>().Contains("click")) pointerActions.Add("click");
            if (target is IDragHandler && !(target is KButtonDrag) && !(target is ButtonLock)) pointerActions.Add("drag");
            if (target is IScrollHandler) pointerActions.Add("scroll");
            if (target is IPointerEnterHandler || tooltip) pointerActions.Add("hover");
            description["pointerActions"] = pointerActions;
            if (target is KBasicToggle basicToggle)
            {
                description["value"] = basicToggle.isOn;
                description["completion"] = "Native single-click callback is delayed by approximately 0.15 seconds; observe again after dispatch.";
            }
            else if (target is CrewListEntry crew)
                description["context"] = new JObject { ["minionInstanceId"] = crew.Identity ? new JValue(crew.Identity.GetInstanceID()) : JValue.CreateNull() };
            else if (target is SkillMinionWidget skillMinion)
                description["context"] = new JObject { ["minionInstanceId"] = IdentityInstanceId(skillMinion.assignableIdentity) };
            else if (target is SkillWidget skill)
            {
                SkillsScreen screen = skill.GetComponentInParent<SkillsScreen>();
                description["context"] = new JObject
                {
                    ["skillId"] = skill.skillID,
                    ["minionInstanceId"] = screen ? IdentityInstanceId(screen.CurrentlySelectedMinion) : JValue.CreateNull()
                };
            }
        }

        private static JToken IdentityInstanceId(IAssignableIdentity identity)
        {
            if (identity == null || identity.IsNull()) return JValue.CreateNull();
            var owner = identity.GetSoleOwner();
            return owner ? new JValue(owner.GetInstanceID()) : JValue.CreateNull();
        }

        private static bool NativeContextValid(Component target)
        {
            if (target is CrewListEntry crew) return crew.Identity;
            if (target is SkillMinionWidget skillMinion) return IdentityInstanceId(skillMinion.assignableIdentity).Type != JTokenType.Null;
            if (target is SkillWidget skill)
            {
                SkillsScreen screen = skill.GetComponentInParent<SkillsScreen>();
                return screen && !string.IsNullOrEmpty(skill.skillID) && IdentityInstanceId(screen.CurrentlySelectedMinion).Type != JTokenType.Null;
            }
            return true;
        }

        private static string PlainText(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            return Clip(Regex.Replace(value, "<[^>]{0,256}>", "").Replace("\n", " ").Trim());
        }

        private static ToolTip RelatedTooltip(Component target)
        {
            ToolTip direct = target.GetComponent<ToolTip>();
            if (direct && direct.isActiveAndEnabled) return direct;
            foreach (ToolTip child in target.GetComponentsInChildren<ToolTip>(false).Take(32))
            {
                if (!child.isActiveAndEnabled) continue;
                Transform parent = child.transform;
                while (parent && parent != target.transform)
                {
                    Component nested = Control(parent.gameObject);
                    if (nested && !(nested is ToolTip)) break;
                    parent = parent.parent;
                }
                if (parent == target.transform) return child;
            }
            Transform ancestor = target.transform.parent;
            for (int depth = 0; ancestor && depth < 2; depth++, ancestor = ancestor.parent)
            {
                Component owner = Control(ancestor.gameObject);
                if (owner && !(owner is ToolTip)) break;
                ToolTip tip = ancestor.GetComponent<ToolTip>();
                if (tip && tip.isActiveAndEnabled) return tip;
            }
            return null;
        }

        private static JObject TooltipData(ToolTip tooltip)
        {
            if (!tooltip || !tooltip.isActiveAndEnabled) return null;
            var lines = new JArray();
            for (int i = 0; i < Math.Min(8, tooltip.multiStringCount); i++) lines.Add(Clip(tooltip.GetMultiString(i)));
            return new JObject
            {
                ["lines"] = lines,
                ["source"] = "native-cached-tooltip",
                ["dynamic"] = tooltip.OnToolTip != null || tooltip.OnComplexToolTip != null,
                ["truncated"] = tooltip.multiStringCount > 8,
                ["key"] = tooltip.UseFixedStringKey ? tooltip.FixedStringKey : null
            };
        }

        private static JObject Hover(JObject args, UnityEventSystem eventSystem)
        {
            string phase = (string)args["phase"] ?? "move";
            if (phase != "enter" && phase != "move" && phase != "exit") throw Invalid("hover phase must be enter, move or exit.");
            if (hoverGeneration != BridgeRuntime.WorldGeneration)
            {
                ExitHover();
                hoverGeneration = BridgeRuntime.WorldGeneration;
            }
            if (phase == "exit")
            {
                Snapshots.Clear();
                int exited = ExitHover();
                return new JObject { ["action"] = "hover", ["phase"] = "exit", ["exitedObjects"] = exited, ["dispatched"] = true, ["snapshotInvalidated"] = true };
            }
            RequireFocus();
            Vector2 position = Position(args, "x", "y");
            var pointer = NewPointer(eventSystem, position, PointerEventData.InputButton.Left);
            pointer.delta = hoverPointer == null ? Vector2.zero : position - hoverPointer.position;
            GameObject hit = TopUiHit(pointer);
            if (!hit) throw new BridgeException("no_ui_target", "No UI raycast target at the hover position. Use hover phase exit to clear the previous tooltip.");
            string targetPath = Path(hit.transform);
            if (phase == "enter") ExitHover();
            var next = new List<GameObject>();
            Transform parent = hit.transform;
            while (parent && next.Count < 48)
            {
                next.Add(parent.gameObject);
                parent = parent.parent;
            }
            Snapshots.Clear();
            int exits = 0, enters = 0, moves = 0;
            foreach (GameObject previous in HoveredObjects)
                if (previous && !next.Contains(previous))
                {
                    if (ExecuteEvents.Execute(previous, pointer, ExecuteEvents.pointerExitHandler)) exits++;
                }
            pointer.pointerEnter = hit;
            foreach (GameObject current in next)
            {
                if (current && !HoveredObjects.Contains(current))
                    if (ExecuteEvents.Execute(current, pointer, ExecuteEvents.pointerEnterHandler)) enters++;
                if (current && ExecuteEvents.Execute(current, pointer, ExecuteEvents.pointerMoveHandler)) moves++;
                if (current) pointer.hovered.Add(current);
            }
            HoveredObjects.Clear();
            HoveredObjects.AddRange(next.Where(obj => obj));
            hoverPointer = pointer;
            var tooltipList = new JArray();
            foreach (GameObject current in HoveredObjects)
            {
                foreach (ToolTip tooltip in current.GetComponents<ToolTip>())
                {
                    JObject data = TooltipData(tooltip);
                    if (data != null && tooltip.isHovering && tooltipList.Count < 8) tooltipList.Add(data);
                }
            }
            return new JObject
            {
                ["action"] = "hover", ["phase"] = phase, ["targetPath"] = targetPath,
                ["enteredHandlers"] = enters, ["exitedHandlers"] = exits, ["moveHandlers"] = moves,
                ["tooltips"] = tooltipList, ["dispatched"] = true, ["snapshotInvalidated"] = true,
                ["tooltipScreenAvailable"] = ToolTipScreen.Instance != null,
                ["requiresObservation"] = true, ["visualLayoutFrames"] = 2,
                ["pointerScope"] = "Synthetic UI hover only; physical mouse motion may replace tooltip state."
            };
        }

        private static int ExitHover()
        {
            int count = 0;
            if (hoverPointer != null)
                foreach (GameObject obj in HoveredObjects)
                    if (obj && ExecuteEvents.Execute(obj, hoverPointer, ExecuteEvents.pointerExitHandler)) count++;
            HoveredObjects.Clear();
            hoverPointer = null;
            return count;
        }
    }
}
