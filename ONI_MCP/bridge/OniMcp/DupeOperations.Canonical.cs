using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class DupeOperations
    {
        private static bool DispatchSchedule(string action, Schedule schedule, int index = 0,
            string value = null, bool flag = false, GameObject minion = null)
            => NativeDupePolicyDispatch.Invoke("DispatchSchedule",
                new[] { typeof(string), typeof(Schedule), typeof(int), typeof(string), typeof(bool), typeof(GameObject) },
                new object[] { action, schedule, index, value, flag, minion });

        private static bool DispatchConsumable(GameObject minion, string id, bool permitted)
            => NativeDupePolicyDispatch.Invoke("DispatchConsumable",
                new[] { typeof(GameObject), typeof(string), typeof(bool) }, new object[] { minion, id, permitted });

        private static void DescribeCanonicalDispatch(JObject result, bool dispatched)
        {
            result["dispatchStatus"] = dispatched ? "canonical_boundary_dispatched" : "native_applied";
            if (dispatched) result["note"] = "The canonical proposal boundary handled this request. Immediate readback is not confirmation; list or inspect the schedule or permission again after multiplayer applies it. A rejected proposal may leave the value unchanged.";
        }
    }
}
