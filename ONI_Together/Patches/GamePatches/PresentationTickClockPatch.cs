using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.Patches.GamePatches
{
	internal static class PresentationTickClockPatch
	{
		internal static void OnNativeSimSubTickPostfix()
		{
			PresentationTickClock.AdvanceLocalTick();
			DeterministicSaveState.ObserveSimulationSubTick();
		}
	}
}
