using System;
using System.Collections.Generic;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Networking;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	[HarmonyPatch(typeof(SpiceGrinderWorkable), nameof(SpiceGrinderWorkable.SetSelectedOption))]
	public static class SpiceGrinderWorkable_SetSelectedOption_Patch
	{
		internal const string ConfigKey = "SpiceGrinderOption";
		internal static readonly int ConfigHash = NetworkingHash.ForConfigKey(ConfigKey);

		public static bool Prefix(SpiceGrinderWorkable __instance, IConfigurableConsumerOption option)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}

		internal static bool ShouldApplyOption(string currentId, string requestedId)
		{
			return !string.IsNullOrEmpty(requestedId) &&
			       !string.Equals(currentId, requestedId, StringComparison.Ordinal);
		}

		internal static int FindOptionIndex(IReadOnlyList<string> optionIds, string requestedId)
		{
			if (optionIds == null || string.IsNullOrEmpty(requestedId))
				return -1;

			for (int i = 0; i < optionIds.Count; i++)
			{
				if (string.Equals(optionIds[i], requestedId, StringComparison.Ordinal))
					return i;
			}

			return -1;
		}
	}
}
