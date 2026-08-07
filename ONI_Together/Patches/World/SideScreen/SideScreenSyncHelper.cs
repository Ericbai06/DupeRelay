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
	/// Generic sync helpers for Side Screen UI components.
	/// Used by all side screen patches to send building config packets.
	/// </summary>
	public static class SideScreenSyncHelper
	{
		public static bool SyncSliderChange(GameObject target, float value, int sliderIndex = 0)
		{
			using var _ = Profiler.Scope();
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			if (target == null)
				return false;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					target, CommandScope.Building, out SyncTargetId syncTarget))
				return false;

			bool indexed = target.GetComponent<ISliderControl>() != null ||
			               target.GetSMI<ISliderControl>() != null;
			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = syncTarget,
				Cell = Grid.PosToCell(target),
				ConfigHash = NetworkingHash.ForConfigKey(indexed ? "SliderIndex" : "Slider"),
				Value = value,
				ConfigType = indexed ? ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.SliderIndex : ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Float,
				SliderIndex = sliderIndex
			};

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.slider-set", syncTarget, packet);
		}

		public static bool SyncThresholdChange(GameObject target, float value)
		{
			using var _ = Profiler.Scope();

			ProductionLog.Log($"[SideScreenSyncHelper.SyncThresholdChange] Called for {target?.name ?? "null"}, value={value}");

			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			if (target == null)
				return false;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					target, CommandScope.Building, out SyncTargetId syncTarget))
				return false;

			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = syncTarget,
				Cell = Grid.PosToCell(target),
				ConfigHash = NetworkingHash.ForConfigKey("Threshold"),
				Value = value,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Float
			};

			ProductionLog.Log($"[SideScreenSyncHelper.SyncThresholdChange] Sending packet: ConfigHash={packet.ConfigHash}, Value={value}");

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.threshold", syncTarget, packet);
		}

		public static bool SyncThresholdDirection(GameObject target, bool activateAbove)
		{
			using var _ = Profiler.Scope();
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			if (target == null)
				return false;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					target, CommandScope.Building, out SyncTargetId syncTarget))
				return false;

			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = syncTarget,
				Cell = Grid.PosToCell(target),
				ConfigHash = NetworkingHash.ForConfigKey("ThresholdDir"),
				Value = activateAbove ? 1f : 0f,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Boolean
			};

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.threshold-direction", syncTarget, packet);
		}

		public static bool SyncCapacityChange(GameObject target, float value)
		{
			using var _ = Profiler.Scope();
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			if (target == null)
				return false;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					target, CommandScope.Building, out SyncTargetId syncTarget))
				return false;

			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = syncTarget,
				Cell = Grid.PosToCell(target),
				ConfigHash = NetworkingHash.ForConfigKey("Capacity"),
				Value = value,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Float
			};

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.capacity", syncTarget, packet);
		}

        public static bool SyncQueueToggleable(GameObject target, int targetIndex, bool expectedQueue)
        {
	        using var _ = Profiler.Scope();
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
            if (target == null) return false;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					target, CommandScope.Building, out SyncTargetId syncTarget))
				return false;

            var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
            {
				Target = syncTarget,
                Cell = Grid.PosToCell(target),
                ConfigHash = NetworkingHash.ForConfigKey("QueueToggleable"),
                Value = expectedQueue ? 1f : 0f,
                ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Boolean,
				SliderIndex = targetIndex
            };

            ProductionLog.Log($"[SideScreenSyncHelper.SyncQueueToggleable] Sending packet: ConfigHash={packet.ConfigHash}, Value={packet.Value}");

            return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.queue-toggle", syncTarget, packet);
        }
    }
}
