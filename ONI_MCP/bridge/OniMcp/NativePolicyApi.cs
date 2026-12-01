using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace OniAgentMcp
{
    internal sealed class NativePolicyApi
    {
        private static readonly NativePolicyApi Duplicant = new NativePolicyApi(
            "NativeDuplicantPolicyApi", "Duplicant policy", "canonical_policy_rejected",
            "Use its normal management UI or install a compatible build.");
        private static readonly NativePolicyApi BuildingEnabled = new NativePolicyApi(
            "NativeBuildingEnabledPolicyApi", "Building enabled", "canonical_building_control_rejected",
            "Install a compatible multiplayer build before changing this setting.");

        private readonly string typeName;
        private readonly string name;
        private readonly string versionRequirement;
        private readonly string rejectionCode;
        private readonly string missingApiHint;

        private NativePolicyApi(string type, string title, string rejectionCode, string missingApiHint)
        {
            typeName = "ONI_Together.Multiplayer.GameBridge.Native.Harmony." + type;
            name = title.ToLowerInvariant();
            versionRequirement = title + " API version 1 is required.";
            this.rejectionCode = rejectionCode;
            this.missingApiHint = missingApiHint;
        }

        internal static bool DispatchSchedule(string action, Schedule schedule, int index = 0,
            string value = null, bool flag = false, GameObject minion = null, IEnumerable<Assembly> assemblies = null)
            => Duplicant.Invoke(nameof(DispatchSchedule),
                new[] { typeof(string), typeof(Schedule), typeof(int), typeof(string), typeof(bool), typeof(GameObject) },
                new object[] { action, schedule, index, value, flag, minion }, assemblies);

        internal static bool DispatchConsumable(GameObject minion, string id, bool permitted)
            => Duplicant.Invoke(nameof(DispatchConsumable), new[] { typeof(GameObject), typeof(string), typeof(bool) },
                new object[] { minion, id, permitted });

        internal static bool DispatchBuildingEnabled(BuildingEnabledButton control, bool enabled, IEnumerable<Assembly> assemblies = null)
            => BuildingEnabled.Invoke("DispatchAbsolute", new[] { typeof(BuildingEnabledButton), typeof(bool) },
                new object[] { control, enabled }, assemblies);

        private bool Invoke(string method, Type[] parameterTypes, object[] args, IEnumerable<Assembly> assemblies = null)
        {
            Type api = null;
            bool multiplayerLoaded = false;
            foreach (Assembly assembly in assemblies ?? AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name == "ONI_Together") multiplayerLoaded = true;
                Type candidate = assembly.GetType(typeName, false, false);
                if (candidate == null) continue;
                if (api != null)
                    throw new BridgeException("unsupported_multiplayer_api", $"Multiple {name} APIs are loaded.");
                api = candidate;
            }
            if (api == null)
            {
                if (multiplayerLoaded)
                    throw new BridgeException("unsupported_multiplayer_api", $"The loaded multiplayer mod lacks the canonical {name} API. {missingApiHint}");
                return false;
            }

            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
            PropertyInfo version = api.GetProperty("ApiVersion", flags);
            MethodInfo callback = api.GetMethod(method, flags, null, parameterTypes, null);
            if (version?.PropertyType != typeof(int) || version.GetIndexParameters().Length != 0
                || version.GetGetMethod(false) == null || callback == null || callback.ReturnType != typeof(bool))
                throw new BridgeException("unsupported_multiplayer_api", $"The loaded {name} API has incompatible signatures.");

            try
            {
                if ((int)version.GetValue(null, null) != 1)
                    throw new BridgeException("unsupported_multiplayer_api", versionRequirement);
                return (bool)callback.Invoke(null, args);
            }
            catch (BridgeException) { throw; }
            catch (Exception error)
            {
                Exception cause = error is TargetInvocationException invocation && invocation.InnerException != null ? invocation.InnerException : error;
                throw new BridgeException(rejectionCode, $"The canonical {name} request was rejected: " + cause.Message, cause);
            }
        }
    }
}
