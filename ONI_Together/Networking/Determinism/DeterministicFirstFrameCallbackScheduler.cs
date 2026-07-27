using System.Collections;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicFirstFrameCallbackScheduler
	{
		internal static void Start(System.Action callback)
		{
			if (callback == null)
				return;
			DeterministicGameplayCoroutineScheduler.Start(
				Run(callback));
		}

		private static IEnumerator Run(System.Action callback)
		{
			yield return null;
			callback();
		}
	}
}
