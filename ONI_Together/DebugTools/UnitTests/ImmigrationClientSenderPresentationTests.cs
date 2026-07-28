using System;
using System.IO;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Networking.Transport.Lan;

namespace ONI_Together.DebugTools.UnitTests;

public static class ImmigrationClientSenderPresentationTests
{
	[UnitTest(name: "Immigration: client sender survives deterministic scheduling, wire, and presentation", category: "Networking")]
	public static UnitTestResult ClientSenderSurvivesSchedulingWireAndPresentation()
	{
		SessionState original = SessionState.Capture();
		try
		{
			SetRiptideId(typeof(RiptideClient), 17);
			SetRiptideId(typeof(RiptideServer), 1);
			MultiplayerSession.InSession = true;
			MultiplayerSession.SetTransportHost(false);
			ulong clientId = NetworkConfig.GetLocalID();

			DeterministicCommand command = ScheduleClientImmigrationCommand(clientId);
			DispatchContext context = PacketHandler.CreateDeterministicCommandContext(
				command.SenderId, requesterIsHost: false, connectionGeneration: 19);
			bool clientIssuedBySelf = IsCurrentSenderSelf(command.SenderId);

			MultiplayerSession.SetTransportHost(true);
			MultiplayerSession.HostUserID = NetworkConfig.GetLocalID();
			bool hostTreatsClientAsRemote = !IsCurrentSenderSelf(command.SenderId);

			MultiplayerSession.SetTransportHost(false);
			bool otherPeerTreatsRemoteAsRemote = !IsCurrentSenderSelf(clientId + 1);
			bool preserved = command.SenderId == clientId
				&& context.SenderId == clientId
				&& !context.SenderIsHost
				&& context.IsVerifiedHostBroadcast;

			return preserved && clientIssuedBySelf && hostTreatsClientAsRemote
				&& otherPeerTreatsRemoteAsRemote
				? UnitTestResult.Pass("Client immigration sender stays bound through deterministic command presentation")
				: UnitTestResult.Fail(
					$"sender={command.SenderId}, context={context.SenderId}, clientSelf={clientIssuedBySelf}, " +
					$"hostRemote={hostTreatsClientAsRemote}, otherRemote={otherPeerTreatsRemoteAsRemote}");
		}
		finally
		{
			original.Restore();
		}
	}

	private static DeterministicCommand ScheduleClientImmigrationCommand(ulong clientId)
	{
		PacketRegistry.RegisterDefaults();
		int packetId = PacketRegistry.GetPacketId(new ImmigrantSelectionPacket());
		var timeline = new DeterministicCommandTimeline();
		DeterministicCommand scheduled = timeline.ScheduleHost(
			clientId, packetId, Array.Empty<byte>());
		return RoundTrip(scheduled);
	}

	private static DeterministicCommand RoundTrip(DeterministicCommand command)
	{
		using var stream = new MemoryStream();
		using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
			new DeterministicCommandPacket(command).Serialize(writer);
		stream.Position = 0;
		var copy = new DeterministicCommandPacket();
		using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true))
			copy.Deserialize(reader);
		return copy.ToCommand();
	}

	private static bool IsCurrentSenderSelf(ulong senderId)
	{
		using var scope = DeterministicCommandContext.Enter(senderId);
		return DeterministicCommandContext.SenderId == senderId
			&& DeterministicCommandContext.IssuedBySelf;
	}

	private readonly struct SessionState
	{
		private readonly bool _inSession;
		private readonly bool _isHost;
		private readonly ulong _hostId;
		private readonly ulong _clientId;
		private readonly ulong _serverId;

		private SessionState(
			bool inSession,
			bool isHost,
			ulong hostId,
			ulong clientId,
			ulong serverId)
		{
			_inSession = inSession;
			_isHost = isHost;
			_hostId = hostId;
			_clientId = clientId;
			_serverId = serverId;
		}

		internal static SessionState Capture() => new(
			MultiplayerSession.InSession,
			MultiplayerSession.IsTransportHost,
			MultiplayerSession.HostUserID,
			RiptideId(typeof(RiptideClient)),
			RiptideId(typeof(RiptideServer)));

		internal void Restore()
		{
			MultiplayerSession.HostUserID = _hostId;
			MultiplayerSession.SetTransportHost(_isHost);
			MultiplayerSession.InSession = _inSession;
			SetRiptideId(typeof(RiptideClient), _clientId);
			SetRiptideId(typeof(RiptideServer), _serverId);
		}
	}

	private static ulong RiptideId(Type transportType) => (ulong)RiptideIdProperty(transportType)
		.GetValue(null);

	private static void SetRiptideId(Type transportType, ulong value) => RiptideIdProperty(transportType)
		.SetValue(null, value);

	private static PropertyInfo RiptideIdProperty(Type transportType) => transportType.GetProperty(
		"CLIENT_ID", BindingFlags.Public | BindingFlags.Static)
		?? throw new InvalidOperationException($"Missing CLIENT_ID property on {transportType.Name}");
}
