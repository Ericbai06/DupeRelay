using HarmonyLib;
using Shared.Profiling;

namespace ONI_Together.Patches.Duplicant
{
	internal class Flatulence_Patch
	{

		[HarmonyPatch(typeof(Flatulence), nameof(Flatulence.Emit))]
		public class Flatulence_Emit_Patch
		{
			/// <summary>
			/// Skip farting for printing pod preview duplicants
			/// </summary>
			/// <param name="data"></param>
			/// <returns></returns>
			public static bool Prefix(Flatulence __instance)
			{
				using var _ = Profiler.Scope();

				if(__instance.IsNullOrDestroyed() || __instance.gameObject.IsNullOrDestroyed())
					return false;

				if (__instance.smi.IsNullOrDestroyed() || __instance.smi.IsNullOrStopped())
					return false;

				return __instance.PrefabID() != GameTags.MinionSelectPreview;
			}
		}
	}
}
