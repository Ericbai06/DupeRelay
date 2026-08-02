using System.Diagnostics;
using ONI_Together.DebugTools.AgentControl;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class ProductionStateHashPerformanceTests
	{
		private const long TransportSafeHashBudgetMilliseconds = 2000;

		[UnitTest(
			name: "Agent receipts exclude internal barrier transitions",
			category: "AgentControl")]
		internal static UnitTestResult InternalBarrierTransitionsAreNotReceipts()
		{
			bool pauseExcluded = !AgentActionReceiptTracker.ShouldTrackPacket(
				new SpeedChangePacket(
					SpeedChangePacket.SpeedState.Paused,
					SpeedChangePacket.BarrierTransition.Pause));
			bool restoreExcluded = !AgentActionReceiptTracker.ShouldTrackPacket(
				new SpeedChangePacket(
					SpeedChangePacket.SpeedState.Normal,
					SpeedChangePacket.BarrierTransition.Restore));
			bool userSpeedTracked = AgentActionReceiptTracker.ShouldTrackPacket(
				new SpeedChangePacket(SpeedChangePacket.SpeedState.Double));
			return pauseExcluded && restoreExcluded && userSpeedTracked
				? UnitTestResult.Pass(
					"Barrier pause/restore stay outside Agent action receipts while user speed remains tracked")
				: UnitTestResult.Fail(
					$"Receipt classification drifted: pause={pauseExcluded}, "
					+ $"restore={restoreExcluded}, user={userSpeedTracked}");
		}

		[UnitTest(
			name: "Loaded-world production state hash stays within the transport budget",
			category: "Determinism",
			headlessUnsupportedReason: "Requires an actual loaded ONI world")]
		internal static UnitTestResult LoadedWorldHashStaysWithinTransportBudget()
		{
			if (Game.Instance == null)
				return UnitTestResult.Skip("Requires an actual loaded ONI world");
			var stopwatch = Stopwatch.StartNew();
			ProductionStateHash.CaptureCurrent();
			stopwatch.Stop();
			return stopwatch.ElapsedMilliseconds <= TransportSafeHashBudgetMilliseconds
				? UnitTestResult.Pass(
					$"Production state hash completed in {stopwatch.ElapsedMilliseconds}ms")
				: UnitTestResult.Fail(
					$"Production state hash took {stopwatch.ElapsedMilliseconds}ms; "
					+ $"budget={TransportSafeHashBudgetMilliseconds}ms");
		}
	}
}
