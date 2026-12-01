using System;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class BuildingOperations
    {
        private static JObject EnabledState(BuildingEnabledButton control)
        {
            bool pending = KnownField<bool>(control, "queuedToggle");
            return new JObject { ["setting"] = "enabled", ["value"] = control.IsEnabled, ["toggleQueued"] = pending,
                ["requestedEnabled"] = pending ? !control.IsEnabled : control.IsEnabled, ["execution"] = "duplicant chore" };
        }

        private static JObject SetEnabled(GameObject target, JObject args)
        {
            BuildingEnabledButton control = target.GetComponent<BuildingEnabledButton>();
            if (control == null) throw Unsupported("enabled");
            if (DebugHandler.InstantBuildMode) throw new BridgeException("debug_mode_active", "Disable instant build mode before queuing normal duplicant actions.");
            bool desired = Boolean(args, "value");
            bool canonical = NativePolicyApi.DispatchBuildingEnabled(control, desired);
            bool queued = KnownField<bool>(control, "queuedToggle");
            if (!canonical && (queued ? !control.IsEnabled : control.IsEnabled) != desired)
            {
                MethodInfo callback = typeof(BuildingEnabledButton).GetMethod("OnMenuToggle", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                if (callback == null) throw new BridgeException("unsupported_game_version", "Verified BuildingEnabledButton.OnMenuToggle callback is unavailable.");
                try { callback.Invoke(control, null); }
                catch (TargetInvocationException ex) { throw new BridgeException("native_action_failed", ex.InnerException?.Message ?? ex.Message); }
            }
            JObject state = EnabledState(control);
            state["requested"] = desired;
            state["proposalQueued"] = canonical;
            state["dispatchStatus"] = canonical ? "canonical_proposal_queued" : "native_singleplayer";
            state["requestSatisfied"] = state["requestedEnabled"].Value<bool>() == desired;
            bool currentCompleted = control.IsEnabled == desired && !state["toggleQueued"].Value<bool>();
            state["currentCompleted"] = currentCompleted;
            state["completed"] = !canonical && currentCompleted;
            state["pending"] = canonical || !currentCompleted;
            return state;
        }
    }
}
