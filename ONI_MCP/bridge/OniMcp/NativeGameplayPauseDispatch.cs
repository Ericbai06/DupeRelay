using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OniAgentMcp
{
    // Exact existing typed DEBUG entry points only; never dispatch a caller-selected method.
    internal static class NativeGameplayPauseDispatch
    {
        private const string WindowType = "ONI_Together.Multiplayer.GameBridge.Native.Simulation.CanonicalSessionWindow";
        private const string BootstrapType = "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyBootstrap";
        private const string CatalogType = "ONI_Together.DebugTools.AgentControl.Actions.AgentActionCatalog";
        private const string ProtocolType = "ONI_Together.DebugTools.AgentControl.AgentControlProtocol";
        private const string RequestType = "ONI_Together.DebugTools.AgentControl.AgentControlRequest";
        private const string ResponseType = "ONI_Together.DebugTools.AgentControl.AgentControlResponse";
        private const string QueriesType = "ONI_Together.DebugTools.AgentControlQueries";
        private const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;

        internal static JObject ReadState() => ReadState(AppDomain.CurrentDomain.GetAssemblies());
        internal static JObject Request(bool paused) => Request(paused, AppDomain.CurrentDomain.GetAssemblies());
        internal static JObject ReadState(IEnumerable<Assembly> assemblies)
        {
            Assembly backend = FindMultiplayer(assemblies, out bool terminal);
            return backend == null ? null : Query(backend);
        }
        internal static JObject Request(bool paused, IEnumerable<Assembly> assemblies)
        {
            Assembly backend = FindMultiplayer(assemblies, out bool terminal);
            if (terminal) throw new BridgeException("canonical_pause_rejected", "The loaded multiplayer world is terminal; shared speed cannot change.");
            if (backend == null) return null;
            Query(backend); // Require an available exact observation before submitting.
            // A previous opposite proposal may still be queued even when the current state matches.
            // Every new admitted request carries its absolute intent; ledger retries reuse the result.
            MethodInfo submit = RequireMethod(backend, CatalogType, "TrySubmitSpeedProposal", typeof(bool),
                typeof(JObject), typeof(string), typeof(string).MakeByRefType());
            object[] values = { new JObject { ["speed"] = paused ? "paused" : "resume" },
                "oni-mcp.world.speed:" + Guid.NewGuid().ToString("N"), null };
            if (!(bool)Invoke(submit, values))
                throw new BridgeException("canonical_pause_rejected", "Shared speed proposal was not queued: " + (values[2] as string ?? "unavailable"));
            JObject result = Query(backend);
            bool satisfied = result.Value<bool>("canonicalPaused") == paused;
            result["proposalQueued"] = true;
            result["requestedPaused"] = paused;
            result["requestSatisfied"] = satisfied;
            result["pending"] = !satisfied;
            result["dispatchStatus"] = "canonical_proposal_queued";
            return result;
        }

        private static Assembly FindMultiplayer(IEnumerable<Assembly> assemblies, out bool terminal)
        {
            Assembly backend = null;
            bool loaded = false;
            foreach (Assembly assembly in assemblies)
            {
                if (assembly.GetName().Name == "ONI_Together") loaded = true;
                if (assembly.GetType(WindowType, false, false) == null) continue;
                loaded = true;
                if (backend != null) throw Unsupported("Multiple multiplayer runtimes are loaded.");
                backend = assembly;
            }
            terminal = false;
            if (backend == null)
            {
                if (loaded) throw Unsupported("The loaded multiplayer runtime lacks the shared pause guard.");
                return null;
            }
            PropertyInfo open = backend.GetType(WindowType).GetProperty("IsOpen", Static);
            if (open?.PropertyType != typeof(bool) || open.GetIndexParameters().Length != 0 || open.GetGetMethod(true) == null)
                throw Unsupported("Canonical session guard has an incompatible signature.");
            terminal = (bool)Invoke(RequireMethod(backend, BootstrapType, "TerminalWorldBlocksSimulation", typeof(bool)), Array.Empty<object>());
            bool isOpen = (bool)Invoke(open.GetGetMethod(true), Array.Empty<object>());
            return isOpen || terminal ? backend : null;
        }

        private static JObject Query(Assembly backend)
        {
            Type request = backend.GetType(RequestType, false, false);
            Type response = backend.GetType(ResponseType, false, false);
            if (request == null || response == null) throw Unsupported("Shared speed query types are unavailable in this build.");
            MethodInfo parse = RequireMethod(backend, ProtocolType, "ParseRequest", request, typeof(string));
            MethodInfo execute = RequireMethod(backend, QueriesType, "Execute", response, request, typeof(string), typeof(JObject));
            MethodInfo serialize = RequireMethod(backend, ProtocolType, "SerializeResponse", typeof(string), response);
            string id = "mcp-speed-" + Guid.NewGuid().ToString("N");
            var args = new JObject();
            var envelope = new JObject { ["v"] = 1, ["id"] = id, ["op"] = "query.world_speed", ["args"] = args };
            object parsed = Invoke(parse, new object[] { envelope.ToString(Formatting.None) });
            object result = Invoke(execute, new object[] { parsed, "world_speed", args });
            JObject reply;
            try { reply = JObject.Parse((string)Invoke(serialize, new[] { result })); }
            catch (BridgeException) { throw; }
            catch (Exception error) { throw new BridgeException("canonical_pause_unavailable", "Shared speed query returned invalid JSON.", error); }
            JObject state = reply["result"] as JObject;
            if (reply.Value<int?>("v") != 1 || reply.Value<string>("id") != id || reply["ok"]?.Type != JTokenType.Boolean || !reply.Value<bool>("ok") || state == null
                || state["paused"]?.Type != JTokenType.Boolean || state["canonicalPaused"]?.Type != JTokenType.Boolean
                || state["speed"]?.Type != JTokenType.Integer || state.Value<int>("speed") < 0 || state.Value<int>("speed") > 2
                || (state["timeScale"]?.Type != JTokenType.Float && state["timeScale"]?.Type != JTokenType.Integer)
                || double.IsNaN(state.Value<double>("timeScale")) || double.IsInfinity(state.Value<double>("timeScale")))
                throw new BridgeException("canonical_pause_unavailable", "Shared speed query did not return an exact canonical pause observation.");
            return new JObject { ["paused"] = state["canonicalPaused"], ["canonicalPaused"] = state["canonicalPaused"],
                ["nativePaused"] = state["paused"], ["speed"] = state.Value<int>("speed") + 1, ["timeScale"] = state["timeScale"] };
        }
        private static MethodInfo RequireMethod(Assembly backend, string typeName, string name, Type returns, params Type[] args)
        {
            MethodInfo method = backend.GetType(typeName, false, false)?.GetMethod(name, Static, null, args, null);
            if (method == null || method.ReturnType != returns) throw Unsupported("Shared pause entry point is unavailable or incompatible: " + name + ".");
            return method;
        }
        private static object Invoke(MethodInfo method, object[] args)
        {
            try { return method.Invoke(null, args); }
            catch (Exception error)
            {
                Exception cause = error is TargetInvocationException invocation && invocation.InnerException != null ? invocation.InnerException : error;
                throw new BridgeException("canonical_pause_unavailable", "Shared pause entry point failed: " + cause.Message, cause);
            }
        }
        private static BridgeException Unsupported(string message) => new BridgeException("unsupported_multiplayer_api", message);
    }
}
