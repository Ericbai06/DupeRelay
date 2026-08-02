using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.Patches.GamePatches
{
	internal static class PresentationTickClockPatch
	{
		internal static void OnU59SimSubTickPostfix()
		{
			PresentationTickClock.AdvanceLocalTick();
			DeterministicSaveState.ObserveSimulationSubTick();
		}
	}
}
