using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    /// <summary>Allowlisted native side-panel controls. All entry points run on the game thread.</summary>
    public static partial class BuildingOperations
    {
        public static JObject Capabilities() => new JObject
        {
            ["methods"] = new JArray("building.inspect", "building.configure"),
            ["operations"] = JObject.Parse(@"{
              'building.inspect': {
                'description':'Discover the exact available native controls, bounds, units, resource tags and recipe IDs on a completed building.',
                'parameters':{'objectRef':'required string from state.objects or state.cells; target must be a completed, active-world, revealed building'}
              },
              'building.configure': {
                'description':'Set one advertised native building control and return its actual readback. Obtain current settings and bounds with building.inspect first.',
                'parameters':{
                  'objectRef':'required string from state.objects or state.cells',
                  'setting':'required: slider | capacity | threshold | thresholdDirection | activationUpper | activationLower | enabled | filter | sweepOnly | recipe',
                  'value':'required: finite number for slider/capacity/threshold/activationUpper/activationLower; boolean for thresholdDirection/enabled/filter/sweepOnly; integer queue count for recipe',
                  'index':'slider only: integer index advertised by building.inspect, default 0',
                  'tag':'filter only: required exact id from allowedTags, max 2048 characters',
                  'recipeId':'recipe only: required exact id from recipes, max 2048 characters'
                },
                'settings':{
                  'slider':'value within advertised min/max; rounded to native decimalPlaces; index selects single/dual slider',
                  'capacity':'value within advertised min/max and wholeValues constraint; native capacity control must be enabled',
                  'threshold':'value in advertised native internal units and min/max; readback also includes displayValue',
                  'thresholdDirection':'value=true activates above threshold; false below',
                  'activationUpper':'value within advertised min/max; cannot be below activationLower; use native label to understand device behavior',
                  'activationLower':'value within advertised min/max; cannot exceed activationUpper; wholeValues enforced',
                  'enabled':'value is desired final enabled state; multiplayer queues an absolute proposal before local changes, then native duplicant work; inspect controls to confirm actual enabled state. Returns proposalQueued/pending/currentCompleted/completed',
                  'filter':'tag selects one allowed discovered resource; value=true permits, false excludes; native exclusion may drop stored contents',
                  'sweepOnly':'value=true fetches only marked items; requires this native control to be available',
                  'recipe':'recipeId selects recipe; value=0 cancels, 1..advertised max queues, advertised infiniteValue (-1) repeats forever; nonzero requires native unlock and material discovery'
                }
              }
            }"),
            ["settings"] = new JArray("slider", "capacity", "threshold", "thresholdDirection", "activationUpper", "activationLower", "enabled", "filter", "sweepOnly", "recipe"),
            ["semantics"] = "Inspect an objectRef first. Configure one advertised setting per call; values use native units. Enabling/disabling queues normal duplicant work.",
            ["limitations"] = new JArray("Only advertised controls on completed, revealed buildings are supported.", "Unknown or specialized side panels require UI controls.", "Readback confirms configuration or a queued chore, not completed simulation work.")
        };

        public static JObject Execute(string method, JObject args)
        {
            BridgeRuntime.RequireWorld();
            args = args ?? new JObject();
            GameObject target = GameOperations.ResolveObject(args);
            if (target.GetComponent<BuildingComplete>() == null)
                throw new BridgeException("unsupported_target", "Building controls require a completed building.");
            if (method == "building.inspect") return Inspect(target, args);
            if (method != "building.configure") throw new BridgeException("unknown_method", "Unsupported building operation: " + method);
            string setting = Text(args, "setting");
            JObject readback = Configure(target, setting, args);
            readback["objectRef"] = args["objectRef"];
            readback["setting"] = setting;
            return readback;
        }

        private static JObject Inspect(GameObject target, JObject args)
        {
            var controls = new JArray();
            AddBasicControls(target, controls);
            AddProductionControls(target, controls);
            var operational = target.GetComponent<Operational>();
            return new JObject
            {
                ["objectRef"] = args["objectRef"],
                ["name"] = target.GetProperName(),
                ["prefabId"] = target.GetComponent<KPrefabID>()?.PrefabTag.Name,
                ["controls"] = controls,
                ["isOperational"] = operational == null ? (JToken)null : new JValue(operational.IsOperational),
                ["coverage"] = "Only these advertised controls are implemented. Other native side panels are not implied by this response."
            };
        }

        private static JObject Configure(GameObject target, string setting, JObject args)
        {
            switch (setting)
            {
                case "slider": return SetSlider(target, args);
                case "capacity": return SetCapacity(target, args);
                case "threshold": return SetThreshold(target, args, false);
                case "thresholdDirection": return SetThreshold(target, args, true);
                case "activationUpper": return SetActivationRange(target, args, true);
                case "activationLower": return SetActivationRange(target, args, false);
                case "enabled": return SetEnabled(target, args);
                case "filter": return SetFilter(target, args);
                case "sweepOnly": return SetSweepOnly(target, args);
                case "recipe": return SetRecipe(target, args);
                default: throw new BridgeException("unsupported_setting", "Unknown setting. Use building.inspect to discover supported controls.");
            }
        }

        private static T Native<T>(GameObject target) where T : class => target.GetComponent<T>() ?? target.GetSMI<T>();

        private static string Text(JObject args, string name)
        {
            JToken token = args[name];
            if (token?.Type != JTokenType.String || string.IsNullOrWhiteSpace(token.Value<string>()) || token.Value<string>().Length > 2048)
                throw new BridgeException("invalid_argument", name + " must be a nonempty string of at most 2048 characters.");
            return token.Value<string>();
        }

        private static bool Boolean(JObject args, string name)
        {
            if (args[name]?.Type != JTokenType.Boolean) throw new BridgeException("invalid_argument", name + " must be boolean.");
            return args[name].Value<bool>();
        }

        private static float Number(JObject args, string name, float min, float max, bool whole = false)
        {
            JToken token = args[name];
            if (token == null || (token.Type != JTokenType.Integer && token.Type != JTokenType.Float))
                throw new BridgeException("invalid_argument", name + " must be numeric.");
            double value = token.Value<double>();
            if (double.IsNaN(value) || double.IsInfinity(value) || value < min || value > max || (whole && value != Math.Truncate(value)))
                throw new BridgeException("invalid_argument", name + " must be " + (whole ? "an integer " : "") + "between " + min + " and " + max + ".");
            return (float)value;
        }

        private static BridgeException Unsupported(string setting) => new BridgeException("unsupported_setting", "This building does not expose an available native " + setting + " control.");

        private static JObject ValueResult(object requested, object actual, bool satisfied) => new JObject
        {
            ["requested"] = JToken.FromObject(requested), ["value"] = JToken.FromObject(actual), ["requestSatisfied"] = satisfied
        };

        // These members are game-version-specific and fixed in the bridge, never chosen by the caller.
        private static T KnownField<T>(object target, string name)
        {
            FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null || field.FieldType != typeof(T))
                throw new BridgeException("unsupported_game_version", "Missing verified native field " + target.GetType().Name + "." + name);
            return (T)field.GetValue(target);
        }
    }
}
