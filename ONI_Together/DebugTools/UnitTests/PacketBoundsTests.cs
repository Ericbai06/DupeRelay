#if DEBUG
using System;
using System.IO;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.States;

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
					With(ValidCursor(), packet => packet.ViewMaxX = -1)
				};
				return Array.TrueForAll(invalid, RejectsSerialize)
					? UnitTestResult.Pass("Malformed cursor geometry and identity are rejected before relay")
				: UnitTestResult.Fail("Malformed cursor state was serialized");
		}

		[UnitTest(
			name: "Packet ingress: empty wire fails closed before decode",
			category: "Networking")]
		public static UnitTestResult EmptyPacketWireFailsClosed()
		{
			bool rejected = !PacketHandler.TryHandleIncoming(
				System.Array.Empty<byte>(),
				new DispatchContext(
					senderId: 41,
					senderIsHost: false,
					connectionGeneration: 1));
			return rejected
				? UnitTestResult.Pass("Empty wire is rejected before packet decoding")
				: UnitTestResult.Fail("Empty wire reached packet decoding or dispatch");
		}

		[UnitTest(
			name: "Ready status packet requires an exact bounded commit proof",
			category: "Networking")]
		public static UnitTestResult ReadyStatusProofWireFailsClosed()
		{
			const long generation = 17;
			DeterministicRegistrationCommitment commitment =
				Protocol12DeterministicFixture.CreateRegistrationCommitment(
					"synthetic:ready-wire|.|state-machine|Fixture");
			var source = new ClientReadyStatusPacket
			{
				SenderId = 41,
				Status = ClientReadyState.Ready,
				PlayerName = "ready-client",
				ReconnectToken = 73,
				SnapshotGeneration = generation,
			};
			source.SetReadyCommitProof(
				new ClientReadyCommitProof(generation, commitment));

			byte[] validBytes = SerializeReady(source);
			var copy = new ClientReadyStatusPacket();
			using (var stream = new MemoryStream(validBytes, writable: false))
			using (var reader = new BinaryReader(stream))
				copy.Deserialize(reader);
			bool exactRoundTrip =
				copy.TryGetReadyCommitProof(out ClientReadyCommitProof proof)
				&& proof.Matches(
					new ClientReadyCommitProof(generation, commitment));
			var unready = new ClientReadyStatusPacket
			{
				SenderId = source.SenderId,
				Status = ClientReadyState.Unready,
				PlayerName = source.PlayerName,
				ReconnectToken = source.ReconnectToken,
				SnapshotGeneration = source.SnapshotGeneration,
			};
			byte[] unreadyBytes = SerializeReady(unready);
			var unreadyCopy = new ClientReadyStatusPacket();
			using (var stream = new MemoryStream(
				       unreadyBytes, writable: false))
			using (var reader = new BinaryReader(stream))
				unreadyCopy.Deserialize(reader);
			bool unreadyRoundTrip =
				unreadyCopy.Status == ClientReadyState.Unready
				&& !unreadyCopy.HasReadyCommitProof
				&& !unreadyCopy.TryGetReadyCommitProof(out _);

			byte[] missingProof = CreateReadyWire(
				ClientReadyState.Ready,
				hasProof: false,
				generation);
			var corruptShape = new ClientReadyStatusPacket
			{
				SenderId = 41,
				Status = ClientReadyState.Ready,
				PlayerName = "ready-client",
				ReconnectToken = 73,
				SnapshotGeneration = generation,
				HasReadyCommitProof = true,
				RegistrationSchemaVersion =
					DeterministicRegistrationCommitment
						.CurrentSchemaVersion,
				RegistrationCount = 1,
				RegistrationStateCount = 0,
				RegistrationSchedulerCount = 0,
				RegistrationDigest = new byte[
					DeterministicRegistrationCommitment.DigestLength],
			};
			var unreadyWithProof = new ClientReadyStatusPacket
			{
				SenderId = source.SenderId,
				Status = ClientReadyState.Unready,
				PlayerName = source.PlayerName,
				ReconnectToken = source.ReconnectToken,
				SnapshotGeneration = source.SnapshotGeneration,
				HasReadyCommitProof = source.HasReadyCommitProof,
				RegistrationSchemaVersion =
					source.RegistrationSchemaVersion,
				RegistrationCount = source.RegistrationCount,
				RegistrationStateCount =
					source.RegistrationStateCount,
				RegistrationSchedulerCount =
					source.RegistrationSchedulerCount,
				RegistrationDigest =
					(byte[])source.RegistrationDigest.Clone(),
			};
			bool failedClosed =
				DeserializeReadyFailsWithInvalidData(
					missingProof,
					"Ready commit proof presence does not match status")
				&& SerializeReadyFailsWith(
					corruptShape,
					"Invalid Ready registration commitment")
				&& SerializeReadyFailsWith(
					unreadyWithProof,
					"Ready commit proof presence does not match status");
			bool mismatchedGenerationRejected = false;
			try
			{
				var mismatched = new ClientReadyStatusPacket
				{
					Status = ClientReadyState.Ready,
					SnapshotGeneration = generation + 1,
				};
				mismatched.SetReadyCommitProof(
					new ClientReadyCommitProof(
						generation, commitment));
			}
			catch (InvalidDataException exception)
			{
				mismatchedGenerationRejected = string.Equals(
					exception.Message,
					"Ready commit proof does not match the packet snapshot",
					StringComparison.Ordinal);
			}

			return exactRoundTrip
			       && unreadyRoundTrip
			       && failedClosed
			       && mismatchedGenerationRejected
				? UnitTestResult.Pass(
					"Ready requires an exact proof while proof-free Unready remains a legal independent transition")
				: UnitTestResult.Fail(
					$"Ready proof wire admission drifted: exact={exactRoundTrip},"
					+ $"unready={unreadyRoundTrip},"
					+ $"failedClosed={failedClosed},generation="
					+ $"{mismatchedGenerationRejected}");
		}

		[UnitTest(
			name: "Ready player name is bounded before UTF-8 allocation",
			category: "Networking")]
		public static UnitTestResult ReadyPlayerNameWireIsStrictAndBounded()
		{
			string maximumName = new(
				'\u754c',
				ClientReadyStatusPacket.MaxPlayerNameChars);
			var maximum = new ClientReadyStatusPacket
			{
				SenderId = 41,
				Status = ClientReadyState.Unready,
				PlayerName = maximumName,
				ReconnectToken = 73,
				SnapshotGeneration = 17,
			};
			byte[] maximumBytes = SerializeReady(maximum);
			var maximumCopy = new ClientReadyStatusPacket();
			using (var stream = new MemoryStream(
				       maximumBytes, writable: false))
			using (var reader = new BinaryReader(stream))
				maximumCopy.Deserialize(reader);
			bool maximumRoundTrip =
				maximumCopy.PlayerName == maximumName;

			var overlong = new ClientReadyStatusPacket
			{
				Status = ClientReadyState.Unready,
				PlayerName = new string(
					'x',
					ClientReadyStatusPacket.MaxPlayerNameChars + 1),
			};
			var invalidSourceUtf8 = new ClientReadyStatusPacket
			{
				Status = ClientReadyState.Unready,
				PlayerName = "\ud800",
			};
			bool serializeRejected =
				SerializeReadyFailsWith(
					overlong,
					"Ready-state player name is too long")
				&& SerializeReadyFailsWith(
					invalidSourceUtf8,
					"Ready-state player name is not valid UTF-8");

			byte[] oversizedLength = CreateReadyNameWire(
				Encode7BitLength(
					ClientReadyStatusPacket.MaxPlayerNameUtf8Bytes + 1),
				System.Array.Empty<byte>());
			byte[] malformedLength = CreateReadyNameWire(
				new byte[] { 0xff, 0xff, 0xff, 0xff, 0x10 },
				System.Array.Empty<byte>());
			byte[] truncated = CreateReadyNameWire(
				Encode7BitLength(3),
				new byte[] { (byte)'a', (byte)'b' });
			byte[] invalidUtf8 = CreateReadyNameWire(
				Encode7BitLength(2),
				new byte[] { 0xc3, 0x28 });
			bool deserializeRejected =
				DeserializeReadyFailsWithInvalidData(
					oversizedLength,
					$"Ready-state player name exceeds "
					+ $"{ClientReadyStatusPacket.MaxPlayerNameUtf8Bytes} UTF-8 bytes")
				&& DeserializeReadyFailsWithInvalidData(
					malformedLength,
					"Invalid Ready-state player name UTF-8 byte length")
				&& DeserializeReadyFailsWithEndOfStream(
					truncated,
					"Ready-state player name is truncated")
				&& DeserializeReadyFailsWithInvalidData(
					invalidUtf8,
					"Ready-state player name is not valid UTF-8");

			return maximumRoundTrip
			       && serializeRejected
			       && deserializeRejected
				? UnitTestResult.Pass(
					"Maximum legal names round-trip while oversized, malformed-length, truncated, and invalid UTF-8 names fail before allocation")
				: UnitTestResult.Fail(
					$"Ready player-name wire bound drifted: maximum="
					+ $"{maximumRoundTrip},serialize={serializeRejected},"
					+ $"deserialize={deserializeRejected}");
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

		private static byte[] SerializeReady(
			ClientReadyStatusPacket packet)
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(
				       stream,
				       System.Text.Encoding.UTF8,
				       leaveOpen: true))
				packet.Serialize(writer);
			return stream.ToArray();
		}

		private static byte[] CreateReadyWire(
			ClientReadyState state,
			bool hasProof,
			long generation)
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(
				       stream,
				       System.Text.Encoding.UTF8,
				       leaveOpen: true))
			{
				writer.Write((int)state);
				writer.Write((ulong)41);
				writer.Write("ready-client");
				writer.Write((ulong)73);
				writer.Write(generation);
				writer.Write(hasProof);
				writer.Write(false);
				writer.Write(false);
				writer.Write(false);
			}
			return stream.ToArray();
		}

		private static byte[] CreateReadyNameWire(
			byte[] encodedLength,
			byte[] payload)
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(
				       stream,
				       System.Text.Encoding.UTF8,
				       leaveOpen: true))
			{
				writer.Write((int)ClientReadyState.Unready);
				writer.Write((ulong)41);
				writer.Write(encodedLength);
				writer.Write(payload);
			}
			return stream.ToArray();
		}

		private static byte[] Encode7BitLength(int value)
		{
			using var stream = new MemoryStream();
			uint remaining = (uint)value;
			do
			{
				byte current = (byte)(remaining & 0x7f);
				remaining >>= 7;
				if (remaining != 0)
					current |= 0x80;
				stream.WriteByte(current);
			} while (remaining != 0);
			return stream.ToArray();
		}

		private static bool SerializeReadyFailsWith(
			ClientReadyStatusPacket packet,
			string expectedMessage)
		{
			try
			{
				SerializeReady(packet);
				return false;
			}
			catch (InvalidDataException exception)
			{
				return string.Equals(
					exception.Message,
					expectedMessage,
					StringComparison.Ordinal);
			}
		}

		private static bool DeserializeReadyFailsWithInvalidData(
			byte[] bytes,
			string expectedMessage)
		{
			try
			{
				DeserializeReady(bytes);
				return false;
			}
			catch (InvalidDataException exception)
			{
				return string.Equals(
					exception.Message,
					expectedMessage,
					StringComparison.Ordinal);
			}
		}

		private static bool DeserializeReadyFailsWithEndOfStream(
			byte[] bytes,
			string expectedMessage)
		{
			try
			{
				DeserializeReady(bytes);
				return false;
			}
			catch (EndOfStreamException exception)
			{
				return string.Equals(
					exception.Message,
					expectedMessage,
					StringComparison.Ordinal);
			}
		}

		private static void DeserializeReady(byte[] bytes)
		{
			using var stream = new MemoryStream(bytes, writable: false);
			using var reader = new BinaryReader(stream);
			new ClientReadyStatusPacket().Deserialize(reader);
		}
	}
}
#endif
