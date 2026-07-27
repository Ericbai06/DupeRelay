using System;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicBaselineReadiness
	{
		internal static bool IsBusy
			=> DeterministicGameplayCoroutineScheduler.IsBusy
			   || DeterministicPresentationContext.FocusTargetPending;

		internal static void RequireQuiescent(string operation)
		{
			if (IsBusy)
				throw new InvalidOperationException(
					$"Cannot {operation} while deterministic gameplay is pending");
		}
	}
}
