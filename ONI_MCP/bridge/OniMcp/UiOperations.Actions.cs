using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEventSystem = UnityEngine.EventSystems.EventSystem;

namespace OniAgentMcp
{
    public static partial class UiOperations
    {
        private static JObject Act(JObject args)
        {
            string snapshotId = RequiredString(args, "snapshotId");
            Canvas.ForceUpdateCanvases();
            Snapshot snapshot = GetSnapshot(snapshotId);
            string elementId = RequiredString(args, "elementId");
            if (elementId.Length < 2 || elementId[0] != 'e' || !int.TryParse(elementId.Substring(1), out int index) || index < 0 || index >= snapshot.Elements.Count)
                throw Invalid("elementId must come from the given snapshot.");
            Element element = snapshot.Elements[index];
            Component target = element.Target;
            if (!Visible(target, out Rect bounds)) throw new BridgeException("stale_element", "The UI element is no longer active or visible.");
            JObject current = Describe(target, bounds);
            if (current.ToString(Formatting.None) != element.Fingerprint) throw new BridgeException("stale_element", "The UI element changed; take a fresh snapshot.");
            if (!Interactable(target)) throw new BridgeException("not_interactable", "The UI element is disabled.");
            string action = RequiredString(args, "action");
            if (!Actions(target).Values<string>().Contains(action)) throw new BridgeException("unsupported_action", "This element does not advertise action " + action + ".");
            PointerEventData pointer = FindVisiblePoint(target, bounds);
            // Any callback can synchronously close or replace the current screen.
            Snapshots.Clear();
            switch (action)
            {
                case "click": Click(target.gameObject, pointer); break;
                case "toggle":
                    if (args["value"] == null || args["value"].Type != JTokenType.Boolean) throw Invalid("toggle value must be boolean.");
                    if (((Toggle)target).isOn != (bool)args["value"]) Click(target.gameObject, pointer);
                    break;
                case "slider":
                    Slider slider = (Slider)target;
                    RequireValue(args);
                    float value = Number(args, "value", 0, slider.minValue, slider.maxValue);
                    if (slider.wholeNumbers && value != Mathf.Round(value)) throw Invalid("This slider accepts whole numbers only.");
                    slider.value = value;
                    // Klei capacity/sensor screens bind onMove rather than onValueChanged.
                    // A None movement commits the current value without stepping the slider.
                    if (slider is KSlider kleiSlider)
                        kleiSlider.OnMove(new AxisEventData(RequireEventSystem()) { moveDir = MoveDirection.None, moveVector = Vector2.zero });
                    // Other screens submit on release.
                    ExecuteEvents.Execute(target.gameObject, pointer, ExecuteEvents.pointerUpHandler);
                    break;
                case "dropdown":
                    RequireValue(args);
                    if (target is Dropdown dropdown) dropdown.value = Integer(args, "value", 0, 0, dropdown.options.Count - 1);
                    else if (target is TMP_Dropdown tmpDropdown) tmpDropdown.value = Integer(args, "value", 0, 0, tmpDropdown.options.Count - 1);
                    break;
                case "input": Input(target, args); break;
                case "scroll":
                    JObject delta = args["value"] as JObject;
                    if (delta == null) throw Invalid("scroll value must be {x:number,y:number}.");
                    pointer.scrollDelta = new Vector2(Number(delta, "x", 0, -100, 100), Number(delta, "y", 0, -100, 100));
                    if (!ExecuteEvents.Execute(target.gameObject, pointer, ExecuteEvents.scrollHandler)) throw new BridgeException("unsupported_action", "No native scroll handler is available.");
                    break;
            }
            var result = new JObject { ["action"] = action, ["dispatched"] = true, ["snapshotInvalidated"] = true, ["requiresObservation"] = true };
            if (Visible(target, out Rect after)) result["current"] = Describe(target, after);
            else result["current"] = JValue.CreateNull();
            return result;
        }

        private static void Input(Component target, JObject args)
        {
            if (args["value"] == null || args["value"].Type != JTokenType.String) throw Invalid("input value must be a string.");
            string value = (string)args["value"];
            if (value.Length > 1024 || value.IndexOf('\0') >= 0) throw Invalid("Input is limited to 1024 characters and cannot contain NUL.");
            // Character events retain field-specific validation; assigning .text would bypass it.
            if (target is TMP_InputField tmp)
            {
                if (tmp.readOnly || Password(tmp)) throw new BridgeException("not_interactable", "This input field is read-only or protected.");
                tmp.ProcessEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.A, modifiers = EventModifiers.Control | EventModifiers.Command });
                tmp.ProcessEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Backspace });
                foreach (char character in value) tmp.ProcessEvent(new Event { type = EventType.KeyDown, character = character });
                tmp.ForceLabelUpdate();
                if (tmp.isFocused)
                {
                    bool needsRelease = tmp.verticalScrollbar != null;
                    tmp.DeactivateInputField(true);
                    if (needsRelease && tmp) tmp.ReleaseSelection();
                }
                else tmp.ReleaseSelection();
                if (tmp) tmp.ForceLabelUpdate();
                if (tmp && tmp is KInputTextField kleiInput) kleiInput.ForceChangeValueRefresh();
            }
            else if (target is InputField input)
            {
                if (input.readOnly || Password(input)) throw new BridgeException("not_interactable", "This input field is read-only or protected.");
                input.ProcessEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.A, modifiers = EventModifiers.Control | EventModifiers.Command });
                input.ProcessEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Backspace });
                foreach (char character in value) input.ProcessEvent(new Event { type = EventType.KeyDown, character = character });
                input.ForceLabelUpdate();
                if (input.isFocused) input.DeactivateInputField();
                else input.onEndEdit.Invoke(input.text);
            }
        }

        private static void Click(GameObject target, PointerEventData pointer)
        {
            if (target.GetComponent<TextLinkHandler>())
                throw new BridgeException("physical_pointer_required", "This text-link handler reads the physical mouse position and cannot reliably use synthetic pointer coordinates.");
            if (target.GetComponent<ButtonLock>())
                throw new BridgeException("unsupported_action", "This range-lock control delegates to a physical-pointer workflow. Use its individual slider controls instead.");
            KButton klei = target.GetComponent<KButton>();
            if (klei)
            {
                klei.SignalClick(pointer.button == PointerEventData.InputButton.Right ? KKeyCode.Mouse1 : pointer.button == PointerEventData.InputButton.Middle ? KKeyCode.Mouse2 : KKeyCode.Mouse0);
                return;
            }
            MultiToggle multiToggle = target.GetComponent<MultiToggle>();
            if (multiToggle)
            {
                if (pointer.button == PointerEventData.InputButton.Right && !multiToggle.allowRightClick)
                    throw new BridgeException("unsupported_action", "This MultiToggle does not accept right clicks.");
                // ONI mode cards and management controls commit through this virtual handler.
                // A semantic click does not start the separate hold/stop-hold gesture.
                multiToggle.OnPointerClick(pointer);
                return;
            }
            if (target.GetComponent<KToggle>()) RequireFocus();
            GameObject handler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(target);
            if (!handler) throw new BridgeException("unsupported_action", "No native click handler is available.");
            // Hover has its own tracked enter/exit lifecycle; clicking must not leave an
            // untracked tooltip or skill-preview highlight behind.
            ExecuteEvents.Execute(handler, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(handler, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(handler, pointer, ExecuteEvents.pointerClickHandler);
        }

        private static PointerEventData FindVisiblePoint(Component target, Rect bounds)
        {
            UnityEventSystem eventSystem = RequireEventSystem();
            float[] samples = { 0.5f, 0.2f, 0.8f };
            foreach (float x in samples)
            foreach (float y in samples)
            {
                var pointer = NewPointer(eventSystem, new Vector2(bounds.x + x * bounds.width, bounds.y + y * bounds.height), PointerEventData.InputButton.Left);
                GameObject hit = TopUiHit(pointer);
                if (!hit || !(hit == target.gameObject || hit.transform.IsChildOf(target.transform))) continue;
                Component nested = ParentControl(hit.transform);
                if (nested && !(nested is ToolTip) && nested != target && nested.transform.IsChildOf(target.transform)) continue;
                if (target is IPointerClickHandler)
                {
                    GameObject handler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
                    if (handler != target.gameObject) continue;
                }
                return pointer;
            }
            throw new BridgeException("element_occluded", "The control has no unobstructed raycast sample; close covering dialogs or scroll it into view, then take a fresh snapshot.");
        }

        private static JObject Pointer(JObject args)
        {
            UnityEventSystem eventSystem = RequireEventSystem();
            string action = RequiredString(args, "action");
            if (action == "hover") return Hover(args, eventSystem);
            RequireFocus();
            if (action != "click" && action != "scroll" && action != "drag") throw Invalid("pointer action must be click, scroll or drag.");
            Vector2 start = Position(args, "x", "y");
            string buttonName = (string)args["button"] ?? "left";
            PointerEventData.InputButton button;
            switch (buttonName)
            {
                case "left": button = PointerEventData.InputButton.Left; break;
                case "right": button = PointerEventData.InputButton.Right; break;
                case "middle": button = PointerEventData.InputButton.Middle; break;
                default: throw Invalid("button must be left, right or middle.");
            }
            PointerEventData pointer = NewPointer(eventSystem, start, button);
            GameObject hit = TopUiHit(pointer);
            if (!hit) throw new BridgeException("no_ui_target", "No UI raycast target at that point. Use dedicated game operations for world tools.");
            Component control = ParentControl(hit.transform);
            if (control && !Interactable(control)) throw new BridgeException("not_interactable", "The UI control at this point is disabled.");
            string targetPath = Path(hit.transform);
            if (action == "click")
            {
                GameObject clickTarget = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
                if (!clickTarget) throw new BridgeException("unsupported_action", "This UI object has no native click handler.");
                Snapshots.Clear();
                Click(clickTarget, pointer);
            }
            else if (action == "scroll")
            {
                pointer.scrollDelta = new Vector2(Number(args, "deltaX", 0, -100, 100), Number(args, "deltaY", 0, -100, 100));
                if (!ExecuteEvents.GetEventHandler<IScrollHandler>(hit)) throw new BridgeException("unsupported_action", "This UI object has no native scroll handler.");
                Snapshots.Clear();
                ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.scrollHandler);
            }
            else
            {
                Vector2 end = Position(args, "endX", "endY");
                int steps = Integer(args, "steps", 8, 1, 32);
                GameObject drag = ExecuteEvents.GetEventHandler<IDragHandler>(hit);
                if (!drag) throw new BridgeException("unsupported_action", "This UI object has no native drag handler.");
                if (drag.GetComponent<KButtonDrag>() || drag.GetComponent<ButtonLock>())
                    throw new BridgeException("physical_pointer_required", "This native drag control reads the physical mouse position. Use its arrow buttons or individual slider controls instead.");
                Snapshots.Clear();
                pointer.pointerDrag = drag;
                pointer.pointerPress = ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerDownHandler);
                pointer.rawPointerPress = hit;
                ExecuteEvents.Execute(drag, pointer, ExecuteEvents.initializePotentialDrag);
                ExecuteEvents.Execute(drag, pointer, ExecuteEvents.beginDragHandler);
                pointer.dragging = true;
                try
                {
                    for (int step = 1; step <= steps && drag; step++)
                    {
                        Vector2 next = Vector2.Lerp(start, end, step / (float)steps);
                        pointer.delta = next - pointer.position;
                        pointer.position = next;
                        TopUiHit(pointer);
                        ExecuteEvents.Execute(drag, pointer, ExecuteEvents.dragHandler);
                    }
                    GameObject dropped = TopUiHit(pointer);
                    if (dropped) ExecuteEvents.ExecuteHierarchy(dropped, pointer, ExecuteEvents.dropHandler);
                }
                finally
                {
                    if (pointer.pointerPress) ExecuteEvents.Execute(pointer.pointerPress, pointer, ExecuteEvents.pointerUpHandler);
                    if (drag) ExecuteEvents.Execute(drag, pointer, ExecuteEvents.endDragHandler);
                    pointer.dragging = false;
                }
            }
            return new JObject { ["action"] = action, ["targetPath"] = targetPath, ["dispatched"] = true, ["snapshotInvalidated"] = true, ["requiresObservation"] = true };
        }

        private static PointerEventData NewPointer(UnityEventSystem eventSystem, Vector2 position, PointerEventData.InputButton button)
        {
            return new PointerEventData(eventSystem)
            {
                pointerId = -1, position = position, pressPosition = position, button = button,
                clickCount = 1, clickTime = Time.unscaledTime, eligibleForClick = true, useDragThreshold = false
            };
        }

        private static GameObject TopUiHit(PointerEventData pointer)
        {
            var results = new List<RaycastResult>();
            RequireEventSystem().RaycastAll(pointer, results);
            foreach (RaycastResult result in results)
            {
                if (!(result.module is GraphicRaycaster) || !result.gameObject || !result.gameObject.activeInHierarchy) continue;
                pointer.pointerCurrentRaycast = result;
                if (pointer.pointerPressRaycast.gameObject == null) pointer.pointerPressRaycast = result;
                return result.gameObject;
            }
            pointer.pointerCurrentRaycast = default;
            return null;
        }

        private static UnityEventSystem RequireEventSystem()
        {
            if (!UnityEventSystem.current || !UnityEventSystem.current.isActiveAndEnabled) throw new BridgeException("ui_unavailable", "There is no enabled Unity event system.");
            return UnityEventSystem.current;
        }

        private static void RequireFocus()
        {
            if (!KInputManager.isFocused) throw new BridgeException("game_unfocused", "This native pointer action requires the game window to be focused.");
        }

        private static Vector2 Position(JObject args, string xName, string yName)
        {
            if (args[xName] == null || args[yName] == null) throw Invalid(xName + " and " + yName + " are required.");
            return new Vector2(Number(args, xName, 0, 0, Screen.width - 1), Number(args, yName, 0, 0, Screen.height - 1));
        }

        private static string RequiredString(JObject args, string key)
        {
            if (args[key] == null || args[key].Type != JTokenType.String || string.IsNullOrEmpty((string)args[key])) throw Invalid(key + " must be a nonempty string.");
            return (string)args[key];
        }

        private static void RequireValue(JObject args)
        {
            if (args["value"] == null) throw Invalid("value is required.");
        }

        private static JObject Screenshot(JObject args)
        {
            int maxWidth = Integer(args, "maxWidth", 1280, 320, 1920);
            if (Screen.width < 1 || Screen.height < 1 || (long)Screen.width * Screen.height > 33554432)
                throw new BridgeException("screenshot_unavailable", "No renderable screen or screen exceeds the 32-megapixel capture limit.");
            Texture2D captured = null;
            Texture2D resized = null;
            RenderTexture temporary = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                captured = ScreenCapture.CaptureScreenshotAsTexture();
                if (!captured) throw new BridgeException("screenshot_unavailable", "Unity did not return a rendered frame.");
                Texture2D output = captured;
                if (captured.width > maxWidth)
                {
                    int height = Math.Max(1, Mathf.RoundToInt(captured.height * (maxWidth / (float)captured.width)));
                    temporary = RenderTexture.GetTemporary(maxWidth, height, 0, RenderTextureFormat.ARGB32);
                    Graphics.Blit(captured, temporary);
                    RenderTexture.active = temporary;
                    resized = new Texture2D(maxWidth, height, TextureFormat.RGB24, false);
                    resized.ReadPixels(new Rect(0, 0, maxWidth, height), 0, 0);
                    resized.Apply(false, false);
                    output = resized;
                }
                byte[] bytes = output.EncodeToPNG();
                if (bytes == null || bytes.Length == 0) throw new BridgeException("screenshot_unavailable", "Unity PNG encoding returned no data.");
                return new JObject
                {
                    ["mimeType"] = "image/png", ["base64"] = Convert.ToBase64String(bytes),
                    ["width"] = output.width, ["height"] = output.height,
                    ["screenWidth"] = Screen.width, ["screenHeight"] = Screen.height,
                    ["imageOrigin"] = "top-left", ["uiCoordinateOrigin"] = "bottom-left", ["frame"] = Time.frameCount
                };
            }
            finally
            {
                RenderTexture.active = previous;
                if (temporary) RenderTexture.ReleaseTemporary(temporary);
                if (resized) UnityEngine.Object.Destroy(resized);
                if (captured) UnityEngine.Object.Destroy(captured);
            }
        }
    }
}
