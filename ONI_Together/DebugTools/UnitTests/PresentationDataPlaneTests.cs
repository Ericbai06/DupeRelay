using ONI_Together.Networking.Determinism;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class PresentationDataPlaneTests
	{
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
