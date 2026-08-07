using HarmonyLib;
using System;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for EggIncubator and IncubatorSideScreen synchronization
	/// </summary>

	[HarmonyPatch(typeof(IncubatorSideScreen), nameof(IncubatorSideScreen.SetTarget))]
	public static class IncubatorSideScreen_SetTarget_Patch
	{
		public static void Postfix(IncubatorSideScreen __instance, GameObject target)
		{
			using var _ = Profiler.Scope();

			if (target == null) return;

			if (target.GetComponent<EggIncubator>() == null) return;

			var originalOnClick = __instance.continuousToggle.onClick;

			__instance.continuousToggle.onClick = delegate
			{
				if (ShouldInvokeOriginalClick())
					originalOnClick?.Invoke();
			};
		}

		private static bool ShouldInvokeOriginalClick()
		{
			if (!NativeObservationIngress.TryResolveIncubationDisposition(
					out ProductionNativeIncubationIngressDisposition disposition))
				return true;
			return disposition switch
			{
				ProductionNativeIncubationIngressDisposition
					.NoInstalledSessionRunOriginal => true,
				ProductionNativeIncubationIngressDisposition
					.CommandExecutionRunOriginal => true,
				ProductionNativeIncubationIngressDisposition
					.HostLiveCaptureAndSkipOriginal => false,
				ProductionNativeIncubationIngressDisposition
					.SkipOriginal => false,
				_ => throw new InvalidOperationException(
					"Native incubation ingress policy returned an unknown disposition.")
			};
		}
	}
}
