using System;
using System.Collections.Generic;
using System.Reflection;

namespace OniAgentMcp
{
    // Optional exact API only. A loaded but incompatible multiplayer mod never falls back to local writes.
    internal static class NativeDupePolicyDispatch
    {
        internal const string ApiTypeName = "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeDuplicantPolicyApi";
        internal static bool Invoke(string method, Type[] parameterTypes, object[] args)
            => Invoke(method, parameterTypes, args, AppDomain.CurrentDomain.GetAssemblies());

        internal static bool Invoke(string method, Type[] parameterTypes, object[] args, IEnumerable<Assembly> assemblies)
        {
            if (method != "DispatchSchedule" && method != "DispatchConsumable")
                throw new BridgeException("unsupported_multiplayer_api", "Unsupported duplicant policy API method.");
            Type api = null;
            bool multiplayerLoaded = false;
            foreach (Assembly assembly in assemblies)
            {
                if (assembly.GetName().Name == "ONI_Together") multiplayerLoaded = true;
                Type candidate = assembly.GetType(ApiTypeName, false, false);
                if (candidate == null) continue;
                multiplayerLoaded = true;
                if (api != null) throw new BridgeException("unsupported_multiplayer_api", "Multiple duplicant policy APIs are loaded.");
                api = candidate;
            }
            if (api == null)
            {
                if (multiplayerLoaded) throw new BridgeException("unsupported_multiplayer_api", "The loaded multiplayer mod lacks the canonical duplicant policy API. Use its normal management UI or install a compatible build.");
                return false;
            }
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
            PropertyInfo version = api.GetProperty("ApiVersion", flags);
            MethodInfo callback = api.GetMethod(method, flags, null, parameterTypes, null);
            if (version?.PropertyType != typeof(int) || version.GetIndexParameters().Length != 0
                || version.GetGetMethod(false) == null || callback == null || callback.ReturnType != typeof(bool))
                throw new BridgeException("unsupported_multiplayer_api", "The loaded duplicant policy API has incompatible signatures.");
            try
            {
                if ((int)version.GetValue(null, null) != 1)
                    throw new BridgeException("unsupported_multiplayer_api", "Duplicant policy API version 1 is required.");
                return (bool)callback.Invoke(null, args);
            }
            catch (BridgeException) { throw; }
            catch (Exception error)
            {
                Exception cause = error is TargetInvocationException invocation && invocation.InnerException != null ? invocation.InnerException : error;
                throw new BridgeException("canonical_policy_rejected", "The canonical duplicant policy request was rejected: " + cause.Message, cause);
            }
        }
    }
}
