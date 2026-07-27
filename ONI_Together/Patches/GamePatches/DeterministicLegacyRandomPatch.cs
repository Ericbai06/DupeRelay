using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.Patches.GamePatches
{
	[HarmonyPatch]
	internal static class DeterministicLegacyRandomPatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			yield return AccessTools.Constructor(typeof(KRandom), Type.EmptyTypes);
			yield return AccessTools.Constructor(typeof(Random), Type.EmptyTypes);
		}

		private static IEnumerable<CodeInstruction> Transpiler(
			IEnumerable<CodeInstruction> instructions)
		{
			MethodInfo tickCount = AccessTools.PropertyGetter(
				typeof(Environment), nameof(Environment.TickCount));
			MethodInfo seedProvider = AccessTools.Method(
				typeof(DeterministicSimulation),
				nameof(DeterministicSimulation.NextLegacyRandomSeed));
			foreach (CodeInstruction instruction in instructions)
			{
				if ((instruction.opcode == OpCodes.Call
				     || instruction.opcode == OpCodes.Callvirt)
				    && Equals(instruction.operand, tickCount))
					yield return new CodeInstruction(OpCodes.Call, seedProvider);
				else
					yield return instruction;
			}
		}
	}
}
