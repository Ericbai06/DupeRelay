using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class ReconnectBaselineTests
	{
		[UnitTest(name: "Reconnect baseline waits for deterministic quiescence before transfer", category: "Sync")]
		public static UnitTestResult ReconnectBaselineDefersUntilQuiescent()
		{
			var busy = AccessTools.PropertyGetter(
				typeof(DeterministicBaselineReadiness),
				nameof(DeterministicBaselineReadiness.IsBusy));
			bool defers = ReflectionExecutionGraph.Reaches(
				AccessTools.Method(typeof(WorldDataRequestPacket), "OnDispatched"), busy);
			bool retries = ReflectionExecutionGraph.Reaches(
				AccessTools.Method(typeof(WorldDataRequestPacket), "SendDeferredReady"), busy);
			return defers && retries
				? UnitTestResult.Pass("Reconnect baseline defers and retries after deterministic work quiesces")
				: UnitTestResult.Fail("Reconnect baseline no longer respects deterministic quiescence");
		}
	}
}
