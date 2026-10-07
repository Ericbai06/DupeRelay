using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeOxygenAirTimerPatch
    {
        private static readonly FieldInfo AirTimer = AccessTools.Field(typeof(OxygenBreather), "hasAirTimer");
        private static readonly MethodInfo Start = AccessTools.DeclaredMethod(typeof(global::Timer), nameof(global::Timer.Start), Type.EmptyTypes);
        private static readonly MethodInfo TryStop = AccessTools.DeclaredMethod(typeof(global::Timer), nameof(global::Timer.TryStop), new[] { typeof(float) });
        private static readonly MethodInfo Stop = AccessTools.DeclaredMethod(typeof(global::Timer), nameof(global::Timer.Stop), Type.EmptyTypes);

        internal static void Install(HarmonyLib.Harmony harmony, MethodInfo target)
        {
            if (harmony == null) throw new ArgumentNullException(nameof(harmony));
            Validate(target, PatchProcessor.GetOriginalInstructions(target));
            harmony.Patch(target, transpiler: new HarmonyMethod(AccessTools.Method(typeof(NativeOxygenAirTimerPatch), nameof(Transpiler))));
        }

        private static void Validate(MethodBase method, IEnumerable<CodeInstruction> instructions)
        {
            if (method?.DeclaringType != typeof(OxygenBreather) || method.Name != nameof(OxygenBreather.Sim200ms)
                || method.IsStatic || method.IsGenericMethod || method.GetParameters().Length != 1
                || method.GetParameters()[0].ParameterType != typeof(float)
                || AirTimer == null || AirTimer.FieldType != typeof(global::Timer) || !AirTimer.IsPrivate)
                throw new InvalidOperationException("Unverified native OxygenBreather air timer target.");
            var body = instructions.ToList();
            int[] starts = Sites(body, Start), tries = Sites(body, TryStop), stops = Sites(body, Stop);
            if (starts.Length != 1 || tries.Length != 1 || stops.Length != 1
                || body.Count(instruction => instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, AirTimer)) != 3)
                throw new InvalidOperationException("Native OxygenBreather air timer call count changed.");
            foreach (int index in new[] { starts[0], stops[0] })
                if (index < 2 || body[index].opcode != OpCodes.Callvirt || body[index - 2].opcode != OpCodes.Ldarg_0
                    || body[index - 1].opcode != OpCodes.Ldfld || !Equals(body[index - 1].operand, AirTimer))
                    throw new InvalidOperationException("Native OxygenBreather timer receiver changed.");
            int attempt = tries[0];
            if (attempt < 3 || body[attempt].opcode != OpCodes.Callvirt
                || body[attempt - 3].opcode != OpCodes.Ldarg_0
                || body[attempt - 2].opcode != OpCodes.Ldfld || !Equals(body[attempt - 2].operand, AirTimer)
                || body[attempt - 1].opcode != OpCodes.Ldc_R4 || !(body[attempt - 1].operand is float value) || value != 2f)
                throw new InvalidOperationException("Native OxygenBreather air delay changed; review its threshold.");
        }

        private static int[] Sites(List<CodeInstruction> body, MethodInfo call)
            => body.Select((instruction, index) => (instruction, index)).Where(entry => call != null && entry.instruction.Calls(call)).Select(entry => entry.index).ToArray();

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var body = instructions.ToList();
            Validate(__originalMethod, body);
            foreach (CodeInstruction instruction in body)
            {
                MethodInfo replacement = instruction.Calls(Start)
                    ? AccessTools.Method(typeof(CanonicalOxygenAirTimer), nameof(CanonicalOxygenAirTimer.Start))
                    : instruction.Calls(TryStop) ? AccessTools.Method(typeof(CanonicalOxygenAirTimer), nameof(CanonicalOxygenAirTimer.TryStop))
                    : instruction.Calls(Stop) ? AccessTools.Method(typeof(CanonicalOxygenAirTimer), nameof(CanonicalOxygenAirTimer.Stop)) : null;
                if (replacement == null) { yield return instruction; continue; }
                // Static helpers consume the unchanged native Timer receiver
                // and argument stack. Branch/exception boundaries remain intact.
                var patched = new CodeInstruction(OpCodes.Call, replacement);
                patched.labels.AddRange(instruction.labels);
                patched.blocks.AddRange(instruction.blocks);
                yield return patched;
            }
        }
    }
}
