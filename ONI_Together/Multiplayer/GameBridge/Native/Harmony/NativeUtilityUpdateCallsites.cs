using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeUtilityUpdateCallsites
    {
        private static MethodInfo Fluid => AccessTools.Method(typeof(UtilityNetworkManager<FlowUtilityNetwork, Vent>), "Update");
        private static MethodInfo Solid => AccessTools.Method(typeof(UtilityNetworkManager<FlowUtilityNetwork, SolidConduit>), "Update");

        internal static MethodInfo TargetMethod(MethodInfo target)
        {
            if (target == null || target.DeclaringType != typeof(Game) || target.IsStatic
                || target.ContainsGenericParameters || target.ReturnType != typeof(void)
                || target.GetParameters().Length != 0
                || (target.Name != "Update" && target.Name != "LateUpdate"))
                throw new InvalidOperationException("Utility update caller ABI drifted.");
            var body = PatchProcessor.GetOriginalInstructions(target);
            if (body.Count(instruction => instruction.Calls(Fluid)) != 2
                || body.Count(instruction => instruction.Calls(Solid)) != 1)
                throw new InvalidOperationException("Utility update caller must contain two fluid and one solid refresh.");
            return target;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            int fluids = 0, solids = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                string replacement = null;
                if (instruction.Calls(Fluid)) { fluids++; replacement = nameof(UpdateFluid); }
                else if (instruction.Calls(Solid)) { solids++; replacement = nameof(UpdateSolid); }
                if (replacement != null)
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(NativeUtilityUpdateCallsites), replacement);
                }
                yield return instruction;
            }
            if (fluids != 2 || solids != 1)
                throw new InvalidOperationException("Utility update rewrite requires exactly three original calls.");
        }

        // Patch the two non-generic Game callers, not the Mono-shared generic
        // utility method body. Canonical simulation callers remain original.
        internal static void UpdateFluid(UtilityNetworkManager<FlowUtilityNetwork, Vent> manager)
        {
            if (NativeHarmonyBootstrap.CanonicalWorldInputPrefix()) manager.Update();
        }

        internal static void UpdateSolid(UtilityNetworkManager<FlowUtilityNetwork, SolidConduit> manager)
        {
            if (NativeHarmonyBootstrap.CanonicalWorldInputPrefix()) manager.Update();
        }
    }
}
