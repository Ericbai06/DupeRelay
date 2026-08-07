using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Networking;
using Shared;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for timer and cycle sensors (LogicTimerSensor, LogicTimeOfDaySensor, CritterSensor)
	/// </summary>

	/// <summary>
	/// Sync critter sensor checkbox toggles
	/// </summary>
	[HarmonyPatch(typeof(CritterSensorSideScreen), nameof(CritterSensorSideScreen.ToggleCritters))]
	public static class CritterSensorSideScreen_ToggleCritters_Patch
	{
		public static bool Prefix(CritterSensorSideScreen __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	[HarmonyPatch(typeof(CritterSensorSideScreen), nameof(CritterSensorSideScreen.ToggleEggs))]
	public static class CritterSensorSideScreen_ToggleEggs_Patch
	{
		public static bool Prefix(CritterSensorSideScreen __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Sync timer sensor settings via copy/paste
	/// </summary>
	/// <summary>
	/// Sync timer sensor settings via direct slider changes
	/// </summary>
	[HarmonyPatch(typeof(TimerSideScreen), nameof(TimerSideScreen.ChangeSetting))]
	public static class TimerSideScreen_ChangeSetting_Patch
	{
		public static bool Prefix(TimerSideScreen __instance)
		{
			using var _ = Profiler.Scope();

			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			if (__instance.targetTimedSwitch == null) return false;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					__instance.targetTimedSwitch.gameObject,
					CommandScope.Building,
					out SyncTargetId target))
				return false;

			// Sync both on and off durations
			var packetOn = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.targetTimedSwitch.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("TimerOnDuration"),
				Value = Traverse.Create(__instance).Field<bool>("cyclesMode").Value
					? __instance.onDurationSlider.value * 600f
					: __instance.onDurationSlider.value,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Float
			};
			var packetOff = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.targetTimedSwitch.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("TimerOffDuration"),
				Value = Traverse.Create(__instance).Field<bool>("cyclesMode").Value
					? __instance.offDurationSlider.value * 600f
					: __instance.offDurationSlider.value,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Float
			};

			bool submitOn = WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.timer", target, packetOn);
			bool submitOff = WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.timer", target, packetOff);
			return submitOn && submitOff;
		}
	}

	/// <summary>
	/// Sync LogicTimeOfDaySensor via OnCopySettings (cycle sensor)
	/// </summary>
	/// <summary>
	/// Sync TimeRangeSideScreen.ChangeSetting (cycle sensor slider changes)
	/// </summary>
	[HarmonyPatch(typeof(TimeRangeSideScreen), nameof(TimeRangeSideScreen.ChangeSetting))]
	public static class TimeRangeSideScreen_ChangeSetting_Patch
	{
		internal static bool IsSettingTarget;

		public static bool Prefix(TimeRangeSideScreen __instance)
		{
			using var _ = Profiler.Scope();

			if (IsSettingTarget)
				return true;
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			if (__instance.targetTimedSwitch == null) return false;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					__instance.targetTimedSwitch.gameObject,
					CommandScope.Building,
					out SyncTargetId target))
				return false;

			var packetStart = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.targetTimedSwitch.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("StartTime"),
				Value = __instance.startTime.value,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Float
			};
			var packetDuration = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.targetTimedSwitch.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("Duration"),
				Value = __instance.duration.value,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Float
			};

			bool submitStart = WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.time-range", target, packetStart);
			bool submitDuration = WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.time-range", target, packetDuration);
			return submitStart && submitDuration;
		}
	}

	/// <summary>
	/// Force TimeRangeSideScreen to refresh from component values when SetTarget is called.
	/// </summary>
	[HarmonyPatch(typeof(TimeRangeSideScreen), nameof(TimeRangeSideScreen.SetTarget))]
	public static class TimeRangeSideScreen_SetTarget_Patch
	{
		public static void Prefix()
		{
			TimeRangeSideScreen_ChangeSetting_Patch.IsSettingTarget = true;
		}

		public static void Postfix(TimeRangeSideScreen __instance, GameObject target)
		{
			using var _ = Profiler.Scope();

			if (__instance.targetTimedSwitch == null)
			{
				TimeRangeSideScreen_ChangeSetting_Patch.IsSettingTarget = false;
				return;
			}

			// Force update sliders from current component values
			__instance.startTime.value = __instance.targetTimedSwitch.startTime;
			__instance.duration.value = __instance.targetTimedSwitch.duration;
			TimeRangeSideScreen_ChangeSetting_Patch.IsSettingTarget = false;
		}

		public static System.Exception Finalizer(System.Exception __exception)
		{
			TimeRangeSideScreen_ChangeSetting_Patch.IsSettingTarget = false;
			return __exception;
		}
	}
}
