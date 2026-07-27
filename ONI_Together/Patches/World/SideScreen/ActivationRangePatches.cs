using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
using Shared;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for IActivationRangeTarget buildings (SmartReservoir, MassageTable, ActiveRangeSideScreen)
	/// </summary>

	/// <summary>
	/// Force ActiveRangeSideScreen to always refresh from component values when SetTarget is called.
	/// This fixes threshold display sync for SmartReservoir, MassageTable, and other IActivationRangeTarget buildings.
	/// </summary>
	[HarmonyPatch(typeof(ActiveRangeSideScreen), nameof(ActiveRangeSideScreen.SetTarget))]
	public static class ActiveRangeSideScreen_SetTarget_Patch
	{
		internal static bool IsSettingTarget;

		public static void Prefix()
		{
			IsSettingTarget = true;
		}

		public static void Postfix(ActiveRangeSideScreen __instance, GameObject new_target)
		{
			using var _ = Profiler.Scope();

			DebugConsole.Log($"[ActiveRangeSideScreen_SetTarget] Called for {new_target?.name ?? "null"}");

			if (__instance.target == null)
			{
				DebugConsole.Log("[ActiveRangeSideScreen_SetTarget] Target is null, returning");
				return;
			}

			// Force update sliders and labels from current component values
			float activateVal = __instance.target.ActivateValue;
			float deactivateVal = __instance.target.DeactivateValue;

			DebugConsole.Log($"[ActiveRangeSideScreen_SetTarget] Reading values: activate={activateVal}, deactivate={deactivateVal}");

			__instance.activateValueSlider.value = activateVal;
			__instance.deactivateValueSlider.value = deactivateVal;
			__instance.activateValueLabel.SetDisplayValue(activateVal.ToString());
			__instance.deactivateValueLabel.SetDisplayValue(deactivateVal.ToString());
			__instance.RefreshTooltips();

			DebugConsole.Log("[ActiveRangeSideScreen_SetTarget] Updated sliders and labels");
			IsSettingTarget = false;
		}

		public static System.Exception Finalizer(System.Exception __exception)
		{
			IsSettingTarget = false;
			return __exception;
		}
	}

	/// <summary>
	/// Sync MassageTable ActivateValue property changes (threshold slider)
	/// </summary>
	[HarmonyPatch(typeof(MassageTable), "ActivateValue", MethodType.Setter)]
	public static class MassageTable_ActivateValue_Patch
	{
		public static bool Prefix(MassageTable __instance, float value)
		{
			using var _ = Profiler.Scope();

			if (ActiveRangeSideScreen_SetTarget_Patch.IsSettingTarget ||
			    BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession)
				return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("MassageTableActivate"),
				Value = value,
				ConfigType = BuildingConfigType.Float
			};

			BuildingConfigPacket.SubmitCommand(packet);
			return false;
		}
	}

	/// <summary>
	/// Sync MassageTable DeactivateValue property changes (threshold slider)
	/// </summary>
	[HarmonyPatch(typeof(MassageTable), "DeactivateValue", MethodType.Setter)]
	public static class MassageTable_DeactivateValue_Patch
	{
		public static bool Prefix(MassageTable __instance, float value)
		{
			using var _ = Profiler.Scope();

			if (ActiveRangeSideScreen_SetTarget_Patch.IsSettingTarget ||
			    BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession)
				return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("MassageTableDeactivate"),
				Value = value,
				ConfigType = BuildingConfigType.Float
			};

			BuildingConfigPacket.SubmitCommand(packet);
			return false;
		}
	}

	#region BatterySmart (Smart Battery) Patches

	/// <summary>
	/// Sync BatterySmart ActivateValue property changes (upper threshold slider)
	/// </summary>
	[HarmonyPatch(typeof(BatterySmart), "ActivateValue", MethodType.Setter)]
	public static class BatterySmart_ActivateValue_Patch
	{
		public static bool Prefix(BatterySmart __instance, float value)
		{
			using var _ = Profiler.Scope();

			if (ActiveRangeSideScreen_SetTarget_Patch.IsSettingTarget ||
			    BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession)
				return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("Activate"),
				Value = value,
				ConfigType = BuildingConfigType.Float
			};

			BuildingConfigPacket.SubmitCommand(packet);
			return false;
		}
	}

	/// <summary>
	/// Sync BatterySmart DeactivateValue property changes (lower threshold slider)
	/// </summary>
	[HarmonyPatch(typeof(BatterySmart), "DeactivateValue", MethodType.Setter)]
	public static class BatterySmart_DeactivateValue_Patch
	{
		public static bool Prefix(BatterySmart __instance, float value)
		{
			using var _ = Profiler.Scope();

			if (ActiveRangeSideScreen_SetTarget_Patch.IsSettingTarget ||
			    BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession)
				return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("Deactivate"),
				Value = value,
				ConfigType = BuildingConfigType.Float
			};

			BuildingConfigPacket.SubmitCommand(packet);
			return false;
		}
	}

	#endregion

	#region SmartReservoir Direct Property Patches

	/// <summary>
	/// Sync SmartReservoir ActivateValue property changes (threshold slider)
	/// </summary>
	[HarmonyPatch(typeof(SmartReservoir), "ActivateValue", MethodType.Setter)]
	public static class SmartReservoir_ActivateValue_Patch
	{
		public static bool Prefix(SmartReservoir __instance, float value)
		{
			using var _ = Profiler.Scope();

			if (ActiveRangeSideScreen_SetTarget_Patch.IsSettingTarget ||
			    BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession)
				return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("SmartReservoirActivate"),
				Value = value,
				ConfigType = BuildingConfigType.Float
			};

			BuildingConfigPacket.SubmitCommand(packet);
			return false;
		}
	}

	/// <summary>
	/// Sync SmartReservoir DeactivateValue property changes (threshold slider)
	/// </summary>
	[HarmonyPatch(typeof(SmartReservoir), "DeactivateValue", MethodType.Setter)]
	public static class SmartReservoir_DeactivateValue_Patch
	{
		public static bool Prefix(SmartReservoir __instance, float value)
		{
			using var _ = Profiler.Scope();

			if (ActiveRangeSideScreen_SetTarget_Patch.IsSettingTarget ||
			    BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession)
				return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("SmartReservoirDeactivate"),
				Value = value,
				ConfigType = BuildingConfigType.Float
			};

			BuildingConfigPacket.SubmitCommand(packet);
			return false;
		}
	}

	#endregion
}
