using HarmonyLib;
using ONI_Together.Networking.Components;
using System.Runtime.CompilerServices;
using Shared.Profiling;
using UnityEngine;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.Patches.World.SideScreen
{
	internal sealed class SideScreenTarget
	{
		public GameObject GameObject;
	}

	[HarmonyPatch(typeof(SliderSet), "SetValue")]
	public static class SliderSet_SetValue_Patch
	{
		private static readonly ConditionalWeakTable<SliderSet, SideScreenTarget> Targets = new();

		internal static void Bind(SliderSet sliderSet, GameObject target)
		{
			Targets.Remove(sliderSet);
			Targets.Add(sliderSet, new SideScreenTarget { GameObject = target });
		}

		internal static void Unbind(SliderSet sliderSet) => Targets.Remove(sliderSet);

		public static bool Prefix(SliderSet __instance, float value)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;
			if (!Targets.TryGetValue(__instance, out SideScreenTarget target)) return true;

			if (ShouldRoundValue(target.GameObject)) value = Mathf.Round(value);
			SideScreenSyncHelper.SyncSliderChange(target.GameObject, value, __instance.index);
			return false;
		}

		private static bool ShouldRoundValue(GameObject target)
		{
			if (target == null)
			{
				DebugConsole.LogError("Target is null on SliderPatch->ShouldRoundValue defaulting to false");
				return false;
			}

			return target.GetComponent<ManualGenerator>() != null
			       || target.GetComponent<EnergyGenerator>() != null
			       || target.GetComponent<SpaceHeater>() != null;
		}
	}

	[HarmonyPatch(typeof(SingleSliderSideScreen), "SetTarget")]
	public static class SingleSliderSideScreen_SetTarget_Patch
	{
		public static void Prefix(SingleSliderSideScreen __instance)
		{
			foreach (SliderSet sliderSet in __instance.sliderSets)
				SliderSet_SetValue_Patch.Unbind(sliderSet);
		}

		public static void Postfix(SingleSliderSideScreen __instance, GameObject new_target)
		{
			using var _ = Profiler.Scope();

			if (new_target == null) return;

			new_target.AddOrGet<NetworkIdentity>().RegisterIdentity();
			foreach (SliderSet sliderSet in __instance.sliderSets)
				SliderSet_SetValue_Patch.Bind(sliderSet, new_target);
		}
	}

	[HarmonyPatch(typeof(IntSliderSideScreen), "SetTarget")]
	public static class IntSliderSideScreen_SetTarget_Patch
	{
		public static void Prefix(IntSliderSideScreen __instance)
		{
			foreach (SliderSet sliderSet in __instance.sliderSets)
				SliderSet_SetValue_Patch.Unbind(sliderSet);
		}

		public static void Postfix(IntSliderSideScreen __instance, GameObject new_target)
		{
			using var _ = Profiler.Scope();

			if (new_target == null) return;

			new_target.AddOrGet<NetworkIdentity>().RegisterIdentity();
			foreach (SliderSet sliderSet in __instance.sliderSets)
				SliderSet_SetValue_Patch.Bind(sliderSet, new_target);
		}
	}

	[HarmonyPatch(typeof(SingleCheckboxSideScreen), nameof(SingleCheckboxSideScreen.SetTarget))]
	public static class SingleCheckboxSideScreen_SetTarget_Patch
	{
		private static readonly ConditionalWeakTable<SingleCheckboxSideScreen, SideScreenTarget> Targets = new();

		public static void Prefix(SingleCheckboxSideScreen __instance) => Targets.Remove(__instance);

		public static void Postfix(SingleCheckboxSideScreen __instance, GameObject target)
		{
			using var _ = Profiler.Scope();

			if (target == null) return;

			target.AddOrGet<NetworkIdentity>().RegisterIdentity();
			Targets.Remove(__instance);
			Targets.Add(__instance, new SideScreenTarget { GameObject = target });
		}

		internal static bool TryGetTarget(SingleCheckboxSideScreen screen, out SideScreenTarget target)
			=> Targets.TryGetValue(screen, out target);
	}

	[HarmonyPatch(typeof(SingleCheckboxSideScreen), "OnValueChanged")]
	public static class SingleCheckboxSideScreen_OnValueChanged_Patch
	{
		public static bool Prefix(SingleCheckboxSideScreen __instance, bool value)
		{
			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;
			if (!SingleCheckboxSideScreen_SetTarget_Patch.TryGetTarget(
				    __instance, out SideScreenTarget target))
				return true;
			SideScreenSyncHelper.SyncCheckboxChange(target.GameObject, value);
			return false;
		}
	}
}
