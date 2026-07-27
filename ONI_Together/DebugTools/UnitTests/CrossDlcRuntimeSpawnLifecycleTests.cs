using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class CrossDlcRuntimeSpawnLifecycleTests
	{
		[UnitTest(name: "Cross-DLC runtime lifecycle joins through the deterministic baseline", category: "Sync")]
		public static UnitTestResult CrossDlcLifecycleUsesDeterministicBaseline()
		{
			bool baseline = ReflectionExecutionGraph.Reaches(
				AccessTools.Method(typeof(WorldDataRequestPacket), "SendWorldData"),
				AccessTools.Method(typeof(DeterministicSimulation), "CaptureBaseline"));
			return baseline
				? UnitTestResult.Pass("Runtime lifecycle join state is captured by the deterministic baseline")
				: UnitTestResult.Fail("Runtime lifecycle join bypassed deterministic baseline capture");
		}
	}
}
