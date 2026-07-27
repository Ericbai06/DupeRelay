#if DEBUG
using System;
using System.IO;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Core;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class PacketBoundsTests
	{
		[UnitTest(name: "Cursor relay trims paths below the datagram budget", category: "Networking")]
		public static UnitTestResult TrimsCursorPathToWireBudget()
		{
			var oversized = ValidCursor();
			oversized.BuildingPrefabId = new string('x', 240);
			oversized.HasUtilityPath = true;
			oversized.UtilityPathData = new uint[500];
			if (!HostBroadcastPacket.TryFitUnreliableRelay(oversized)
				|| !oversized.HasUtilityPath || oversized.UtilityPathData == null
				|| oversized.UtilityPathData.Length >= 500
				|| HostBroadcastPacket.GetRelayWireSize(oversized) >= PacketSender.MAX_PACKET_SIZE_UNRELIABLE)
				return UnitTestResult.Fail("Cursor path was not reduced below the unreliable datagram budget");
			return UnitTestResult.Pass("Cursor relay preserves the fitting path prefix below the datagram budget");
		}

		[UnitTest(name: "Cursor wire rejects invalid deterministic bounds", category: "Networking")]
		public static UnitTestResult CursorWireValidationRejectsInvalidState()
		{
			PlayerCursorPacket[] invalid =
			{
				With(ValidCursor(), packet => packet.PlayerID = 0),
				With(ValidCursor(), packet => packet.Position = new UnityEngine.Vector3(float.NaN, 0f, 0f)),
				With(ValidCursor(), packet => packet.BuildingPrefabId = new string('x', 257)),
				With(ValidCursor(), packet => packet.ViewMinX = 2),
				With(ValidCursor(), packet => packet.ViewMaxX = 1)
			};
			return Array.Exists(invalid, RejectsSerialize)
			       && Array.TrueForAll(invalid, RejectsSerialize)
				? UnitTestResult.Pass("Malformed cursor geometry and identity are rejected before relay")
				: UnitTestResult.Fail("Malformed cursor state was serialized");
		}

		private static PlayerCursorPacket ValidCursor() => new()
		{
			PlayerID = 1, SenderConnectionGeneration = 1, Revision = 1,
			BuildingPrefabId = string.Empty, ViewMinX = 0, ViewMinY = 0, ViewMaxX = 1, ViewMaxY = 1
		};

		private static PlayerCursorPacket With(PlayerCursorPacket packet, Action<PlayerCursorPacket> mutate)
		{
			mutate(packet);
			return packet;
		}

		private static bool RejectsSerialize(PlayerCursorPacket packet)
		{
			try
			{
				using var stream = new MemoryStream();
				using var writer = new BinaryWriter(stream);
				packet.Serialize(writer);
				return false;
			}
			catch (InvalidDataException)
			{
				return true;
			}
		}
	}
}
#endif
