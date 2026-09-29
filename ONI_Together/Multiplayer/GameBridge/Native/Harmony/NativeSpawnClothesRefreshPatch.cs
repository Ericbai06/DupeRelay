using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeSpawnClothesRefreshPatch
    {
        private static MethodInfo Original => AccessTools.Method(
            typeof(CreatureSimTemperatureTransfer), nameof(CreatureSimTemperatureTransfer.RefreshRegistration));

        internal static MethodBase TargetMethod(MethodInfo target)
        {
            if (target == null || target.DeclaringType != typeof(ClothingWearer)
                || target.Name != "<OnSpawn>b__6_0" || target.IsStatic
                || target.ReturnType != typeof(void)
                || target.GetParameters().Length != 1
                || target.GetParameters()[0].ParameterType != typeof(object)
                || PatchProcessor.GetOriginalInstructions(target).Count(i => i.Calls(Original)) != 1)
                throw new InvalidOperationException("Spawn clothing refresh callback ABI drifted.");
            return target;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            int count = 0;
            MethodInfo replacement = AccessTools.Method(typeof(CanonicalSpawnClothesRefresh),
                nameof(CanonicalSpawnClothesRefresh.Refresh));
            foreach (CodeInstruction instruction in instructions)
            {
                if (!instruction.Calls(Original)) { yield return instruction; continue; }
                count++;
                var call = new CodeInstruction(OpCodes.Call, replacement);
                call.labels.AddRange(instruction.labels);
                call.blocks.AddRange(instruction.blocks);
                yield return call;
            }
            if (count != 1) throw new InvalidOperationException("Spawn clothing refresh requires exactly one callsite.");
        }
    }
}
