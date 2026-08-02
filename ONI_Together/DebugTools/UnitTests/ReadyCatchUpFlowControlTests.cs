using ONI_Together.Networking.Determinism;

namespace ONI_Together.DebugTools.UnitTests;

public static class ReadyCatchUpFlowControlTests
{
	[UnitTest(
		name: "Ready client catch-up completes only at an empty exact frontier",
		category: "Determinism")]
	public static UnitTestResult ClientCatchUpRequiresExactEmptyFrontier()
	{
		bool exact = DeterministicSimulation.IsReadyCatchUpConverged(
			desynced: false,
			currentTick: 12,
			confirmedTick: 12,
			pendingHostOpinions: 0);
		bool behind = DeterministicSimulation.IsReadyCatchUpConverged(
			false, 11, 12, 0);
		bool pending = DeterministicSimulation.IsReadyCatchUpConverged(
			false, 12, 12, 1);
		bool desynced = DeterministicSimulation.IsReadyCatchUpConverged(
			true, 12, 12, 0);
		bool uninitialized = DeterministicSimulation.IsReadyCatchUpConverged(
			false, -1, -1, 0);

		return exact && !behind && !pending && !desynced && !uninitialized
			? UnitTestResult.Pass(
				"Ready catch-up requires exact ticks, no pending opinions, and no desync")
			: UnitTestResult.Fail(
				"Ready catch-up accepted an incomplete, desynced, or uninitialized frontier");
	}

	[UnitTest(
		name: "Ready host accepts only the current tick from a known client",
		category: "Determinism")]
	public static UnitTestResult HostCatchUpRequiresExactKnownTick()
	{
		bool exact = DeterministicSimulation.HasClientReachedReadyTick(
			isTransportHost: true,
			clientId: 7,
			hasAcknowledgedTick: true,
			acknowledgedTick: 15,
			currentTick: 15);
		bool behind = DeterministicSimulation.HasClientReachedReadyTick(
			true, 7, true, 14, 15);
		bool ahead = DeterministicSimulation.HasClientReachedReadyTick(
			true, 7, true, 16, 15);
		bool missing = DeterministicSimulation.HasClientReachedReadyTick(
			true, 7, false, 0, 15);
		bool wrongRole = DeterministicSimulation.HasClientReachedReadyTick(
			false, 7, true, 15, 15);
		bool invalidClient = DeterministicSimulation.HasClientReachedReadyTick(
			true, 0, true, 15, 15);
		bool uninitialized = DeterministicSimulation.HasClientReachedReadyTick(
			true, 7, true, -1, -1);

		return exact
		       && !behind
		       && !ahead
		       && !missing
		       && !wrongRole
		       && !invalidClient
		       && !uninitialized
			? UnitTestResult.Pass(
				"Host Ready admission binds one known client to the exact current tick")
			: UnitTestResult.Fail(
				"Host Ready admission accepted the wrong role, identity, or tick frontier");
	}
}
