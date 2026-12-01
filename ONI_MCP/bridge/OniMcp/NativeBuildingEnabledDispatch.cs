using System;
using System.Collections.Generic;
using System.Reflection;

namespace OniAgentMcp
{
    // Optional exact API only. A loaded but incompatible multiplayer mod never falls back to local writes.
    internal static class NativeBuildingEnabledDispatch
    {
        internal const string ApiTypeName = "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeBuildingEnabledPolicyApi";
        internal static bool Dispatch(BuildingEnabledButton control, bool enabled)
            => Invoke("DispatchAbsolute", new[] { typeof(BuildingEnabledButton), typeof(bool) }, new object[] { control, enabled }, AppDomain.CurrentDomain.GetAssemblies());

        internal static bool Invoke(string method, Type[] parameterTypes, object[] args, IEnumerable<Assembly> assemblies)
        {
            if (method != "DispatchAbsolute")
                throw new BridgeException("unsupported_multiplayer_api", "Unsupported building enabled API method.");
            Type api = null;
            bool multiplayerLoaded = false;
            foreach (Assembly assembly in assemblies)
            {
                if (assembly.GetName().Name == "ONI_Together") multiplayerLoaded = true;
                Type candidate = assembly.GetType(ApiTypeName, false, false);
                if (candidate == null) continue;
                multiplayerLoaded = true;
                if (api != null) throw new BridgeException("unsupported_multiplayer_api", "Multiple building enabled APIs are loaded.");
                api = candidate;
            }
            if (api == null)
            {
                if (multiplayerLoaded) throw new BridgeException("unsupported_multiplayer_api", "The loaded multiplayer mod lacks the canonical building enabled API. Install a compatible multiplayer build before changing this setting.");
                return false;
            }
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
            PropertyInfo version = api.GetProperty("ApiVersion", flags);
            MethodInfo callback = api.GetMethod(method, flags, null, parameterTypes, null);
            if (version?.PropertyType != typeof(int) || version.GetIndexParameters().Length != 0
                || version.GetGetMethod(false) == null || callback == null || callback.ReturnType != typeof(bool))
                throw new BridgeException("unsupported_multiplayer_api", "The loaded building enabled API has incompatible signatures.");
            try
            {
                if ((int)version.GetValue(null, null) != 1)
                    throw new BridgeException("unsupported_multiplayer_api", "Building enabled API version 1 is required.");
                return (bool)callback.Invoke(null, args);
            }
            catch (BridgeException) { throw; }
            catch (Exception error)
            {
                Exception cause = error is TargetInvocationException invocation && invocation.InnerException != null ? invocation.InnerException : error;
                throw new BridgeException("canonical_building_control_rejected", "The canonical building enabled request was rejected: " + cause.Message, cause);
            }
        }
    }
}
