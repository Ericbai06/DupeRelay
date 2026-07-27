using System.Reflection;
using HarmonyLib;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicFrameManagers
	{
		private static readonly MethodInfo WorldDamageUpdate =
			AccessTools.Method(typeof(WorldDamage), "Update");
		private static readonly MethodInfo GameSchedulerUpdate =
			AccessTools.Method(typeof(GameScheduler), "Update");

		internal static void RunBeforeSimulation()
		{
			DeterministicWorldDamageScheduler.RunReady();
			DeterministicGameplayCoroutineScheduler.RunReady();
			Game game = Game.Instance;
			if (game == null)
				return;
			game.gasConduitSystem?.Update();
			game.liquidConduitSystem?.Update();
			game.solidConduitSystem?.Update();
			game.circuitManager?.RenderEveryTick(
				DeterministicSimulation.SimulationDeltaTime);
			game.logicCircuitManager?.RenderEveryTick(
				DeterministicSimulation.SimulationDeltaTime);
			game.solidConduitFlow?.RenderEveryTick(
				DeterministicSimulation.SimulationDeltaTime);
			Pathfinding.Instance?.RenderEveryTick();
			Singleton<CellChangeMonitor>.Instance?.RenderEveryTick();
			if (GameScheduler.Instance != null)
				GameSchedulerUpdate.Invoke(GameScheduler.Instance, null);
		}

		internal static void RunAfterSimulation()
		{
			AsyncPathProber.Instance?.TickFrame();
			if (WorldDamage.Instance != null)
				WorldDamageUpdate.Invoke(WorldDamage.Instance, null);
		}

		internal static void Reset()
		{
			DeterministicWorldDamageScheduler.Reset();
			DeterministicGameplayCoroutineScheduler.Reset();
			DeterministicSaveCoordinator.Reset();
			DeterministicPresentationContext.Reset();
		}
	}
}
