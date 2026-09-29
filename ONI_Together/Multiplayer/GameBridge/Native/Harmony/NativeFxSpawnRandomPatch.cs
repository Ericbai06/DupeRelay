using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeFxSpawnRandomPatch
    {
        internal static MethodInfo TargetMethod(MethodInfo target)
        {
            if (target == null || target.DeclaringType?.DeclaringType != typeof(Game)
                || target.IsStatic || target.ContainsGenericParameters || target.ReturnType != typeof(void)
                || target.GetParameters().Length != 1 || target.GetParameters()[0].ParameterType != typeof(object))
                throw new InvalidOperationException("Deferred FX callback ABI drifted.");
            var body = PatchProcessor.GetOriginalInstructions(target);
            MethodInfo draw = AccessTools.PropertyGetter(typeof(UnityEngine.Random), "insideUnitCircle");
            if (body.Count(instruction => instruction.Calls(draw)) != 1)
                throw new InvalidOperationException("Deferred FX callback must contain its one presentation draw.");
            FieldInfo field = AccessTools.Field(typeof(Game), "GameInitializeFXSpawners_SpawnFX");
            var initializer = PatchProcessor.GetOriginalInstructions(typeof(Game).TypeInitializer);
            int index = initializer.FindIndex(instruction => instruction.opcode == OpCodes.Stsfld && Equals(instruction.operand, field));
            if (index < 2 || initializer[index - 2].opcode != OpCodes.Ldftn
                || !Equals(initializer[index - 2].operand, target))
                throw new InvalidOperationException("Deferred FX field no longer binds the audited callback.");
            return target;
        }
    }
}
