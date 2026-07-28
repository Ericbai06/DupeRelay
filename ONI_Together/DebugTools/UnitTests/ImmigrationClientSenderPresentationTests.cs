using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.States;
using ONI_Together.Networking.Transport.Lan;
using ONI_Together.Networking.Transport;
using Shared.Interfaces.Networking;

namespace ONI_Together.DebugTools.UnitTests;

public static class ImmigrationClientSenderPresentationTests
{
	[UnitTest(name: "Immigration: client sender survives deterministic scheduling, wire, and presentation", category: "Networking")]
	public static UnitTestResult ClientSenderSurvivesSchedulingWireAndPresentation()
	{
		SessionState original = SessionState.Capture();
		var originalPlayers = new Dictionary<ulong, MultiplayerPlayer>(
			MultiplayerSession.ConnectedPlayers);
		TransportPacketSender originalSender = NetworkConfig.TransportPacketSender;
		SimulationState originalSimulation = SimulationState.Capture();
		try
		{
			var sender = new RecordingSender();
			SetRiptideId(typeof(RiptideClient), 17);
			SetRiptideId(typeof(RiptideServer), 1);
			NetworkConfig.TransportPacketSender = sender;
			MultiplayerSession.InSession = true;
			MultiplayerSession.SetTransportHost(true);
			MultiplayerSession.HostUserID = 1;
			MultiplayerSession.ConnectedPlayers.Clear();
			var client = new MultiplayerPlayer(17);
			long generation = client.BeginConnection(new object());
			client.ProtocolVerified = true;
			client.readyState = ClientReadyState.Ready;
			MultiplayerSession.ConnectedPlayers.Add(17, client);
			PacketRegistry.TryRegister(typeof(SenderIdentityProbePacket));
			PacketHandler.BypassReadyGateForTests = true;
			SimulationState.PrepareForIngress();
			SenderIdentityProbePacket.Reset();

			bool accepted = PacketHandler.TryHandleIncoming(
				PacketSender.SerializePacketForSending(new SenderIdentityProbePacket()),
				new DispatchContext(17, senderIsHost: false, generation));
			DeterministicCommand command = SimulationState.SinglePendingCommand();
			SimulationState.Dispatch(command);
			bool preserved = accepted && sender.Packets.Count == 1
				&& command.SenderId == 17
				&& SenderIdentityProbePacket.SenderId == 17
				&& !SenderIdentityProbePacket.SenderIsHost
				&& SenderIdentityProbePacket.IsDeterministicCommand
				&& SenderIdentityProbePacket.CommandSenderId == 17
				&& !SenderIdentityProbePacket.IssuedBySelf;
			return preserved
				? UnitTestResult.Pass(
					"Client ingress preserves sender through host scheduling and deterministic dispatch")
				: UnitTestResult.Fail("Client sender identity drifted between ingress, schedule, and dispatch");
		}
		finally
		{
			PacketHandler.BypassReadyGateForTests = false;
			SimulationState.Restore(originalSimulation);
			NetworkConfig.TransportPacketSender = originalSender;
			MultiplayerSession.ConnectedPlayers.Clear();
			foreach (KeyValuePair<ulong, MultiplayerPlayer> pair in originalPlayers)
				MultiplayerSession.ConnectedPlayers.Add(pair.Key, pair.Value);
			original.Restore();
		}
	}

	private sealed class RecordingSender : TransportPacketSender
	{
		internal readonly List<IPacket> Packets = new();

		public override bool SendPacket(
			object connection,
			SerializedPacket packet,
			PacketSendMode sendMode = PacketSendMode.ReliableImmediate)
		{
			Packets.Add(packet.Packet);
			return true;
		}
	}

	public sealed class SenderIdentityProbePacket : IPacket, IDeterministicGameCommand
	{
		internal static ulong SenderId;
		internal static bool SenderIsHost;
		internal static bool IsDeterministicCommand;
		internal static ulong CommandSenderId;
		internal static bool IssuedBySelf;

		public void Serialize(BinaryWriter writer) { }
		public void Deserialize(BinaryReader reader) { }

		public void OnDispatched()
		{
			DispatchContext context = PacketHandler.CurrentContext;
			SenderId = context.SenderId;
			SenderIsHost = context.SenderIsHost;
			IsDeterministicCommand = context.IsDeterministicCommand;
			CommandSenderId = DeterministicCommandContext.SenderId;
			IssuedBySelf = DeterministicCommandContext.IssuedBySelf;
		}

		internal static void Reset()
		{
			SenderId = 0;
			SenderIsHost = false;
			IsDeterministicCommand = false;
			CommandSenderId = 0;
			IssuedBySelf = true;
		}
	}

	private readonly struct SimulationState
	{
		private readonly object _random;
		private readonly bool _simulating;
		private readonly long _tick;
		private readonly ulong _executedSequence;
		private readonly IReadOnlyList<DeterministicCommand> _pending;

		private SimulationState(
			object random,
			bool simulating,
			long tick,
			ulong executedSequence,
			IReadOnlyList<DeterministicCommand> pending)
		{
			_random = random;
			_simulating = simulating;
			_tick = tick;
			_executedSequence = executedSequence;
			_pending = pending;
		}

		internal static SimulationState Capture()
		{
			DeterministicCommandTimeline timeline = Timeline();
			return new SimulationState(
				AccessTools.Field(typeof(DeterministicSimulation), "_random").GetValue(null),
				(bool)AccessTools.Field(typeof(DeterministicSimulation), "_simulating").GetValue(null),
				timeline.CurrentTick,
				timeline.LastExecutedSequence,
				timeline.CapturePending());
		}

		internal static void PrepareForIngress()
		{
			AccessTools.Field(typeof(DeterministicSimulation), "_random")
				.SetValue(null, new DeterministicRandom(1));
			AccessTools.Field(typeof(DeterministicSimulation), "_simulating")
				.SetValue(null, false);
			Timeline().Restore(0, 0);
		}

		internal static DeterministicCommand SinglePendingCommand()
		{
			IReadOnlyList<DeterministicCommand> pending = Timeline().CapturePending();
			return pending.Count == 1
				? pending[0]
				: throw new InvalidOperationException($"Expected one command, got {pending.Count}");
		}

		internal static void Dispatch(DeterministicCommand command)
		{
			AccessTools.Field(typeof(DeterministicSimulation), "_simulating")
				.SetValue(null, true);
			AccessTools.Method(typeof(DeterministicSimulation), "DispatchCommand")
				.Invoke(null, new object[] { command });
		}

		internal static void Restore(SimulationState state)
		{
			AccessTools.Field(typeof(DeterministicSimulation), "_random")
				.SetValue(null, state._random);
			AccessTools.Field(typeof(DeterministicSimulation), "_simulating")
				.SetValue(null, state._simulating);
			Timeline().Restore(state._tick, state._executedSequence, state._pending);
		}

		private static DeterministicCommandTimeline Timeline()
			=> (DeterministicCommandTimeline)AccessTools.Field(
				typeof(DeterministicSimulation), "Timeline").GetValue(null);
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
