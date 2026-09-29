using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeBucketDispatchPatch
    {
        private static readonly MethodInfo FrameGetter = AccessTools.PropertyGetter(
            typeof(List<List<StateMachineUpdater.BaseUpdateBucket>>), "Item");
        private static readonly MethodInfo BucketUpdate = AccessTools.DeclaredMethod(
            typeof(StateMachineUpdater.BaseUpdateBucket), "Update", new[] { typeof(float) });

        internal static void Install(HarmonyLib.Harmony harmony)
        {
            MethodInfo definitionClear = AccessTools.DeclaredMethod(typeof(StateMachineManager), "Clear", Type.EmptyTypes)
                ?? throw new MissingMethodException(typeof(StateMachineManager).FullName, "Clear");
            MethodInfo schedulerReset = AccessTools.DeclaredMethod(typeof(SimAndRenderScheduler), "Reset", Type.EmptyTypes)
                ?? throw new MissingMethodException(typeof(SimAndRenderScheduler).FullName, "Reset");
            harmony.Patch(definitionClear, prefix: new HarmonyMethod(AccessTools.Method(
                typeof(NativeBucketDispatchPatch), nameof(DefinitionClearPrefix))));
            harmony.Patch(schedulerReset, prefix: new HarmonyMethod(AccessTools.Method(
                typeof(NativeBucketDispatchPatch), nameof(SchedulerResetPrefix))));
            CanonicalBucketDispatch.RecordCurrentOrigins();
            MethodInfo method = AccessTools.DeclaredMethod(typeof(StateMachineUpdater.BucketGroup),
                "AdvanceOneSubTick", new[] { typeof(float) })
                ?? throw new MissingMethodException(typeof(StateMachineUpdater.BucketGroup).FullName, "AdvanceOneSubTick");
            RequireDispatchShape(PatchProcessor.GetOriginalInstructions(method).ToList());
            harmony.Patch(method, transpiler: new HarmonyMethod(AccessTools.Method(
                typeof(NativeBucketDispatchPatch), nameof(Transpiler))));
        }

        private static void DefinitionClearPrefix(StateMachineManager __instance)
            => CanonicalBucketDispatch.BeforeDefinitionRegistryClear(__instance);

        private static void SchedulerResetPrefix(SimAndRenderScheduler __instance)
            => CanonicalBucketDispatch.BeforeSchedulerReset(__instance);

        private static int RequireDispatchShape(List<CodeInstruction> body)
        {
            if (FrameGetter == null || body.Count(instruction => instruction.Calls(FrameGetter)) != 1)
                throw new InvalidOperationException("BucketGroup dispatch no longer reads exactly one current frame list.");
            int update = body.FindIndex(instruction => instruction.Calls(BucketUpdate));
            if (BucketUpdate == null || body.Count(instruction => instruction.Calls(BucketUpdate)) != 1
                || update < 2 || body[update].opcode != OpCodes.Callvirt
                || body[update - 1].opcode != OpCodes.Ldarg_1 || body[update - 2].opcode != OpCodes.Ldloc_3
                || body[update - 1].labels.Count != 0 || body[update].labels.Count != 0
                || body[update - 1].blocks.Count != 0 || body[update].blocks.Count != 0)
                throw new InvalidOperationException("BucketGroup virtual update no longer has the verified bucket/dt load shape.");
            return update - 2;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = instructions.ToList();
            int bucketLoad = RequireDispatchShape(body);
            MethodInfo view = AccessTools.Method(typeof(CanonicalBucketDispatch), nameof(CanonicalBucketDispatch.CreateView));
            MethodInfo guard = AccessTools.Method(typeof(CanonicalBucketDispatch), nameof(CanonicalBucketDispatch.BeforeBucketUpdate));
            for (int index = 0; index < body.Count; index++)
            {
                CodeInstruction instruction = body[index];
                yield return instruction;
                if (instruction.Calls(FrameGetter))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Call, view);
                }
                if (index == bucketLoad)
                {
                    // Keep the original bucket receiver on the stack for its
                    // untouched ldarg.1 / virtual Update instructions.
                    yield return new CodeInstruction(OpCodes.Dup);
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Call, guard);
                }
            }
        }
    }
}
