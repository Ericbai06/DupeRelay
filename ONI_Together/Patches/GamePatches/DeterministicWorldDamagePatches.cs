using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Networking.Determinism;
using UnityEngine;

namespace ONI_Together.Patches.GamePatches
{
	[HarmonyPatch(
		typeof(WorldDamage),
		nameof(WorldDamage.ApplyDamage),
		typeof(int),
		typeof(float),
		typeof(int),
		typeof(WorldDamage.DamageType),
		typeof(string),
		typeof(string))]
	internal static class DeterministicWorldDamageCoroutinePatch
	{
		private static IEnumerable<CodeInstruction> Transpiler(
			IEnumerable<CodeInstruction> instructions)
		{
			var start = AccessTools.Method(
				typeof(MonoBehaviour),
				nameof(MonoBehaviour.StartCoroutine),
				[typeof(IEnumerator)]);
			var replacement = AccessTools.Method(
				typeof(DeterministicWorldDamageScheduler),
				nameof(DeterministicWorldDamageScheduler.Start));
			foreach (CodeInstruction instruction in instructions)
			{
				if (!instruction.Calls(start))
				{
					yield return instruction;
					continue;
				}
				var call = new CodeInstruction(OpCodes.Call, replacement);
				call.labels.AddRange(instruction.labels);
				call.blocks.AddRange(instruction.blocks);
				yield return call;
			}
		}
	}

	[HarmonyPatch(typeof(WorldDamage), "Update")]
	internal static class DeterministicWorldDamageUpdatePatch
	{
		private static bool Prefix()
			=> DeterministicFrameManagerGate.ShouldRun();
	}
}
