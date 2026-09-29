using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeEmoteTimerRandomPatch
    {
        internal static MethodInfo TargetMethod(MethodInfo target)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic
                | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            MethodInfo range = AccessTools.Method(typeof(UnityEngine.Random), "Range",
                new[] { typeof(float), typeof(float) });
            MethodInfo[] candidates = typeof(CritterEmoteMonitor).GetNestedTypes(flags)
                .SelectMany(type => type.GetMethods(flags))
                .Where(method => !method.ContainsGenericParameters
                    && method.ReturnType == typeof(float)
                    && method.GetParameters().Length == 1
                    && method.GetParameters()[0].ParameterType == typeof(CritterEmoteMonitor.Instance))
                .ToArray();
            if (candidates.Length != 1 || !Equals(candidates[0], target))
                throw new InvalidOperationException("Critter emote delay callback ABI drifted.");
            var body = PatchProcessor.GetOriginalInstructions(candidates[0]);
            if (body.Count(instruction => instruction.Calls(range)) != 1
                || body.Count(instruction => instruction.opcode == OpCodes.Ldc_R4
                    && Equals(instruction.operand, 37.5f)) != 1
                || body.Count(instruction => instruction.opcode == OpCodes.Ldc_R4
                    && Equals(instruction.operand, 75f)) != 1)
                throw new InvalidOperationException("Critter emote delay range ABI drifted.");
            return target;
        }
    }
}
