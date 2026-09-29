using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class DeterministicClimbableTreeSelectionPatch
    {
        internal const int ExpectedSelectionCallCount = 1;

        private static MethodInfo Getter => AccessTools.PropertyGetter(
            typeof(List<KMonoBehaviour>), "Item");

        internal static MethodBase TargetMethod(MethodInfo target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (target.DeclaringType != typeof(ClimbableTreeMonitor.Instance)
                || target.Name != "FindClimbableTree" || target.IsStatic
                || !target.IsPrivate || target.ReturnType != typeof(void)
                || target.GetParameters().Length != 0
                || target.IsGenericMethod || target.ContainsGenericParameters
                || target.DeclaringType.IsGenericType)
                throw new InvalidOperationException("Canonical tree selection requires the private non-generic parameterless FindClimbableTree.");
            int count = PatchProcessor.GetOriginalInstructions(target)
                .Count(instruction => instruction.Calls(Getter));
            if (count != ExpectedSelectionCallCount)
                throw new InvalidOperationException("Canonical tree selection getter callsites drifted: " + count + "/1.");
            return target;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo replacement = AccessTools.Method(typeof(CanonicalClimbableTreeSelection),
                nameof(CanonicalClimbableTreeSelection.Select), new[] { typeof(List<KMonoBehaviour>), typeof(int) });
            int count = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (!instruction.Calls(Getter)) { yield return instruction; continue; }
                count++;
                // The list and the already drawn index stay on the stack. No
                // Random call is inserted, removed, or replayed.
                var call = new CodeInstruction(OpCodes.Call, replacement);
                call.labels.AddRange(instruction.labels);
                call.blocks.AddRange(instruction.blocks);
                yield return call;
            }
            if (count != ExpectedSelectionCallCount)
                throw new InvalidOperationException("Canonical tree selection rewrite requires exactly one getter: " + count + "/1.");
        }
    }
}
