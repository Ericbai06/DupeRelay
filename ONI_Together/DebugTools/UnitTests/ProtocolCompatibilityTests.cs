using System;
using System.IO;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Handshake;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.Transport;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class ProtocolCompatibilityTests
	{
		private sealed class RecordingSender : TransportPacketSender
		{
			internal readonly System.Collections.Generic.List<IPacket> Packets = new();
			internal readonly System.Collections.Generic.List<PacketSendMode> SendModes = new();
			public override bool SendPacket(
				object connection,
				SerializedPacket packet,
				PacketSendMode sendMode = PacketSendMode.ReliableImmediate)
			{
				Packets.Add(packet.Packet);
				SendModes.Add(sendMode);
				return true;
			}
		}

		private sealed class RecordingServer : TransportServer
		{
			internal int KickCount;
			public override void Prepare() { }
			public override void Start() { }
			public override void Stop() { }
			public override void CloseConnections() { }
			public override void Update() { }
			public override void OnMessageRecieved() { }
			public override void KickClient(ulong clientId) => KickCount++;
		}
		[UnitTest(name: "Protocol version: deterministic wire is current v12 only", category: "Networking")]
		public static UnitTestResult PresentationWireIsCurrentVersionOnly()
		{
			const int expectedProtocolVersion = 12;
			return ProtocolCompatibility.CurrentProtocolVersion == expectedProtocolVersion
		       && ProtocolCompatibility.SupportsVersion(expectedProtocolVersion)
		       && !ProtocolCompatibility.SupportsVersion(expectedProtocolVersion - 1)
		       && !ProtocolCompatibility.SupportsVersion(expectedProtocolVersion + 1)
			? UnitTestResult.Pass("Protocol v12 rejects every non-current wire version")
			: UnitTestResult.Fail(
					$"Expected current v12-only protocol, got {ProtocolCompatibility.CurrentProtocolVersion}");
		}

		[UnitTest(
			name: "Protocol metadata: every production field is an exact gate",
			category: "Networking")]
		public static UnitTestResult EveryProductionMetadataFieldIsExact()
		{
			ProtocolCompatibility.MetadataSnapshot local = TestMetadata();
			if (!ProtocolCompatibility.TryValidateMetadata(
				    local, local, localIsHost: true, out string exactReason))
				return UnitTestResult.Fail(
					"Byte-identical production metadata was rejected: " + exactReason);

			foreach (var mismatch in MetadataMismatches())
			{
				if (ProtocolCompatibility.TryValidateMetadata(
					    local, mismatch.Remote, localIsHost: true, out string reason))
					return UnitTestResult.Fail(
						$"{mismatch.Field} mismatch was accepted");
				if (!string.Equals(
					    reason, mismatch.ExpectedReason, StringComparison.Ordinal))
					return UnitTestResult.Fail(
						$"{mismatch.Field} did not produce its field-level reason: {reason}");
			}

			return UnitTestResult.Pass(
				"Protocol, packet registry, mod version, game build, DLL, and DLC metadata are exact gates");
		}

		[UnitTest(
			name: "Protocol metadata: host and client enforce one bidirectional contract",
			category: "Networking")]
		public static UnitTestResult HostAndClientShareMetadataContract()
		{
			ProtocolCompatibility.MetadataSnapshot host = TestMetadata();
			if (!ProtocolCompatibility.TryValidateMetadata(
				    host, host, localIsHost: true, out _)
			    || !ProtocolCompatibility.TryValidateMetadata(
				    host, host, localIsHost: false, out _))
				return UnitTestResult.Fail(
					"Exact metadata was not accepted in both handshake directions");

			foreach (var mismatch in MetadataMismatches())
			{
				bool hostAccepted = ProtocolCompatibility.TryValidateMetadata(
					host,
					mismatch.Remote,
					localIsHost: true,
					out string hostReason);
				bool clientAccepted = ProtocolCompatibility.TryValidateMetadata(
					mismatch.Remote,
					host,
					localIsHost: false,
					out string clientReason);
				if (hostAccepted || clientAccepted
				    || !string.Equals(
					    hostReason, clientReason, StringComparison.Ordinal)
				    || !string.Equals(
					    hostReason,
					    mismatch.ExpectedReason,
					    StringComparison.Ordinal))
					return UnitTestResult.Fail(
						$"{mismatch.Field} differs by handshake direction: "
						+ $"host='{hostReason}', client='{clientReason}'");
			}

			return UnitTestResult.Pass(
				"Host admission and client host-validation reject every field with the same host/peer reason");
		}

		[UnitTest(
			name: "Protocol rejection response: empty metadata preserves host reason",
			category: "Networking")]
		public static UnitTestResult RejectionMetadataCannotMaskProtocolRejection()
		{
			const string rejectionReason =
				"Host rejected this client before compatibility admission.";
			var rejection = new GameStateRequestPacket
			{
				ProtocolVersion = 0,
				PacketRegistryFingerprint = 0,
				ModVersion = string.Empty,
				GameBuild = 0,
				ModBuildFingerprint = string.Empty,
				ProtocolAccepted = false,
				ProtocolFailureReason = rejectionReason,
			};
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(
				       stream, System.Text.Encoding.UTF8, true))
				rejection.Serialize(writer);
			stream.Position = 0;
			var decoded = new GameStateRequestPacket();
			using (var reader = new BinaryReader(
				       stream, System.Text.Encoding.UTF8, true))
				decoded.Deserialize(reader);

			bool accepted = GameClient.TryValidateHostProtocol(
				decoded, out _, out string message);
			return decoded.HasProtocolMetadata
			       && !accepted
			       && string.Equals(
				       message, rejectionReason, StringComparison.Ordinal)
				? UnitTestResult.Pass(
					"ProtocolAccepted=false wins before empty or zero compatibility fields")
				: UnitTestResult.Fail(
					"Empty rejection metadata replaced or bypassed the host rejection reason");
		}

		private static ProtocolCompatibility.MetadataSnapshot TestMetadata(
			int protocolVersion = 12,
			int packetRegistryFingerprint = 8675309,
			string modVersion = "1.10.0",
			int gameBuild = 744825,
			string modBuildFingerprint = null,
			string[] activeDlcIds = null)
			=> new(
				protocolVersion,
				packetRegistryFingerprint,
				modVersion,
				gameBuild,
				modBuildFingerprint ?? new string('a', 64),
				activeDlcIds ?? new[] { "EXPANSION1_ID" });

		private static (
			string Field,
			ProtocolCompatibility.MetadataSnapshot Remote,
			string ExpectedReason)[] MetadataMismatches()
			=>
			[
				(
					"protocol version",
					TestMetadata(protocolVersion: 13),
					string.Format(
						STRINGS.UI.PROTOCOL.PROTOCOL_MISMATCH, 12, 13)),
				(
					"packet registry fingerprint",
					TestMetadata(packetRegistryFingerprint: 8675310),
					string.Format(
						STRINGS.UI.PROTOCOL.PACKET_REGISTRY_MISMATCH,
						8675309,
						8675310)),
				(
					"mod version",
					TestMetadata(modVersion: "1.10.1"),
					string.Format(
						STRINGS.UI.PROTOCOL.MOD_VERSION_MISMATCH,
						"1.10.0",
						"1.10.1")),
				(
					"game build",
					TestMetadata(gameBuild: 744826),
					string.Format(
						STRINGS.UI.PROTOCOL.GAME_BUILD_MISMATCH,
						744825,
						744826)),
				(
					"mod DLL fingerprint",
					TestMetadata(
						modBuildFingerprint: new string('b', 64)),
					STRINGS.UI.PROTOCOL.MOD_BUILD_MISMATCH),
				(
					"active DLC IDs",
					TestMetadata(activeDlcIds: new[] { "DLC2_ID" }),
					string.Format(
						STRINGS.UI.PROTOCOL.DLC_MISMATCH,
						"EXPANSION1_ID",
						"DLC2_ID")),
			];

		[UnitTest(name: "Protocol rejection ACK: sender and generation are bound", category: "Networking")]
		public static UnitTestResult ProtocolRejectionAckBindsConnectionGeneration()
		{
			var original = new System.Collections.Generic.Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			try
			{
				MultiplayerSession.ConnectedPlayers.Clear();
				object connection = new();
				var player = new MultiplayerPlayer(42);
				long generation = player.BeginConnection(connection);
				MultiplayerSession.ConnectedPlayers.Add(42, player);
				var expected = new ProtocolRejectionKey(42, connection, generation);
				DispatchContext valid = DispatchContext.FromRiptide(
					senderId: 42,
					senderIsHost: false,
					connectionGeneration: generation,
					sessionEpoch: 0);
				bool acceptsCurrent = ProtocolRejectionBarrier.IsValidAck(
					expected, ProtocolCompatibility.CurrentProtocolVersion, valid);
				long replacementGeneration = player.BeginConnection(new object());
				DispatchContext stale = DispatchContext.FromRiptide(
					senderId: 42,
					senderIsHost: false,
					connectionGeneration: generation,
					sessionEpoch: 0);
				DispatchContext replacement = DispatchContext.FromRiptide(
					senderId: 42,
					senderIsHost: false,
					connectionGeneration: replacementGeneration,
					sessionEpoch: 0);
				bool rejectsExactOldConnection = !ProtocolRejectionBarrier.IsValidAck(
					expected, ProtocolCompatibility.CurrentProtocolVersion, stale);
				bool rejectsReplacementConnection = !ProtocolRejectionBarrier.IsValidAck(
					expected, ProtocolCompatibility.CurrentProtocolVersion, replacement);
				return acceptsCurrent
				       && rejectsExactOldConnection
				       && rejectsReplacementConnection
					? UnitTestResult.Pass(
						"Protocol rejection ACK is bound to the exact Riptide connection identity and generation")
					: UnitTestResult.Fail("Protocol rejection ACK accepted stale connection state");
			}
			finally
			{
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (var pair in original)
					MultiplayerSession.ConnectedPlayers.Add(pair.Key, pair.Value);
			}
		}

		[UnitTest(name: "Protocol rejection timeout cannot kick a reconnected client", category: "Networking")]
		public static UnitTestResult ProtocolRejectionTimeoutBindsConnectionObject()
		{
			TransportServer originalServer = NetworkConfig.TransportServer;
			var original = new System.Collections.Generic.Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			var server = new RecordingServer();
			try
			{
				NetworkConfig.TransportServer = server;
				MultiplayerSession.ConnectedPlayers.Clear();
				var player = new MultiplayerPlayer(42);
				object oldConnection = new();
				long oldGeneration = player.BeginConnection(oldConnection);
				MultiplayerSession.ConnectedPlayers.Add(42, player);
				var oldKey = new ProtocolRejectionKey(42, oldConnection, oldGeneration);
				ProtocolRejectionBarrier.Begin(42, oldConnection, oldGeneration);
				player.BeginConnection(new object());
				ProtocolRejectionBarrier.ExpireForTests(oldKey);
				return server.KickCount == 0
					? UnitTestResult.Pass("Old rejection timer ignored the replacement connection")
					: UnitTestResult.Fail("Old rejection timer kicked a reconnected client");
			}
			finally
			{
				ProtocolRejectionBarrier.Reset();
				NetworkConfig.TransportServer = originalServer;
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (var pair in original)
					MultiplayerSession.ConnectedPlayers.Add(pair.Key, pair.Value);
			}
		}

		[UnitTest(name: "Missing protocol metadata uses reliable rejection ACK barrier", category: "Networking")]
		public static UnitTestResult LegacyRequestUsesReliableRejectionBarrier()
		{
			TransportPacketSender originalSender = NetworkConfig.TransportPacketSender;
			TransportServer originalServer = NetworkConfig.TransportServer;
			bool originalHost = MultiplayerSession.IsTransportHost;
			bool originalSession = MultiplayerSession.InSession;
			ulong originalHostId = MultiplayerSession.HostUserID;
			var original = new System.Collections.Generic.Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			var sender = new RecordingSender();
			var server = new RecordingServer();
			try
			{
				NetworkConfig.TransportPacketSender = sender;
				NetworkConfig.TransportServer = server;
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.InSession = true;
				MultiplayerSession.HostUserID = 1;
				MultiplayerSession.ConnectedPlayers.Clear();
				var player = new MultiplayerPlayer(42);
				player.BeginConnection(new object());
				MultiplayerSession.ConnectedPlayers.Add(42, player);
				DispatchContext currentRiptide = DispatchContext.FromRiptide(
					senderId: 42,
					senderIsHost: false,
					connectionGeneration: player.ConnectionGeneration,
					sessionEpoch: 0);
				bool rejected = PacketHandler.TryHandleIncoming(
					LegacyRequestBytes(42),
					currentRiptide);
				bool acked = PacketHandler.TryHandleIncoming(
					PacketSender.SerializePacketForSending(
						ProtocolRejectedAckPacket.Create(ProtocolCompatibility.CurrentProtocolVersion)),
					currentRiptide);
				return rejected && acked && sender.Packets.Count == 1
				       && sender.Packets[0] is GameStateRequestPacket response
				       && sender.SendModes.Count == 1
				       && sender.SendModes[0] == PacketSendMode.ReliableImmediate
				       && !response.ProtocolAccepted && server.KickCount == 1
					? UnitTestResult.Pass("Legacy request received reliable reason before explicit ACK disconnect")
					: UnitTestResult.Fail("Missing metadata bypassed the reliable rejection barrier");
			}
			finally
			{
				ProtocolRejectionBarrier.Reset();
				NetworkConfig.TransportPacketSender = originalSender;
				NetworkConfig.TransportServer = originalServer;
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
				MultiplayerSession.HostUserID = originalHostId;
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (var pair in original)
					MultiplayerSession.ConnectedPlayers.Add(pair.Key, pair.Value);
			}
		}

		[UnitTest(
			name: "Unknown transport reliable request fails before metadata admission",
			category: "Networking")]
		public static UnitTestResult UnknownTransportRequestFailsBeforeMetadataAdmission()
		{
			TransportPacketSender originalSender = NetworkConfig.TransportPacketSender;
			TransportServer originalServer = NetworkConfig.TransportServer;
			bool originalHost = MultiplayerSession.IsTransportHost;
			bool originalSession = MultiplayerSession.InSession;
			ulong originalHostId = MultiplayerSession.HostUserID;
			var original = new System.Collections.Generic.Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			var sender = new RecordingSender();
			var server = new RecordingServer();
			try
			{
				ProtocolRejectionBarrier.Reset();
				NetworkConfig.TransportPacketSender = sender;
				NetworkConfig.TransportServer = server;
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.InSession = true;
				MultiplayerSession.HostUserID = 1;
				MultiplayerSession.ConnectedPlayers.Clear();
				var player = new MultiplayerPlayer(42)
				{
					ProtocolVerified = false,
				};
				player.BeginConnection(new object());
				MultiplayerSession.ConnectedPlayers.Add(42, player);

				bool rejectedBeforeAdmission = !PacketHandler.TryHandleIncoming(
					LegacyRequestBytes(42),
					new DispatchContext(
						senderId: 42,
						senderIsHost: false,
						connectionGeneration: player.ConnectionGeneration));
				bool staleAckRejected = !PacketHandler.TryHandleIncoming(
					PacketSender.SerializePacketForSending(
						ProtocolRejectedAckPacket.Create(ProtocolCompatibility.CurrentProtocolVersion)),
					DispatchContext.FromRiptide(
						senderId: 42,
						senderIsHost: false,
						connectionGeneration: player.ConnectionGeneration,
						sessionEpoch: 0));
				bool noAdmissionMutation = sender.Packets.Count == 0
					&& sender.SendModes.Count == 0
					&& server.KickCount == 0
					&& !player.ProtocolVerified;
				return rejectedBeforeAdmission
				       && staleAckRejected
				       && noAdmissionMutation
					? UnitTestResult.Pass(
						"Unknown transport request is rejected before metadata, rejection response, or ACK state")
					: UnitTestResult.Fail(
						"Unknown transport request reached metadata admission or created a reliable rejection barrier");
			}
			finally
			{
				ProtocolRejectionBarrier.Reset();
				NetworkConfig.TransportPacketSender = originalSender;
				NetworkConfig.TransportServer = originalServer;
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
				MultiplayerSession.HostUserID = originalHostId;
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (var pair in original)
					MultiplayerSession.ConnectedPlayers.Add(pair.Key, pair.Value);
			}
		}

		private static byte[] LegacyRequestBytes(ulong clientId)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			writer.Write(PacketRegistry.GetPacketId(new GameStateRequestPacket()));
			writer.Write(clientId);
			writer.Write(0UL);
			writer.Write((byte)0);
			writer.Write(0);
			writer.Write(0);
			writer.Write(0);
			return stream.ToArray();
		}

		[UnitTest(name: "Save transfer: metadata bounds are enforced", category: "Networking")]
		public static UnitTestResult SaveTransferBoundsAreEnforced()
		{
			try
			{
				SaveFileChunkPacket.ValidateMetadata(
					0, SaveFileChunkPacket.MaxChunkBytes,
					SaveFileChunkPacket.MaxChunkBytes, SaveFileChunkPacket.MaxChunkBytes);
			}
			catch (Exception e)
			{
				return UnitTestResult.Fail("Valid save chunk was rejected: " + e.Message);
			}

			if (!InvalidSaveMetadata((-1, SaveFileChunkPacket.MaxChunkBytes,
				    SaveFileChunkPacket.MaxChunkBytes, SaveFileChunkPacket.MaxChunkBytes))
			    || !InvalidSaveMetadata((0, SaveFileChunkPacket.MaxSaveBytes + 1,
				    SaveFileChunkPacket.MaxChunkBytes, SaveFileChunkPacket.MaxChunkBytes))
			    || !InvalidSaveMetadata((0, 1024, SaveFileChunkPacket.MaxChunkBytes + 1, 512))
			    || !InvalidSaveMetadata((0, SaveFileChunkPacket.MaxChunkBytes, 1024, 1024))
			    || !InvalidSaveMetadata((SaveFileChunkPacket.MaxChunkBytes - 100,
				    SaveFileChunkPacket.MaxChunkBytes, SaveFileChunkPacket.MaxChunkBytes, 200)))
				return UnitTestResult.Fail("Invalid save metadata was accepted");
			return UnitTestResult.Pass("Save size, chunk size, offset, and copy bounds are enforced");
		}

		[UnitTest(name: "Save transfer: hash binds identity and payload", category: "Networking")]
		public static UnitTestResult SaveTransferHashBindsMetadata()
		{
			byte[] payload = { 1, 2, 3, 4 };
			byte[] baseline = SecureTransferPacket.ComputePayloadHash(3, "transfer-a", payload);
			if (baseline.Length != 32)
				return UnitTestResult.Fail("SHA-256 output length is not 32 bytes");
			if (Equal(baseline, SecureTransferPacket.ComputePayloadHash(4, "transfer-a", payload))
			    || Equal(baseline, SecureTransferPacket.ComputePayloadHash(3, "transfer-b", payload))
			    || Equal(baseline, SecureTransferPacket.ComputePayloadHash(
				    3, "transfer-a", new byte[] { 1, 2, 3, 5 })))
				return UnitTestResult.Fail("Transfer hash did not bind every identity and payload field");
			return UnitTestResult.Pass("SHA-256 binds sequence, transfer identity, and payload");
		}

		[UnitTest(name: "Mod fingerprint: fields are unambiguous", category: "Networking")]
		public static UnitTestResult ModFingerprintFieldsAreUnambiguous()
		{
			string left = ProtocolCompatibility.ComposeModFingerprint(
				0, "a", "bc", string.Empty, "1", "content", "config");
			string right = ProtocolCompatibility.ComposeModFingerprint(
				0, "ab", "c", string.Empty, "1", "content", "config");
			return string.Equals(left, right, StringComparison.Ordinal)
				? UnitTestResult.Fail("Length-shifted mod metadata collided")
				: UnitTestResult.Pass("Length-prefixed mod metadata is unambiguous");
		}

		[UnitTest(name: "Client relay: HostBroadcast owns one fanout", category: "Networking")]
		public static UnitTestResult HostBroadcastOwnsSingleFanout()
		{
			int dispatchCount = 0;
			int fanoutCount = 0;
			bool verified = false;
			var directClient = new DispatchContext(101, false);
			bool dispatched = HostBroadcastPacket.DispatchVerifiedRelayAndFanOut(
				new PingPacket { PlayerID = 101 }, directClient,
				new HostBroadcastPacket.RelayDispatchActions(
					(_, context) => { dispatchCount++; verified = context.IsVerifiedHostBroadcast; return true; },
					(_, _) => fanoutCount++));
			if (!dispatched || dispatchCount != 1 || fanoutCount != 1 || !verified)
				return UnitTestResult.Fail("Accepted relay did not dispatch and fan out exactly once");
			fanoutCount = 0;
			bool rejected = HostBroadcastPacket.DispatchVerifiedRelayAndFanOut(
				new PingPacket { PlayerID = 101 }, directClient,
				new HostBroadcastPacket.RelayDispatchActions(
					(_, _) => false, (_, _) => fanoutCount++));
			return !rejected && fanoutCount == 0
				? UnitTestResult.Pass("HostBroadcast owns one verified relay fanout")
				: UnitTestResult.Fail("Rejected nested dispatch was fanned out");
		}

		private static bool InvalidSaveMetadata(
			(int Offset, int Total, int Chunk, int Length) metadata)
		{
			try
			{
				SaveFileChunkPacket.ValidateMetadata(
					metadata.Offset, metadata.Total, metadata.Chunk, metadata.Length);
				return false;
			}
			catch (InvalidDataException)
			{
				return true;
			}
		}

		private static bool Equal(byte[] left, byte[] right)
		{
			if (left.Length != right.Length)
				return false;
			for (int i = 0; i < left.Length; i++)
				if (left[i] != right[i])
					return false;
			return true;
		}
	}
}
