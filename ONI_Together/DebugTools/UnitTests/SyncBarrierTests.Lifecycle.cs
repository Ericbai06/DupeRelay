using ONI_Together.Networking;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class SyncBarrierLifecycleTests
	{
		[UnitTest(name: "Sync barrier rejects a mismatched transport sender", category: "Sync")]
		public static UnitTestResult BarrierBindsRequestsToTransportSender()
		{
			return !SyncBarrier.SenderMatches(11, 12) && SyncBarrier.SenderMatches(11, 11)
				? UnitTestResult.Pass("Sync barrier keeps request identity bound to the transport sender")
				: UnitTestResult.Fail("Sync barrier sender binding drifted");
		}
	}
}
