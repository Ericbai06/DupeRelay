using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Patches.GamePatches
{
	internal static class DeterministicFrameManagerGate
	{
		internal static bool ShouldRun()
		{
			if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
				    out RuntimeSessionStatus runtime))
				return true;
			return runtime.IsLive
			       && runtime.NativeMutationContext ==
			       NativeMutationContextKind.CommandExecution;
		}
	}

	[HarmonyPatch(typeof(UtilityNetworkManager<FlowUtilityNetwork, Vent>), "Update")]
	internal static class DeterministicFlowNetworkPatch
	{
		private static bool Prefix()
		{
			return DeterministicFrameManagerGate.ShouldRun();
		}
	}

	[HarmonyPatch(typeof(UtilityNetworkManager<FlowUtilityNetwork, SolidConduit>), "Update")]
	internal static class DeterministicSolidNetworkPatch
	{
		private static bool Prefix()
		{
			return DeterministicFrameManagerGate.ShouldRun();
		}
	}

	[HarmonyPatch(typeof(AsyncPathProber.Manager), "TickFrame")]
	internal static class DeterministicPathProberPatch
	{
		private static bool Prefix()
		{
			return DeterministicFrameManagerGate.ShouldRun();
		}
	}

	[HarmonyPatch(typeof(CircuitManager), nameof(CircuitManager.RenderEveryTick))]
	internal static class DeterministicCircuitManagerPatch
	{
		private static bool Prefix() => DeterministicFrameManagerGate.ShouldRun();
	}

	[HarmonyPatch(typeof(LogicCircuitManager), nameof(LogicCircuitManager.RenderEveryTick))]
	internal static class DeterministicLogicCircuitManagerPatch
	{
		private static bool Prefix() => DeterministicFrameManagerGate.ShouldRun();
	}

	[HarmonyPatch(typeof(SolidConduitFlow), nameof(SolidConduitFlow.RenderEveryTick))]
	internal static class DeterministicSolidConduitFlowPatch
	{
		private static bool Prefix() => DeterministicFrameManagerGate.ShouldRun();
	}

	[HarmonyPatch(typeof(Pathfinding), nameof(Pathfinding.RenderEveryTick))]
	internal static class DeterministicPathfindingPatch
	{
		private static bool Prefix() => DeterministicFrameManagerGate.ShouldRun();
	}

	[HarmonyPatch(typeof(CellChangeMonitor), nameof(CellChangeMonitor.RenderEveryTick))]
	internal static class DeterministicCellChangeMonitorPatch
	{
		private static bool Prefix() => DeterministicFrameManagerGate.ShouldRun();
	}

	[HarmonyPatch(typeof(GameScheduler), "Update")]
	internal static class DeterministicGameSchedulerPatch
	{
		private static bool Prefix() => DeterministicFrameManagerGate.ShouldRun();
	}
}
