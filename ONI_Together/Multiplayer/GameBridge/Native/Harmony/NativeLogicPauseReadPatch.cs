using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeLogicPauseReadPatch
    {
        private static MethodInfo Original => AccessTools.PropertyGetter(typeof(SpeedControlScreen), nameof(SpeedControlScreen.IsPaused));

        internal static MethodInfo TargetMethod(MethodInfo target)
        {
            if (target == null || target.DeclaringType != typeof(LogicCircuitManager)
                || target.Name != "Refresh" || target.IsStatic || target.ContainsGenericParameters
                || target.ReturnType != typeof(void) || target.GetParameters().Length != 1
                || target.GetParameters()[0].ParameterType != typeof(float)
                || PatchProcessor.GetOriginalInstructions(target).Count(instruction => instruction.Calls(Original)) != 1)
                throw new InvalidOperationException("Logic circuit pause-read ABI drifted.");
            return target;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo replacement = AccessTools.Method(typeof(NativeHarmonyBootstrap), nameof(NativeHarmonyBootstrap.CanonicalLogicIsPaused));
            int count = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (!instruction.Calls(Original)) { yield return instruction; continue; }
                count++;
                instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                instruction.operand = replacement;
                yield return instruction;
            }
            if (count != 1) throw new InvalidOperationException("Logic pause replacement requires exactly one read.");
        }
    }
}
