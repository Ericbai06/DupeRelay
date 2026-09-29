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
    /// Replaces the paired read and write of the common worker completion timer.
    /// All workables using StandardWorker (including its RemoteWorker subclass)
    /// share these two methods; no work-type list or animation override is needed.
    /// </summary>
    internal static class NativeWorkCompletionClockPatch
    {
        internal static void Install(HarmonyLib.Harmony harmony)
        {
            if (harmony == null) throw new ArgumentNullException(nameof(harmony));
            MethodInfo writer = RequireTarget("StartPlayingPostAnim", Type.EmptyTypes);
            MethodInfo reader = RequireTarget("Work", new[] { typeof(float) });
            // Validate the pair before either method is patched.
            Validate(writer, PatchProcessor.GetOriginalInstructions(writer));
            Validate(reader, PatchProcessor.GetOriginalInstructions(reader));
            var transpiler = new HarmonyMethod(AccessTools.Method(
                typeof(NativeWorkCompletionClockPatch), nameof(Transpiler)));
            harmony.Patch(writer, transpiler: transpiler);
            harmony.Patch(reader, transpiler: transpiler);
        }

        private static MethodInfo RequireTarget(string name, Type[] arguments)
            => AccessTools.DeclaredMethod(typeof(StandardWorker), name, arguments)
                ?? throw new MissingMethodException(typeof(StandardWorker).FullName, name);

        private static bool IsWriter(MethodBase method)
        {
            if (method?.DeclaringType != typeof(StandardWorker) || method.IsStatic
                || method.IsGenericMethod || method.ContainsGenericParameters)
                throw new InvalidOperationException("Unverified work-completion clock target: " + method);
            if (method.Name == "StartPlayingPostAnim" && method.GetParameters().Length == 0)
                return true;
            ParameterInfo[] parameters = method.GetParameters();
            if (method.Name == "Work" && parameters.Length == 1 && parameters[0].ParameterType == typeof(float))
                return false;
            throw new InvalidOperationException("Unverified work-completion clock target: " + method);
        }

        private static void Validate(MethodBase method, IEnumerable<CodeInstruction> instructions)
        {
            bool writer = IsWriter(method);
            List<CodeInstruction> body = instructions.ToList();
            MethodInfo time = AccessTools.PropertyGetter(typeof(Time), nameof(Time.time));
            FieldInfo stamp = AccessTools.Field(typeof(StandardWorker), "workPendingCompletionTime")
                ?? throw new MissingFieldException(typeof(StandardWorker).FullName, "workPendingCompletionTime");
            int reads = body.Count(instruction => instruction.Calls(time));
            int stampReads = body.Count(instruction => instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, stamp));
            int stampWrites = body.Count(instruction => instruction.opcode == OpCodes.Stfld && Equals(instruction.operand, stamp));
            if (reads != 1 || stampReads != (writer ? 0 : 1) || stampWrites != (writer ? 1 : 0))
                throw new InvalidOperationException("Work-completion clock pair changed in " + method
                    + ": clock reads=" + reads + ", stamp reads=" + stampReads + ", stamp writes=" + stampWrites + ".");
            if (!writer && body.Count(instruction => instruction.opcode == OpCodes.Ldc_R4
                    && instruction.operand is float value && value == 10f) != 1)
                throw new InvalidOperationException("Work-completion timeout changed; review its game semantics.");
        }

        internal static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            List<CodeInstruction> body = instructions.ToList();
            Validate(__originalMethod, body);
            bool writer = IsWriter(__originalMethod);
            MethodInfo time = AccessTools.PropertyGetter(typeof(Time), nameof(Time.time));
            MethodInfo replacement = AccessTools.Method(typeof(CanonicalWorkCompletionClock),
                writer ? nameof(CanonicalWorkCompletionClock.Stamp) : nameof(CanonicalWorkCompletionClock.Read));
            foreach (CodeInstruction instruction in body)
            {
                if (!instruction.Calls(time))
                {
                    yield return instruction;
                    continue;
                }
                // Original getter is () -> float; the replacement is (worker)
                // -> float. Preserve incoming branch/exception boundaries on
                // the added load, and leave every original condition/call intact.
                var loadWorker = new CodeInstruction(OpCodes.Ldarg_0);
                loadWorker.labels.AddRange(instruction.labels);
                loadWorker.blocks.AddRange(instruction.blocks);
                yield return loadWorker;
                yield return new CodeInstruction(OpCodes.Call, replacement);
            }
        }
    }
}
