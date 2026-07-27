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
	/// Patches for LogicAlarm (Automated Notifier) and AlarmSideScreen
	/// </summary>

	/// <summary>
	/// Sync AlarmSideScreen.OnEndEditName (when user edits notification name)
	/// </summary>
	[HarmonyPatch(typeof(AlarmSideScreen), nameof(AlarmSideScreen.OnEndEditName))]
	public static class AlarmSideScreen_OnEndEditName_Patch
	{
			public static bool Prefix(AlarmSideScreen __instance)
		{
			using var _ = Profiler.Scope();

				if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;
				if (__instance.targetAlarm == null) return false;

			var identity = __instance.targetAlarm.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.targetAlarm.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("AlarmName"),
				ConfigType = BuildingConfigType.String,
					StringValue = Traverse.Create(__instance).Field<KInputField>("nameInputField")
						.Value?.field?.text ?? ""
				};

				BuildingConfigPacket.SubmitCommand(packet);
				return false;
		}
	}

	/// <summary>
	/// Sync AlarmSideScreen.OnEndEditTooltip (when user edits notification tooltip)
	/// </summary>
	[HarmonyPatch(typeof(AlarmSideScreen), nameof(AlarmSideScreen.OnEndEditTooltip))]
	public static class AlarmSideScreen_OnEndEditTooltip_Patch
	{
			public static bool Prefix(AlarmSideScreen __instance)
		{
			using var _ = Profiler.Scope();

				if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;
				if (__instance.targetAlarm == null) return false;

			var identity = __instance.targetAlarm.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.targetAlarm.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("AlarmTooltip"),
				ConfigType = BuildingConfigType.String,
					StringValue = Traverse.Create(__instance).Field<KInputField>("tooltipInputField")
						.Value?.field?.text ?? ""
				};

				BuildingConfigPacket.SubmitCommand(packet);
				return false;
		}
	}

	/// <summary>
	/// Sync AlarmSideScreen.TogglePause
	/// </summary>
	[HarmonyPatch(typeof(AlarmSideScreen), nameof(AlarmSideScreen.TogglePause))]
	public static class AlarmSideScreen_TogglePause_Patch
	{
			public static bool Prefix(AlarmSideScreen __instance)
		{
			using var _ = Profiler.Scope();

				if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;
				if (__instance.targetAlarm == null) return false;

			var identity = __instance.targetAlarm.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.targetAlarm.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("AlarmPause"),
					Value = __instance.targetAlarm.pauseOnNotify ? 0f : 1f,
				ConfigType = BuildingConfigType.Boolean
			};

				BuildingConfigPacket.SubmitCommand(packet);
				return false;
		}
	}

	/// <summary>
	/// Sync AlarmSideScreen.ToggleZoom
	/// </summary>
	[HarmonyPatch(typeof(AlarmSideScreen), nameof(AlarmSideScreen.ToggleZoom))]
	public static class AlarmSideScreen_ToggleZoom_Patch
	{
			public static bool Prefix(AlarmSideScreen __instance)
		{
			using var _ = Profiler.Scope();

				if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;
				if (__instance.targetAlarm == null) return false;

			var identity = __instance.targetAlarm.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.targetAlarm.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("AlarmZoom"),
					Value = __instance.targetAlarm.zoomOnNotify ? 0f : 1f,
				ConfigType = BuildingConfigType.Boolean
			};

				BuildingConfigPacket.SubmitCommand(packet);
				return false;
		}
	}

	/// <summary>
	/// Sync AlarmSideScreen.SelectType (notification type selection)
	/// </summary>
	[HarmonyPatch(typeof(AlarmSideScreen), nameof(AlarmSideScreen.SelectType))]
	public static class AlarmSideScreen_SelectType_Patch
	{
			public static bool Prefix(AlarmSideScreen __instance, NotificationType type)
		{
			using var _ = Profiler.Scope();

				if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;
				if (__instance.targetAlarm == null) return false;

			var identity = __instance.targetAlarm.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.targetAlarm.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("AlarmType"),
				Value = (int)type,
				ConfigType = BuildingConfigType.Float
			};

				BuildingConfigPacket.SubmitCommand(packet);
				return false;
		}
	}

	/// <summary>
	/// Force AlarmSideScreen to refresh from component values when SetTarget is called.
	/// </summary>
	[HarmonyPatch(typeof(AlarmSideScreen), nameof(AlarmSideScreen.SetTarget))]
	public static class AlarmSideScreen_SetTarget_Patch
	{
		public static void Postfix(AlarmSideScreen __instance, GameObject target)
		{
			using var _ = Profiler.Scope();

			if (__instance.targetAlarm == null) return;

			// Force update visuals from current component values
			__instance.UpdateVisuals();
			__instance.RefreshToggles();
		}
	}
}
