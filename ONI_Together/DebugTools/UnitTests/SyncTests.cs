using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class SyncTests
	{
		[UnitTest(name: "Deterministic baseline capture is the active world synchronization boundary", category: "Sync")]
		public static UnitTestResult BaselineIsActiveWorldSynchronizationBoundary()
		{
			bool captures = ReflectionExecutionGraph.Reaches(
				AccessTools.Method(typeof(WorldDataRequestPacket), "SendWorldData"),
				AccessTools.Method(typeof(DeterministicSimulation), "CaptureBaseline"));
			return captures
				? UnitTestResult.Pass("World join synchronization captures the deterministic baseline")
				: UnitTestResult.Fail("World join synchronization bypassed deterministic baseline capture");
		}
	}
}
