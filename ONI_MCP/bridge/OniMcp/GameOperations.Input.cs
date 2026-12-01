using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class GameOperations
    {
        // Only discrete gameplay shortcuts belong here. Mouse/axis/held modifiers need
        // a different lifecycle, while debug, sandbox and developer actions are excluded.
        private static readonly Dictionary<string, global::Action> inputActions = CreateInputActions();

        private static Dictionary<string, global::Action> CreateInputActions()
        {
            var names = new List<string> {
                "Escape", "Help", "DialogSubmit", "Find", "CameraHome",
                "SpeedUp", "SlowDown", "TogglePause", "CycleSpeed", "RotateBuilding",
                "CopyBuilding", "BuildingUtility1", "BuildingUtility2", "BuildingUtility3",
                "BuildingDeconstruct", "BuildingCancel", "Dig", "Attack", "Capture", "Harvest",
                "EmptyPipe", "Mop", "Clear", "Disinfect", "Prioritize", "Deprioritize", "Disconnect",
                "ToggleEnabled", "ToggleOpen", "AccessCleanUpCollection", "AccessPrioritizeCollection",
                "AccessRegionCollection", "SelectRegion", "EraseRegion", "CreateRoomRegion",
                "CreateToiletRegion", "CreateMedicalRegion", "CreateMessHallRegion", "CreateDisposalRegion",
                "CreateRecreationRegion", "CreateExosuitRegion", "BuildMenuUp", "BuildMenuDown",
                "BuildMenuLeft", "BuildMenuRight"
            };
            foreach (string suffix in new[] { "Priorities", "Consumables", "Vitals", "Resources", "Research",
                "Schedule", "Report", "Database", "Skills", "Starmap", "Diagnostics" })
                names.Add("Manage" + suffix);
            foreach (string suffix in new[] { "Ladders", "Tiles", "Doors", "Storage", "Generators", "Wires",
                "PowerControl", "PlumbingStructures", "Pipes", "VentilationStructures", "Tubes", "TravelTubes",
                "Conveyance", "LogicWiring", "LogicGates", "LogicSwitches", "LogicConduits", "Cooking", "Farming",
                "Ranching", "Research", "Hygiene", "Medical", "Recreation", "Furniture", "Decor", "Oxygen",
                "Utilities", "Refining", "Equipment", "Rocketry" })
                names.Add("BuildCategory" + suffix);
            for (int i = 1; i <= 15; i++)
            {
                names.Add("Plan" + i);
                names.Add("Overlay" + i);
            }
            for (int i = 1; i <= 10; i++) names.Add("SwitchActiveWorld" + i);
            for (char key = 'A'; key <= 'Z'; key++) names.Add("BuildMenuKey" + key);

            var result = new Dictionary<string, global::Action>(StringComparer.Ordinal);
            foreach (string name in names)
                if (Enum.TryParse(name, false, out global::Action action) && Enum.IsDefined(typeof(global::Action), action))
                    result.Add(name, action);
            return result;
        }

        private static JObject Input(JObject args)
        {
            string operation = args["operation"] == null ? "press" : RequiredString(args, "operation");
            string name = args["action"] == null ? null : RequiredString(args, "action");
            if (operation == "list" || (operation == "press" && name == "list"))
            {
                var listController = KeyboardInputController();
                var listBindings = GameInputMapping.GetBindingEntries();
                bool available = listController != null && !listController.IsGamepad && listBindings != null;
                var names = NativeInputDispatch.Partition(inputActions, action => IsInputBound(listController, listBindings, action));
                return new JObject {
                    ["actions"] = new JArray(names.Bound),
                    ["unboundActions"] = available ? new JArray(names.Unbound) : new JArray(),
                    ["bindingsAvailable"] = available,
                    ["focused"] = KInputManager.isFocused,
                    ["operation"] = "press",
                    ["semantics"] = "One native key-down followed by key-up, queued for the game's input dispatch. The active screen decides whether to consume it.",
                    ["limitations"] = new JArray(
                        "Actions have current keyboard bindings; the active screen or DLC still decides whether to consume them. Unbound names are not dispatchable.",
                        "An unavailable keyboard controller or binding map yields no dispatchable actions. Read the list again once native input is ready or after rebinding.",
                        "Discrete shortcuts only; no held keys, mouse coordinates, debug or sandbox actions.",
                        "Read ui.snapshot or state.overview after dispatch to confirm the requested screen or state.")
                };
            }
            if (operation != "press")
                throw new BridgeException("invalid_argument", "operation must be press or list.");
            if (name == null || !inputActions.TryGetValue(name, out global::Action nativeAction))
                throw new BridgeException("invalid_argument", "action must be a supported case-sensitive name from game.input with operation=list.");
            if (!KInputManager.isFocused)
                throw new BridgeException("game_unfocused", "Native shortcuts require the game window to be focused; no input was queued.");
            KInputController controller = KeyboardInputController();
            if (controller == null || controller.IsGamepad)
                throw new BridgeException("unavailable", "The game's keyboard input controller is unavailable.");
            var bindings = GameInputMapping.GetBindingEntries();
            if (bindings == null)
                throw new BridgeException("unavailable", "The game's keyboard binding map is unavailable; no input was queued.", true, false);

            // QueueControllerEvent updates held state immediately and keeps the two
            // KButtonEvents in order. Only edge-driven actions are allowed above;
            // polling/held actions would observe released state before dispatch.
            NativeInputDispatch.Press(nativeAction, action => IsInputBound(controller, bindings, action),
                controller.IsActive, controller.QueueControllerEvent);
            return new JObject {
                ["action"] = name,
                ["queued"] = true,
                ["dispatched"] = false,
                ["queuedAtFrame"] = Time.frameCount,
                ["readbackRequired"] = true,
                ["semantics"] = "The key-down and key-up are queued for native input dispatch. Read ui.snapshot or state.overview on a later frame to verify the outcome."
            };
        }

        private static KInputController KeyboardInputController()
        {
            if (Global.Instance == null) return null;
            GameInputManager manager = Global.GetInputManager();
            return manager == null || manager.GetControllerCount() == 0 ? null : manager.GetDefaultController();
        }

        private static bool IsInputBound(KInputController controller, BindingEntry[] bindings, global::Action action)
        {
            if (controller == null || controller.IsGamepad || bindings == null) return false;
            // These native reads only scan the current collections. FindEntry and
            // CompareActionKeyCodes assert when the requested action is absent.
            foreach (var binding in bindings)
                if (binding.mAction == action && binding.mKeyCode != KKeyCode.None)
                    return controller.GetInputForAction(action) != KKeyCode.None;
            return false;
        }
    }
}
