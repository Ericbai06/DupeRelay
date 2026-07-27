using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.Patches.GamePatches
{
	[HarmonyPatch]
	internal static class DeterministicKRandomPatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(MinionStartingStats)))
				if (method.Name == "GenerateTraits")
					yield return method;
		}

		private static IEnumerable<CodeInstruction> Transpiler(
			IEnumerable<CodeInstruction> instructions)
		{
			ConstructorInfo randomConstructor =
				AccessTools.Constructor(typeof(KRandom), System.Type.EmptyTypes);
			MethodInfo factory = AccessTools.Method(
				typeof(DeterministicKRandomPatch), nameof(CreateTraitsRandom));
			foreach (CodeInstruction instruction in instructions)
			{
				if (instruction.opcode == OpCodes.Newobj
				    && Equals(instruction.operand, randomConstructor))
					yield return new CodeInstruction(OpCodes.Call, factory);
				else
					yield return instruction;
			}
		}

		private static KRandom CreateTraitsRandom()
			=> DeterministicSimulation.CurrentKRandom();
	}
}
