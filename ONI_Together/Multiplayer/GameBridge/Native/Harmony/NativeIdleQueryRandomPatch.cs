using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeIdleQueryRandomPatch
    {
        private static MethodInfo Original => AccessTools.Method(typeof(IdleStates.MoveCellQuery),
            nameof(IdleStates.MoveCellQuery.Reset), new[] { typeof(NavType) });

        internal static MethodBase TargetMethod(MethodInfo target)
        {
            if (target == null || target.DeclaringType != typeof(IdleStates)
                || target.Name != "MoveToNewCell" || !target.IsStatic || !target.IsPrivate
                || target.ReturnType != typeof(void) || target.IsGenericMethod
                || target.GetParameters().Length != 1
                || target.GetParameters()[0].ParameterType != typeof(IdleStates.Instance)
                || PatchProcessor.GetOriginalInstructions(target).Count(i => i.Calls(Original)) != 1)
                throw new InvalidOperationException("Idle query reset callsite ABI drifted.");
            return target;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            int count = 0;
            MethodInfo replacement = AccessTools.Method(typeof(NativeHarmonyBootstrap),
                nameof(NativeHarmonyBootstrap.CanonicalIdleQueryReset));
            foreach (CodeInstruction instruction in instructions)
            {
                if (!instruction.Calls(Original)) { yield return instruction; continue; }
                count++;
                // query and navType remain on the stack; carry the owner from
                // MoveToNewCell's argument into this one reset call.
                var owner = new CodeInstruction(OpCodes.Ldarg_0);
                owner.labels.AddRange(instruction.labels);
                owner.blocks.AddRange(instruction.blocks);
                yield return owner;
                yield return new CodeInstruction(OpCodes.Call, replacement);
            }
            if (count != 1) throw new InvalidOperationException("Idle query rewrite requires one Reset call.");
        }
    }
}
