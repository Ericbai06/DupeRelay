using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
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

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;
			if (__instance.targetSensor == null) return false;

			var identity = __instance.targetSensor.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.targetSensor.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("CritterCountCritters"),
				Value = __instance.targetSensor.countCritters ? 0f : 1f,
				ConfigType = BuildingConfigType.Boolean
			};

			BuildingConfigPacket.SubmitCommand(packet);
			return false;
		}
	}

	[HarmonyPatch(typeof(CritterSensorSideScreen), nameof(CritterSensorSideScreen.ToggleEggs))]
	public static class CritterSensorSideScreen_ToggleEggs_Patch
	{
		public static bool Prefix(CritterSensorSideScreen __instance)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;
			if (__instance.targetSensor == null) return false;

			var identity = __instance.targetSensor.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.targetSensor.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("CritterCountEggs"),
				Value = __instance.targetSensor.countEggs ? 0f : 1f,
				ConfigType = BuildingConfigType.Boolean
			};

			BuildingConfigPacket.SubmitCommand(packet);
			return false;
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

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;
			if (__instance.targetTimedSwitch == null) return false;

			var identity = __instance.targetTimedSwitch.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			// Sync both on and off durations
			var packetOn = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.targetTimedSwitch.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("TimerOnDuration"),
				Value = Traverse.Create(__instance).Field<bool>("cyclesMode").Value
					? __instance.onDurationSlider.value * 600f
					: __instance.onDurationSlider.value,
				ConfigType = BuildingConfigType.Float
			};
			var packetOff = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.targetTimedSwitch.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("TimerOffDuration"),
				Value = Traverse.Create(__instance).Field<bool>("cyclesMode").Value
					? __instance.offDurationSlider.value * 600f
					: __instance.offDurationSlider.value,
				ConfigType = BuildingConfigType.Float
			};

			BuildingConfigPacket.SubmitCommand(packetOn);
			BuildingConfigPacket.SubmitCommand(packetOff);
			return false;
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

			if (IsSettingTarget || BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession)
				return true;
			if (__instance.targetTimedSwitch == null) return false;

			var identity = __instance.targetTimedSwitch.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packetStart = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.targetTimedSwitch.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("StartTime"),
				Value = __instance.startTime.value,
				ConfigType = BuildingConfigType.Float
			};
			var packetDuration = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.targetTimedSwitch.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("Duration"),
				Value = __instance.duration.value,
				ConfigType = BuildingConfigType.Float
			};

			BuildingConfigPacket.SubmitCommand(packetStart);
			BuildingConfigPacket.SubmitCommand(packetDuration);
			return false;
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

			if (__instance.targetTimedSwitch == null) return;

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
