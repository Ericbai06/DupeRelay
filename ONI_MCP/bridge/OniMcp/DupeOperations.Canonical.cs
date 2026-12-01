using Newtonsoft.Json.Linq;

namespace OniAgentMcp
{
    public static partial class DupeOperations
    {
        private static void DescribeCanonicalDispatch(JObject result, bool dispatched)
        {
            result["dispatchStatus"] = dispatched ? "canonical_boundary_dispatched" : "native_applied";
            if (dispatched) result["note"] = "The canonical proposal boundary handled this request. Immediate readback is not confirmation; list or inspect the schedule or permission again after multiplayer applies it. A rejected proposal may leave the value unchanged.";
        }
    }
}
