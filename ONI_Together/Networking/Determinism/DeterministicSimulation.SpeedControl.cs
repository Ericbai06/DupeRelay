using System;
using System.Collections.Generic;
using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Networking.Packets.World;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Determinism
{
	internal static partial class DeterministicSimulation
	{
		internal static bool ScheduleHostCommand(IPacket packet)
		{
			if (_desynced || !Active || !MultiplayerSession.IsTransportHost || !IsGameplayCommand(packet)
			    || !MultiplayerSession.HostUserID.IsValid())
				return false;
			if (_pauseCommandPending
			    || IsGameplayPaused
			    && packet is not SpeedChangePacket
			    {
				    Speed: not SpeedChangePacket.SpeedState.Paused
			    })
				return false;
			return ScheduleCommand(
				packet,
				MultiplayerSession.HostUserID,
				IsPausedResumeControl(packet));
		}

		private static bool ScheduleCommand(
			IPacket packet,
			ulong senderId,
			bool controlOnly)
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				packet.Serialize(writer);
			bool schedulesPause = packet is SpeedChangePacket
			{
				Speed: SpeedChangePacket.SpeedState.Paused
			};
			if (schedulesPause && _pauseCommandPending)
				return false;
			DeterministicCommand command = Timeline.ScheduleHost(
				senderId,
				PacketRegistry.GetPacketId(packet),
				stream.ToArray(),
				delayTicks: schedulesPause
					? Timeline.DelayThroughPendingGameplay()
					: null,
				controlOnly: controlOnly);
			if (schedulesPause)
				_pauseCommandPending = true;
			PacketSender.SendToAllClients(
				new DeterministicCommandPacket(command),
				PacketSendMode.ReliableImmediate);
			return true;
		}

		private static void DispatchCommand(DeterministicCommand command)
		{
			IPacket packet = PacketRegistry.Create(command.PacketId);
			using var stream = new MemoryStream(command.Payload);
			using var reader = new BinaryReader(stream);
			packet.Deserialize(reader);
			if (reader.BaseStream.Position != reader.BaseStream.Length)
				throw new InvalidDataException("Deterministic command contains trailing bytes");
			MultiplayerPlayer player = MultiplayerSession.GetPlayer(command.SenderId);
			long generation = player?.ConnectionGeneration ?? 0;
			DispatchContext context = PacketHandler.CreateDeterministicCommandContext(
				command.SenderId,
				command.SenderId == MultiplayerSession.HostUserID,
				generation);
			using var commandScope = DeterministicCommandContext.Enter(command.SenderId);
			if (!PacketHandler.DispatchNested(packet, context))
				throw new InvalidOperationException(
					$"Deterministic command {command.Sequence} was rejected by {packet.GetType().Name}");
		}

		internal static void SetSpeedState(SpeedChangePacket.SpeedState speed)
		{
			_speedState = speed;
			if (speed == SpeedChangePacket.SpeedState.Paused)
				_pauseCommandPending = false;
		}

		internal static void MarkBarrierPauseAwaitingTickCompletion()
			=> _barrierPauseAwaitingTickCompletion = true;

		internal static bool ProcessControlCommands()
		{
			if (!Active || !IsGameplayPaused
			    || !Timeline.HasControlCommandsAtCurrentTick())
				return false;
			foreach (DeterministicCommand command
			         in Timeline.TakeControlCommandsAtCurrentTick())
				DispatchCommand(command);
			return true;
		}

		private static bool IsValidCommandAdmission(DeterministicCommand command)
		{
			if (command.Payload == null)
				return false;
			IPacket packet;
			try
			{
				packet = PacketRegistry.Create(command.PacketId);
			}
			catch (InvalidOperationException)
			{
				return false;
			}
			if (packet is not SpeedChangePacket speed)
				return !command.ControlOnly;
			try
			{
				using var stream = new MemoryStream(command.Payload);
				using var reader = new BinaryReader(stream);
				speed.Deserialize(reader);
				if (reader.BaseStream.Position != reader.BaseStream.Length)
					return false;
			}
			catch (InvalidDataException)
			{
				return false;
			}
			catch (IOException)
			{
				return false;
			}
			return speed.IsValidDeterministicAdmission(
				command.ControlOnly,
				IsGameplayPaused,
				SpeedChangePacket.IsDeterministicBarrierPaused);
		}

		private static bool IsPausedResumeControl(IPacket packet)
			=> IsGameplayPaused
			   && packet is SpeedChangePacket
			   {
				   Speed: not SpeedChangePacket.SpeedState.Paused
			   };

		private static bool HasPendingPauseCommand(
			IReadOnlyList<DeterministicCommand> commands)
		{
			foreach (DeterministicCommand command in commands)
				if (IsPauseCommand(command))
					return true;
			return false;
		}

		private static bool IsPauseCommand(DeterministicCommand command)
		{
			if (PacketRegistry.Create(command.PacketId)
			    is not SpeedChangePacket speed)
				return false;
			using var stream = new MemoryStream(command.Payload);
			using var reader = new BinaryReader(stream);
			speed.Deserialize(reader);
			return reader.BaseStream.Position == reader.BaseStream.Length
			       && speed.Speed == SpeedChangePacket.SpeedState.Paused;
		}
	}
}
