using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    /// <summary>
    /// Replaces Sleepable's render-clock wake deadline with its paired clock domain.
    /// </summary>
    internal static class NativeSleepableWakeClockPatch
    {
        private static readonly MethodInfo TimeGetter = AccessTools.PropertyGetter(
            typeof(Time), nameof(Time.time))
            ?? throw new MissingMethodException(typeof(Time).FullName, "get_time");
        private static readonly MethodInfo RandomValueGetter = AccessTools.PropertyGetter(
            typeof(UnityEngine.Random), nameof(UnityEngine.Random.value))
            ?? throw new MissingMethodException(typeof(UnityEngine.Random).FullName, "get_value");

        internal static void Install(HarmonyLib.Harmony harmony, MethodInfo target)
        {
            if (harmony == null) throw new ArgumentNullException(nameof(harmony));
            if (target == null) throw new ArgumentNullException(nameof(target));
            Validate(target, PatchProcessor.GetOriginalInstructions(target));
            harmony.Patch(target, transpiler: new HarmonyMethod(
                AccessTools.Method(typeof(NativeSleepableWakeClockPatch), nameof(Transpiler))));
        }

        internal static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions,
            MethodBase __originalMethod)
        {
            List<CodeInstruction> body = instructions.ToList();
            Validate(__originalMethod, body);
            int clockRead = 0;
            foreach (CodeInstruction instruction in body)
            {
                if (!instruction.Calls(TimeGetter))
                {
                    yield return instruction;
                    continue;
                }

                MethodInfo replacement = AccessTools.Method(
                    typeof(CanonicalSleepWakeClock),
                    clockRead++ == 0
                        ? nameof(CanonicalSleepWakeClock.Read)
                        : nameof(CanonicalSleepWakeClock.Stamp));
                var loadSleepable = new CodeInstruction(OpCodes.Ldarg_0);
                loadSleepable.labels.AddRange(instruction.labels);
                loadSleepable.blocks.AddRange(instruction.blocks);
                yield return loadSleepable;
                yield return new CodeInstruction(OpCodes.Call, replacement);
            }
        }

        private static void Validate(MethodBase method, IEnumerable<CodeInstruction> instructions)
        {
            if (method is not MethodInfo methodInfo
                || methodInfo.DeclaringType != typeof(Sleepable)
                || method.Name != "OnWorkTick"
                || method.IsStatic
                || method.IsGenericMethod
                || method.ContainsGenericParameters
                || methodInfo.ReturnType != typeof(bool))
                throw new InvalidOperationException(
                    "Unverified Sleepable wake-clock target: " + method);
            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length != 2
                || parameters[0].ParameterType != typeof(WorkerBase)
                || parameters[1].ParameterType != typeof(float))
                throw new InvalidOperationException(
                    "Sleepable.OnWorkTick signature changed: " + method);

            FieldInfo wakeTime = AccessTools.Field(typeof(Sleepable), "wakeTime")
                ?? throw new MissingFieldException(typeof(Sleepable).FullName, "wakeTime");
            FieldInfo isDoneSleeping = AccessTools.Field(typeof(Sleepable), "isDoneSleeping")
                ?? throw new MissingFieldException(typeof(Sleepable).FullName, "isDoneSleeping");
            List<CodeInstruction> body = instructions.ToList();
            int timeReads = body.Count(instruction => instruction.Calls(TimeGetter));
            int randomReads = body.Count(instruction => instruction.Calls(RandomValueGetter));
            int wakeReads = body.Count(instruction => instruction.opcode == OpCodes.Ldfld
                && Equals(instruction.operand, wakeTime));
            int wakeWrites = body.Count(instruction => instruction.opcode == OpCodes.Stfld
                && Equals(instruction.operand, wakeTime));
            int doneWrites = body.Count(instruction => instruction.opcode == OpCodes.Stfld
                && Equals(instruction.operand, isDoneSleeping));
            if (timeReads != 2 || randomReads != 1 || wakeReads != 1
                || wakeWrites != 1 || doneWrites != 1)
                throw new InvalidOperationException(
                    "Sleepable.OnWorkTick wake-deadline IL changed: time=" + timeReads
                    + ", random=" + randomReads + ", wake reads=" + wakeReads
                    + ", wake writes=" + wakeWrites + ", done writes=" + doneWrites + ".");
        }
    }
}
