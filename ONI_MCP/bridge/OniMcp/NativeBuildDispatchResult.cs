using System;
using Newtonsoft.Json.Linq;

namespace OniAgentMcp
{
    internal static class NativeBuildDispatchResult
    {
        internal static JObject Run(System.Action dispatch, Func<JObject> observeFreshConstruction)
        {
            if (dispatch == null) throw new ArgumentNullException(nameof(dispatch));
            if (observeFreshConstruction == null) throw new ArgumentNullException(nameof(observeFreshConstruction));
            // A thrown preflight or native error must retain its original outcome.
            // Calling the command boundary does not prove canonical admission.
            dispatch();
            JObject observed = observeFreshConstruction();
            bool present = observed != null;
            return new JObject {
                ["status"] = present ? "construction_queued" : "native_build_dispatched",
                ["dispatched"] = true,
                ["observedConstruction"] = present,
                ["acceptanceUnknown"] = !present,
                ["readbackRequired"] = !present,
                ["object"] = observed == null ? (JToken)JValue.CreateNull() : observed,
                ["note"] = present
                    ? "A new normal construction order was observed. Duplicants must deliver materials and perform the work."
                    : "The native build command boundary was dispatched; acceptance is unconfirmed. Multiplayer may apply it later or refuse it. Read the requested cell and building again before considering another order."
            };
        }
    }
}
