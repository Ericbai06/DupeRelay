using System;
using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Core;

namespace ONI_Together.Patches.GamePatches
{
	[HarmonyPatch(typeof(Game), "SimEveryTick", typeof(float))]
	internal static class DeterministicSimulationPatch
	{
		[HarmonyPrefix]
		private static bool Prefix(Game __instance, ref float dt, out bool __state)
		{
			__state = false;
			try
			{
				DeterministicBaselinePacket.ApplyDeferredReady();
				if (DeterministicSimulation.TryBeginBaselineFlushFrame())
				{
					RunBaselineFlushFrame(
						() => SimEveryTickOriginal(__instance, 0f));
					return false;
				}
				int ticks = DeterministicSimulation.TicksToRunThisFrame(
					UnityEngine.Time.unscaledDeltaTime);
				if (ticks <= 0)
					return false;
				if (ticks == 1)
				{
					__state = DeterministicSimulation.BeforeSimulationTick(dt);
					if (__state && DeterministicSimulation.Active)
						dt = DeterministicSimulation.SimulationDeltaTime;
					return __state;
				}
				RunCatchUpTicks(__instance, dt, ticks);
				return false;
			}
			catch (Exception exception)
			{
				DeterministicSimulation.AbortSimulationTick(exception);
				throw;
			}
		}

		private static void RunBaselineFlushFrame(System.Action flush)
		{
			Exception failure = null;
			try
			{
				flush();
			}
			catch (Exception exception)
			{
				failure = exception;
			}
			try
			{
				DeterministicSimulation.EndBaselineFlushFrame();
			}
			catch (Exception exception)
			{
				failure ??= exception;
			}
			if (failure != null)
				DeterministicSimulation.RejectBaselineFlush(failure);
		}

		[HarmonyFinalizer]
		private static Exception Finalizer(Exception __exception, bool __state)
		{
			if (!__state)
				return __exception;
			if (__exception != null)
			{
				DeterministicSimulation.AbortSimulationTick(__exception);
				return __exception;
			}
			try
			{
				DeterministicSimulation.AfterSimulationTick();
				return null;
			}
			catch (Exception exception)
			{
				DeterministicSimulation.AbortSimulationTick(exception);
				return exception;
			}
		}

		private static void RunCatchUpTicks(Game instance, float dt, int ticks)
		{
			for (int index = 0; index < ticks; index++)
			{
				if (!DeterministicSimulation.BeforeSimulationTick(dt))
					return;
				try
				{
					SimEveryTickOriginal(instance, DeterministicSimulation.SimulationDeltaTime);
					DeterministicSimulation.AfterSimulationTick();
				}
				catch (Exception exception)
				{
					DeterministicSimulation.AbortSimulationTick(exception);
					throw;
				}
			}
		}

		[HarmonyReversePatch]
		private static void SimEveryTickOriginal(Game instance, float dt)
			=> throw new NotSupportedException("Harmony reverse patch was not applied");
	}
}
