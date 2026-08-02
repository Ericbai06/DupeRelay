using System.Collections.Generic;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Transport;
using ONI_Together.Networking.Transport.Lan;
using Riptide.Transports.Udp;

namespace ONI_Together.DebugTools.UnitTests;

public static class RiptideSessionEpochTests
{
	[UnitTest(name: "LAN client: stale host session is rejected", category: "Networking")]
	public static UnitTestResult StaleHostSessionIsRejected()
	{
		const ulong hostId = 1;
		ulong previousHostId = MultiplayerSession.HostUserID;
		bool previousIsHost = MultiplayerSession.IsTransportHost;
		var previousPlayers = new Dictionary<ulong, MultiplayerPlayer>(MultiplayerSession.ConnectedPlayers);

		try
		{
			MultiplayerSession.HostUserID = hostId;
			MultiplayerSession.SetTransportHost(false);
			MultiplayerSession.ConnectedPlayers.Clear();
			var host = new MultiplayerPlayer(hostId);
			long generation = host.BeginConnection(new object());
			MultiplayerSession.ConnectedPlayers.Add(hostId, host);
			PacketHandler.SetClientSessionEpoch(7);
			var packet = new DedicatedServerMessagePacket();

			if (!PacketHandler.CanDispatchPacket(
					    packet,
					    DispatchContext.FromRiptide(
						    senderId: hostId,
						    senderIsHost: true,
						    connectionGeneration: generation,
						    sessionEpoch: 7),
					    localIsHost: false))
				return UnitTestResult.Fail("Current host generation and session epoch were rejected");

			var replacement = new MultiplayerPlayer(hostId);
			long replacementGeneration = replacement.BeginConnection(new object());
			MultiplayerSession.ConnectedPlayers[hostId] = replacement;
			if (replacementGeneration <= generation)
				return UnitTestResult.Fail(
					"LAN replacement host reused the prior process connection epoch");
			if (PacketHandler.CanDispatchPacket(
					    packet,
					    DispatchContext.FromRiptide(
						    senderId: hostId,
						    senderIsHost: true,
						    connectionGeneration: generation,
						    sessionEpoch: 7),
					    localIsHost: false))
				return UnitTestResult.Fail("Stale host connection generation was accepted by the client");
			if (!PacketHandler.CanDispatchPacket(
					    packet,
					    DispatchContext.FromRiptide(
						    senderId: hostId,
						    senderIsHost: true,
						    connectionGeneration: replacementGeneration,
						    sessionEpoch: 7),
					    localIsHost: false))
				return UnitTestResult.Fail(
					"Replacement host connection generation was rejected by the client");
			if (PacketHandler.CanDispatchPacket(
					    packet,
					    DispatchContext.FromRiptide(
						    senderId: hostId,
						    senderIsHost: true,
						    connectionGeneration: replacementGeneration,
						    sessionEpoch: 6),
					    localIsHost: false))
				return UnitTestResult.Fail("Stale LAN session epoch was accepted by the client");
			PacketHandler.SetClientSessionEpoch(0);
			if (PacketHandler.IsCurrentDispatchContext(
					    DispatchContext.FromRiptide(
						    senderId: hostId,
						    senderIsHost: true,
						    connectionGeneration: replacementGeneration,
						    sessionEpoch: 7)))
				return UnitTestResult.Fail("Ended LAN session remained current during reconnect teardown");

			return UnitTestResult.Pass(
				"Client host authority rejects the exact old connection after process-monotonic replacement");
		}
		finally
		{
			PacketHandler.SetClientSessionEpoch(0);
			MultiplayerSession.ConnectedPlayers.Clear();
			foreach (var pair in previousPlayers)
				MultiplayerSession.ConnectedPlayers.Add(pair.Key, pair.Value);
			MultiplayerSession.HostUserID = previousHostId;
			MultiplayerSession.SetTransportHost(previousIsHost);
		}
	}

	[UnitTest(name: "LAN server: connection epochs are process-monotonic", category: "Networking")]
	public static UnitTestResult ConnectionEpochsAreMonotonic()
	{
		long issuedBefore = TransportConnectionEpochAllocator.LastIssued;
		object firstConnection = new();
		var firstPlayer = new MultiplayerPlayer(41);
		long first = firstPlayer.BeginConnection(firstConnection);
		long repeated = firstPlayer.BeginConnection(firstConnection);
		var replacementPlayer = new MultiplayerPlayer(42);
		long replacement = replacementPlayer.BeginConnection(new object());

		if (first <= issuedBefore || replacement <= first)
			return UnitTestResult.Fail(
				"Transport connection allocator did not issue strictly newer epochs across player replacement");
		if (repeated != first)
			return UnitTestResult.Fail(
				"Re-entering the same live connection consumed a new transport epoch");

		return UnitTestResult.Pass(
			"One process allocator issues strictly newer wire epochs while retaining the live connection identity");
	}

	[UnitTest(name: "LAN client: new epoch clears peer membership", category: "Networking")]
	public static UnitTestResult NewEpochClearsPeerMembership()
	{
		var client = new RiptideClient();
		client.AddClientToList(2);
		client.AddClientToList(3);
		client.ResetClientMembership();

		return client.ClientList.Count == 0
			? UnitTestResult.Pass("New LAN connection epoch starts without stale peers")
			: UnitTestResult.Fail("New LAN connection epoch retained stale peer IDs");
	}

	[UnitTest(name: "LAN server reserves bounded half-open handshake capacity", category: "Networking")]
	public static UnitTestResult ServerReservesBoundedHandshakeCapacity()
	{
		int transportCapacity = RiptideServer.ServerCapacityWithHandshakeHeadroom(
			4,
			RiptideServer.PendingHandshakeAllowance);
		if (transportCapacity != 9)
			return UnitTestResult.Fail(
				$"Expected transport capacity 9 for a four-player lobby, got {transportCapacity}");
		if (!RiptideServer.CanAdmitEstablishedClient(3, 4))
			return UnitTestResult.Fail("Server rejected the final admitted lobby member");
		if (RiptideServer.CanAdmitEstablishedClient(4, 4))
			return UnitTestResult.Fail("Handshake headroom increased the admitted lobby size");
		if (RiptideServer.ServerCapacityWithHandshakeHeadroom(ushort.MaxValue, 5)
		    != ushort.MaxValue)
			return UnitTestResult.Fail("Transport capacity was not bounded to Riptide's ushort limit");

		return UnitTestResult.Pass(
			"Half-open handshakes have bounded transport headroom without expanding the lobby");
	}

	[UnitTest(name: "LAN peers use native IPv4 sockets for IPv4 endpoints", category: "Networking")]
	public static UnitTestResult LanPeersUseNativeIpv4Sockets()
	{
		if (RiptideClient.SocketModeForEndpoint("100.90.102.77") != SocketMode.IPv4Only)
			return UnitTestResult.Fail("IPv4 LAN endpoint retained a dual-stack UDP socket");
		if (RiptideClient.SocketModeForEndpoint("localhost") != SocketMode.Both)
			return UnitTestResult.Fail("Hostname endpoint lost dual-stack address resolution");
		Riptide.Server server =
			RiptideServer.CreateServerForEndpoint("100.90.102.77", "IPv4ServerTest");
		var transport = typeof(Riptide.Server)
			.GetField(
				"transport",
				System.Reflection.BindingFlags.Instance
				| System.Reflection.BindingFlags.NonPublic)
			?.GetValue(server);
		var mode = typeof(Riptide.Transports.Udp.UdpPeer)
			.GetField(
				"mode",
				System.Reflection.BindingFlags.Instance
				| System.Reflection.BindingFlags.NonPublic)
			?.GetValue(transport);
		if (transport is not UdpServer || mode is not SocketMode.IPv4Only)
			return UnitTestResult.Fail(
				"IPv4 LAN server retained Riptide's dual-stack UDP transport");

		return UnitTestResult.Pass(
			"IPv4 LAN clients and servers avoid macOS dual-stack UDP routing failures");
	}

	[UnitTest(
		name: "LAN pending handshake retries Welcome after first-packet loss",
		category: "Networking")]
	public static UnitTestResult PendingHandshakeRetriesWelcome()
	{
		if (!RiptideServer.PendingWelcomeRetryApiAvailable)
			return UnitTestResult.Fail(
				"Exact Riptide Connection.SendWelcome API is unavailable");
		if (!RiptideServer.ShouldSendPendingWelcome(
			    isPending: true,
			    isConnected: false,
			    isNotConnected: false,
			    remaining: 1,
			    now: 1f,
			    nextAt: 0.5f))
			return UnitTestResult.Fail("Eligible pending Welcome was not retried");
		if (RiptideServer.ShouldSendPendingWelcome(
			    true, true, false, 1, 1f, 0.5f)
		    || RiptideServer.ShouldSendPendingWelcome(
			    true, false, true, 1, 1f, 0.5f)
		    || RiptideServer.ShouldSendPendingWelcome(
			    true, false, false, 0, 1f, 0.5f)
		    || RiptideServer.ShouldSendPendingWelcome(
			    true, false, false, 1, 0.25f, 0.5f))
			return UnitTestResult.Fail(
				"Welcome retry escaped connection-state, budget, or cadence bounds");

		return UnitTestResult.Pass(
			"Pending Riptide handshakes use the exact Welcome API with bounded spaced retries");
	}
}
