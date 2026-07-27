#if DEBUG
using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class AssignmentAuthorityTests
	{
		[UnitTest(name: "Assignment deterministic command preserves bounded identity data", category: "Sync")]
		public static UnitTestResult AssignmentRequestRoundTrips()
		{
			var source = new AssignmentRequestPacket(new AssignmentData
			{
				TargetNetId = 11,
				Cell = 12,
				AssigneeKind = AssignmentAssigneeKind.Entity,
				AssigneeNetId = 13
			});
			AssignmentRequestPacket copy = RoundTrip(source, new AssignmentRequestPacket());
			return copy.Data.TargetNetId == 11 && copy.Data.Cell == 12
			       && copy.Data.AssigneeKind == AssignmentAssigneeKind.Entity
			       && copy.Data.AssigneeNetId == 13
				? UnitTestResult.Pass("Assignment command retains its bounded deterministic identity")
				: UnitTestResult.Fail("Assignment command changed its deterministic identity on the wire");
		}

		[UnitTest(name: "Assignment deterministic command rejects malformed identity data", category: "Sync")]
		public static UnitTestResult AssignmentRequestRejectsMalformedData()
		{
			try
			{
				new AssignmentRequestPacket(new AssignmentData { TargetNetId = 0 }).Serialize(new BinaryWriter(new MemoryStream()));
				return UnitTestResult.Fail("Malformed assignment data was serialized");
			}
			catch (InvalidDataException)
			{
				return UnitTestResult.Pass("Malformed assignment data is rejected before deterministic dispatch");
			}
		}

		[UnitTest(name: "Assignment group membership command preserves bounded targets", category: "Sync")]
		public static UnitTestResult GroupMembershipRoundTrips()
		{
			var source = new AssignmentGroupMemberRequestPacket
			{
				ControllerNetId = 21, Cell = 22, MinionNetId = 23, IsMember = true
			};
			AssignmentGroupMemberRequestPacket copy = RoundTrip(source, new AssignmentGroupMemberRequestPacket());
			return copy.ControllerNetId == 21 && copy.Cell == 22 && copy.MinionNetId == 23 && copy.IsMember
				? UnitTestResult.Pass("Group membership uses a bounded deterministic target")
				: UnitTestResult.Fail("Group membership changed on the deterministic command wire");
		}

		private static T RoundTrip<T>(T source, T copy) where T : IPacket
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) source.Serialize(writer);
			stream.Position = 0;
			using var reader = new BinaryReader(stream);
			copy.Deserialize(reader);
			return copy;
		}
	}
}
#endif
