#if DEBUG
using System.IO;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class ResearchRequestLifecycleTests
	{
		[UnitTest(name: "Research deterministic command rejects empty or oversized tech IDs", category: "Sync")]
		public static UnitTestResult ResearchRequestBounds()
		{
			return Rejects(string.Empty) && Rejects(new string('x', 257)) && Serializes("advanced_research")
				? UnitTestResult.Pass("Research input is bounded before deterministic command admission")
				: UnitTestResult.Fail("Research command accepted invalid or rejected valid bounded input");
		}

		private static bool Serializes(string techId)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			new ResearchRequestPacket { TechId = techId }.Serialize(writer);
			return stream.Length > 0;
		}

		private static bool Rejects(string techId)
		{
			try { return !Serializes(techId); }
			catch (InvalidDataException) { return true; }
		}
	}
}
#endif
