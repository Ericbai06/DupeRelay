using System;
using System.Collections.Generic;
using ONI_Together.Networking.Packets.Core;

namespace ONI_Together.Networking.Determinism
{
	internal sealed class DeterministicCommandTimeline
	{
		private readonly SortedDictionary<long, List<DeterministicCommand>> _commands = new();
		private readonly SortedDictionary<long, List<DeterministicCommand>> _controlCommands = new();
		private readonly int _inputDelayTicks;

		internal long CurrentTick { get; private set; }
		internal long ConfirmedTick { get; private set; }
		internal ulong LastSequence { get; private set; }
		internal ulong LastExecutedSequence { get; private set; }

		internal DeterministicCommandTimeline(int inputDelayTicks = 2)
		{
			if (inputDelayTicks <= 0)
				throw new ArgumentOutOfRangeException(nameof(inputDelayTicks));
			_inputDelayTicks = inputDelayTicks;
		}

		internal DeterministicCommand ScheduleHost(
			ulong senderId,
			int packetId,
			byte[] payload,
			int? delayTicks = null,
			bool controlOnly = false)
		{
			if (LastSequence == ulong.MaxValue)
				throw new InvalidOperationException("Deterministic command sequence exhausted");
			var command = new DeterministicCommand(
				controlOnly
					? CurrentTick
					: checked(CurrentTick + (delayTicks ?? _inputDelayTicks)),
				LastSequence + 1,
				senderId,
				packetId,
				payload,
				controlOnly);
			CommandAdmissionResult result = TryEnqueue(command);
			if (result != CommandAdmissionResult.Accepted)
				throw new InvalidOperationException($"Host command admission failed: {result}");
			return command;
		}

		internal CommandAdmissionResult TryEnqueue(DeterministicCommand command)
		{
			if (command.Tick < 0 || command.Sequence == 0 || command.SenderId == 0
			    || command.Payload == null
			    || command.Payload.Length > DeterministicCommandPacket.MaxPayloadBytes)
				return CommandAdmissionResult.Invalid;
			if (command.ControlOnly
				    ? command.Tick < CurrentTick
				    : command.Tick <= CurrentTick)
				return CommandAdmissionResult.LateTick;
			if (command.Sequence <= LastSequence)
				return CommandAdmissionResult.Duplicate;
			if (command.Sequence != LastSequence + 1)
				return CommandAdmissionResult.SequenceGap;

			SortedDictionary<long, List<DeterministicCommand>> target =
				command.ControlOnly ? _controlCommands : _commands;
			if (!target.TryGetValue(command.Tick, out List<DeterministicCommand> bucket))
			{
				bucket = new List<DeterministicCommand>();
				target.Add(command.Tick, bucket);
			}
			bucket.Add(command);
			LastSequence = command.Sequence;
			return CommandAdmissionResult.Accepted;
		}

		internal bool ConfirmThrough(long tick)
		{
			if (tick < CurrentTick || tick < ConfirmedTick)
				return false;
			ConfirmedTick = tick;
			return true;
		}

		internal IReadOnlyList<DeterministicCommand> AdvanceOneTick()
		{
			if (CurrentTick >= ConfirmedTick)
				return Array.Empty<DeterministicCommand>();
			CurrentTick++;
			if (!_commands.TryGetValue(CurrentTick, out List<DeterministicCommand> commands))
				return Array.Empty<DeterministicCommand>();
			_commands.Remove(CurrentTick);
			foreach (DeterministicCommand command in commands)
				LastExecutedSequence = Math.Max(
					LastExecutedSequence, command.Sequence);
			return commands;
		}

		internal bool HasControlCommandsAtCurrentTick()
			=> _controlCommands.ContainsKey(CurrentTick);

		internal int DelayThroughPendingGameplay()
		{
			long targetTick = checked(CurrentTick + _inputDelayTicks);
			foreach (long pendingTick in _commands.Keys)
				targetTick = Math.Max(targetTick, pendingTick);
			return checked((int)(targetTick - CurrentTick));
		}

		internal IReadOnlyList<DeterministicCommand> TakeControlCommandsAtCurrentTick()
		{
			if (!_controlCommands.TryGetValue(
				    CurrentTick, out List<DeterministicCommand> commands))
				return Array.Empty<DeterministicCommand>();
			_controlCommands.Remove(CurrentTick);
			foreach (DeterministicCommand command in commands)
				LastExecutedSequence = Math.Max(
					LastExecutedSequence, command.Sequence);
			return commands;
		}

		internal IReadOnlyList<DeterministicCommand> CapturePending()
		{
			var pending = new List<DeterministicCommand>();
			foreach (List<DeterministicCommand> commands in _commands.Values)
				pending.AddRange(commands);
			foreach (List<DeterministicCommand> commands in _controlCommands.Values)
				pending.AddRange(commands);
			pending.Sort(static (left, right) =>
				left.Sequence.CompareTo(right.Sequence));
			return pending;
		}

		internal void Restore(
			long tick,
			ulong executedSequence,
			IReadOnlyList<DeterministicCommand> pending = null)
		{
			if (tick < 0)
				throw new ArgumentOutOfRangeException(nameof(tick));
			_commands.Clear();
			_controlCommands.Clear();
			CurrentTick = tick;
			ConfirmedTick = tick;
			LastSequence = executedSequence;
			LastExecutedSequence = executedSequence;
			if (pending == null)
				return;
			foreach (DeterministicCommand command in pending)
			{
				CommandAdmissionResult result = TryEnqueue(command);
				if (result != CommandAdmissionResult.Accepted)
					throw new InvalidOperationException(
						$"Pending command {command.Sequence} admission failed: {result}");
			}
		}

		internal void Reset()
		{
			_commands.Clear();
			_controlCommands.Clear();
			CurrentTick = 0;
			ConfirmedTick = 0;
			LastSequence = 0;
			LastExecutedSequence = 0;
		}
	}
}
