using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeCarriedTrackerClockPatch
    {
        internal static void Install(HarmonyLib.Harmony harmony, NativeHarmonyTargetCatalog catalog)
        {
            Validate(catalog.Get("carried-tracker.start"), catalog.Get("carried-tracker.set-controllers"),
                catalog.Get("carried-tracker.destroy"), catalog.Get("carried-tracker.late-update"));
            ValidateItemLifecycle(catalog.Get("carried-tracker.add-item"), catalog.Get("carried-tracker.remove-item"));
            harmony.Patch(catalog.Get("carried-tracker.start"), prefix: Method(nameof(StartPrefix)), postfix: Method(nameof(StartPostfix)));
            harmony.Patch(catalog.Get("carried-tracker.add-item"), postfix: Method(nameof(AddedPostfix)));
            harmony.Patch(catalog.Get("carried-tracker.remove-item"), prefix: Method(nameof(RetirePrefix)));
            harmony.Patch(catalog.Get("carried-tracker.set-controllers"), postfix: Method(nameof(RegisterPostfix)));
            harmony.Patch(catalog.Get("carried-tracker.destroy"), prefix: Method(nameof(RemovePrefix)));
            harmony.Patch(catalog.Get("carried-tracker.late-update"), prefix: Method(nameof(LateUpdatePrefix)));
        }

        private static HarmonyMethod Method(string name)
            => new(AccessTools.Method(typeof(NativeCarriedTrackerClockPatch), name));
        internal static bool StartPrefix(KBatchedAnimTracker __instance) => CanonicalCarriedTrackerClock.AllowStart(__instance);
        internal static void StartPostfix(KBatchedAnimTracker __instance) => CanonicalCarriedTrackerClock.Started(__instance);
        internal static void AddedPostfix(GameObject go) => CanonicalCarriedTrackerClock.Added(go);
        internal static void RetirePrefix(GameObject go) => CanonicalCarriedTrackerClock.BeforeRemove(go);
        internal static void RegisterPostfix(KBatchedAnimTracker __instance) => CanonicalCarriedTrackerClock.Register(__instance);
        internal static void RemovePrefix(KBatchedAnimTracker __instance) => CanonicalCarriedTrackerClock.Remove(__instance);
        internal static bool LateUpdatePrefix(KBatchedAnimTracker __instance) => CanonicalCarriedTrackerClock.AllowLateUpdate(__instance);

        private static void ValidateItemLifecycle(MethodInfo add, MethodInfo remove)
        {
            foreach (MethodInfo method in new[] { add, remove })
                if (method == null || method.DeclaringType != typeof(MinionBrain) || method.IsStatic || method.ReturnType != typeof(void)
                    || method.GetParameters().Length != 1 || method.GetParameters()[0].ParameterType != typeof(GameObject))
                    throw new InvalidOperationException("Unverified stock carried tracker item lifecycle.");
            var adds = PatchProcessor.GetOriginalInstructions(add).ToList();
            var removes = PatchProcessor.GetOriginalInstructions(remove).ToList();
            if (adds.Count(instruction => instruction.operand is MethodInfo method && method.Name == "AddComponent"
                    && method.IsGenericMethod && method.GetGenericArguments().SequenceEqual(new[] { typeof(KBatchedAnimTracker) })) != 1
                || removes.Count(instruction => instruction.operand is MethodInfo method && method.DeclaringType == typeof(UnityEngine.Object) && method.Name == "Destroy") != 1)
                throw new InvalidOperationException("Stock carried tracker add/deferred remove body changed.");
        }

        private static void Validate(params MethodInfo[] targets)
        {
            if (targets.Length != 4 || targets.Any(method => method == null || method.DeclaringType != typeof(KBatchedAnimTracker)
                || method.IsStatic || method.ContainsGenericParameters || method.ReturnType != typeof(void)))
                throw new InvalidOperationException("Unverified carried tracker native lifecycle targets.");
            MethodInfo update = AccessTools.DeclaredMethod(typeof(KBatchedAnimTracker), "UpdateFrame", Type.EmptyTypes);
            List<CodeInstruction> late = PatchProcessor.GetOriginalInstructions(targets[3]).ToList();
            if (late.Count(instruction => instruction.Calls(update)) != 1
                || late.Count(instruction => instruction.opcode == OpCodes.Ldfld && instruction.operand is FieldInfo field && field.Name == "alive") != 1
                || late.Count(instruction => instruction.operand is MethodInfo method && method.Name == "set_enabled") != 1)
                throw new InvalidOperationException("Carried tracker LateUpdate native tail changed.");
            List<CodeInstruction> frame = PatchProcessor.GetOriginalInstructions(update).ToList();
            if (frame.Count(instruction => instruction.operand is MethodInfo method && method.Name == "SetPosition") != 2
                || frame.Count(instruction => instruction.operand is MethodInfo method && method.Name == "GetSymbolLocalTransform") != 1
                || frame.Count(instruction => instruction.operand is MethodInfo method && method.Name == "GetTransformMatrix") != 2)
                throw new InvalidOperationException("Carried tracker position/bone calculation changed.");
            MethodInfo sample = AccessTools.DeclaredMethod(typeof(KAnimControllerBase), "GetFrameIdx", new[] { typeof(float), typeof(bool) });
            List<CodeInstruction> sampleBody = PatchProcessor.GetOriginalInstructions(sample).ToList();
            if (sampleBody.Count(instruction => instruction.operand is MethodInfo method && method.Name == "GetFrameIdx") != 1
                || sampleBody.Any(instruction => instruction.opcode == OpCodes.Stfld || instruction.opcode == OpCodes.Stsfld))
                throw new InvalidOperationException("Native animation frame calculation is no longer read-only.");
            foreach (var pair in new[] { (typeof(KAnimControllerBase), "curAnimFrameIdx", typeof(int)),
                (typeof(KBatchedAnimTracker), "alive", typeof(bool)), (typeof(KBatchedAnimController), "batch", typeof(KAnimBatch)) })
                if (AccessTools.Field(pair.Item1, pair.Item2)?.FieldType != pair.Item3)
                    throw new InvalidOperationException("Carried tracker cached field changed: " + pair.Item2);
        }
    }
}
