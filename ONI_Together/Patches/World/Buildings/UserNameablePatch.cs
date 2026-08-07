using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.Buildings
{
	internal class UserNameablePatch
	{
		private static int _applyDepth;

		internal static bool IsApplyingPacket => _applyDepth > 0;

		internal static void RunWithPacketGuard(System.Action action)
		{
			_applyDepth++;
			try
			{
				action();
			}
			finally
			{
				_applyDepth--;
			}
		}

		internal static void ResetPacketGuardForTests() => _applyDepth = 0;

		public static void ApplyPacketName(UserNameable nameable, string name)
		{
			using var _ = Profiler.Scope();

			RunWithPacketGuard(() => nameable.SetName(name));
		}

		[HarmonyPatch(typeof(UserNameable), nameof(UserNameable.SetName))]
		public class UserNameable_SetName_Patch
		{
			public static bool Prefix(UserNameable __instance, string name)
			{
				using var _ = Profiler.Scope();

				if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
					return true;
				return WorldProposalSubmission.SubmitEntityName(
					__instance.gameObject, name);
			}
		}
	}
}
