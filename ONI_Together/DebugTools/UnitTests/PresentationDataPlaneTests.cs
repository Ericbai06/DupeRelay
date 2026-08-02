using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class PresentationDataPlaneTests
	{
		[UnitTest(
			name: "Presentation revisions do not consume deterministic lifecycle revisions",
			category: "Sync")]
		public static UnitTestResult PresentationRevisionClockIsIsolated()
		{
			(int nextNetId, ulong lifecycle) =
				NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
			RemoteMotionPresenter.ResetSessionState();
			long first = RemoteMotionPresenter.NextHostSequence();
			long second = RemoteMotionPresenter.NextHostSequence();
			(int afterNetId, ulong afterLifecycle) =
				NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
			RemoteMotionPresenter.ResetSessionState();

			return first == 1 && second == 2
			       && nextNetId == afterNetId
			       && lifecycle == afterLifecycle
				? UnitTestResult.Pass(
					"Presentation ordering uses an isolated session-scoped sequence")
				: UnitTestResult.Fail(
					$"Presentation ordering polluted deterministic allocators: "
					+ $"sequence={first},{second}, netId={nextNetId}->{afterNetId}, "
					+ $"lifecycle={lifecycle}->{afterLifecycle}");
		}

		[UnitTest(name: "Presentation baseline reset clears pending deterministic UI work", category: "Sync")]
		public static UnitTestResult BaselineResetClearsPresentationPendingState()
		{
			DeterministicPresentationContext.Reset();
			DeterministicPresentationContext.BeginFocusTarget();
			bool pending = DeterministicPresentationContext.FocusTargetPending;
			DeterministicPresentationContext.Reset();
			return pending && !DeterministicPresentationContext.FocusTargetPending
				? UnitTestResult.Pass("Presentation baseline reset releases pending deterministic UI work")
				: UnitTestResult.Fail("Presentation pending state survived reset");
		}
	}
}
