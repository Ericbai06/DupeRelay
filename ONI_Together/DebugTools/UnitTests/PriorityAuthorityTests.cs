#if DEBUG
using System.IO;
using ONI_Together.Networking.Packets.Tools.Prioritize;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class PriorityAuthorityTests
	{
		[UnitTest(name: "Priority deterministic command rejects malformed identity and priority", category: "Sync")]
		public static UnitTestResult PriorityRequestBounds()
		{
			return Serializes(1, 2, 3, 1, 5) && Rejects(0, 2, 3, 1, 5) && Rejects(1, 2, 0, 1, 5)
			       && Rejects(1, 2, 3, 2, 2)
				? UnitTestResult.Pass("Priority changes require bounded identity and client priority")
				: UnitTestResult.Fail("Priority command wire validation accepted an invalid request");
		}

		private static bool Serializes(ulong sender, int netId, ulong revision, int priorityClass, int priorityValue)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			new PrioritizeTargetRequestPacket
			{
				SenderId = sender, NetId = netId, TargetLifecycleRevision = revision,
				PriorityClass = priorityClass, PriorityValue = priorityValue
			}.Serialize(writer);
			return stream.Length > 0;
		}

		private static bool Rejects(ulong sender, int netId, ulong revision, int priorityClass, int priorityValue)
		{
			try { return !Serializes(sender, netId, revision, priorityClass, priorityValue); }
			catch (InvalidDataException) { return true; }
		}
	}
}
#endif
