using HarmonyLib;
using ProductionLog = ONI_Together.Diagnostics.ProductionLog;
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

			ProductionLog.Log($"[ActiveRangeSideScreen_SetTarget] Called for {new_target?.name ?? "null"}");

			if (__instance.target == null)
			{
				ProductionLog.Log("[ActiveRangeSideScreen_SetTarget] Target is null, returning");
				IsSettingTarget = false;
				return;
			}

			// Force update sliders and labels from current component values
			float activateVal = __instance.target.ActivateValue;
			float deactivateVal = __instance.target.DeactivateValue;

			ProductionLog.Log($"[ActiveRangeSideScreen_SetTarget] Reading values: activate={activateVal}, deactivate={deactivateVal}");

			__instance.activateValueSlider.value = activateVal;
			__instance.deactivateValueSlider.value = deactivateVal;
			__instance.activateValueLabel.SetDisplayValue(activateVal.ToString());
			__instance.deactivateValueLabel.SetDisplayValue(deactivateVal.ToString());
			__instance.RefreshTooltips();

			ProductionLog.Log("[ActiveRangeSideScreen_SetTarget] Updated sliders and labels");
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

			if (ActiveRangeSideScreen_SetTarget_Patch.IsSettingTarget)
				return true;
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					__instance.gameObject, CommandScope.Building, out SyncTargetId target))
				return false;

			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("MassageTableActivate"),
				Value = value,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Float
			};

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.massage-activate", target, packet);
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

			if (ActiveRangeSideScreen_SetTarget_Patch.IsSettingTarget)
				return true;
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					__instance.gameObject, CommandScope.Building, out SyncTargetId target))
				return false;

			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("MassageTableDeactivate"),
				Value = value,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Float
			};

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.massage-deactivate", target, packet);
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

			if (ActiveRangeSideScreen_SetTarget_Patch.IsSettingTarget)
				return true;
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					__instance.gameObject, CommandScope.Building, out SyncTargetId target))
				return false;

			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("Activate"),
				Value = value,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Float
			};

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.battery-activate", target, packet);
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

			if (ActiveRangeSideScreen_SetTarget_Patch.IsSettingTarget)
				return true;
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					__instance.gameObject, CommandScope.Building, out SyncTargetId target))
				return false;

			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("Deactivate"),
				Value = value,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Float
			};

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.battery-deactivate", target, packet);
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

			if (ActiveRangeSideScreen_SetTarget_Patch.IsSettingTarget)
				return true;
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					__instance.gameObject, CommandScope.Building, out SyncTargetId target))
				return false;

			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("SmartReservoirActivate"),
				Value = value,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Float
			};

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.reservoir-activate", target, packet);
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

			if (ActiveRangeSideScreen_SetTarget_Patch.IsSettingTarget)
				return true;
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					__instance.gameObject, CommandScope.Building, out SyncTargetId target))
				return false;

			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("SmartReservoirDeactivate"),
				Value = value,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Float
			};

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.reservoir-deactivate", target, packet);
		}
	}

	#endregion
}
