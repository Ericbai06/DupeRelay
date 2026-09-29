using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeDissolvingDeltaPatch
    {
        private static MethodInfo Original => AccessTools.PropertyGetter(typeof(Time), nameof(Time.deltaTime));
        internal static MethodInfo TargetMethod(MethodInfo target)
        {
            if (target == null || target.DeclaringType != typeof(DissolvingElementDiseaseEmitter)
                || target.Name != "MakeDiseaseAndBubbles" || target.IsStatic || target.ContainsGenericParameters
                || target.ReturnType != typeof(void) || target.GetParameters().Length != 0
                || PatchProcessor.GetOriginalInstructions(target).Count(instruction => instruction.Calls(Original)) != 2)
                throw new InvalidOperationException("Dissolving delta-time ABI drifted.");
            return target;
        }
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            int count = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(Original))
                {
                    count++;
                    instruction.operand = AccessTools.Method(typeof(CanonicalDissolvingInputs), nameof(CanonicalDissolvingInputs.DeltaTime));
                }
                yield return instruction;
            }
            if (count != 2) throw new InvalidOperationException("Dissolving update requires exactly two delta-time reads.");
        }
    }
}
