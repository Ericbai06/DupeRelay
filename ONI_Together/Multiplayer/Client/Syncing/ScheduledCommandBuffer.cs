using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class TickExecutionWindow
    {
        public long Tick { get; }
        public long ExecutableThroughSequence { get; }
        public long LastExecutedSequence { get; }

        public TickExecutionWindow(
            long tick,
            long executableThroughSequence,
            long lastExecutedSequence)
        {
            Tick = tick;
            ExecutableThroughSequence = executableThroughSequence;
            LastExecutedSequence = lastExecutedSequence;
        }
    }

    public sealed class ScheduledCommandBuffer
    {
        private readonly object _gate = new object();
        private readonly SortedDictionary<CommandScheduleKey, ReceivedAuthorityFrame> _commands = new();
        private readonly Dictionary<long, ReceivedAuthorityFrame> _bySequence = new();
        private readonly CanonicalEpochGeneration _generation;
        private readonly int _capacity;
        private AppliedSimulationReceipt _appliedReceipt;

        public ScheduledCommandBuffer(
            CanonicalEpochGeneration canonicalGeneration,
            int capacity,
            AppliedSimulationReceipt initialAppliedReceipt)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            if (initialAppliedReceipt == null)
                throw new ArgumentNullException(nameof(initialAppliedReceipt));
            if (initialAppliedReceipt.CanonicalGeneration != canonicalGeneration)
                throw new ArgumentException(
                    "Command buffer and applied receipt generations differ.",
                    nameof(initialAppliedReceipt));
            _generation = canonicalGeneration;
            _capacity = capacity;
            _appliedReceipt = initialAppliedReceipt;
        }

        public CanonicalEpochGeneration CanonicalGeneration => _generation;

        public AppliedSimulationReceipt AppliedReceipt
        {
            get { lock (_gate) return _appliedReceipt; }
        }

        public ClientStepResult Add(ReceivedAuthorityFrame item)
        {
            if (item == null || !item.IsCommand)
                throw new ArgumentException("A decoded command frame is required.", nameof(item));
            if (item.Frame.CanonicalGeneration != _generation)
                return ClientStepResult.Of(ClientStepStatus.Ignored);

            lock (_gate)
            {
                ONIScheduledCommand command = item.Command;
                if (command.Sequence <= _appliedReceipt.LastExecutedSequence)
                    return ClientStepResult.Terminal(
                        ClientFailureCode.TickRegression,
                        "Command sequence is not beyond the applied frontier.");
                if (command.Tick <= _appliedReceipt.CompletedTick)
                    return ClientStepResult.Terminal(
                        ClientFailureCode.TickRegression,
                        "Command tick is not beyond the applied frontier.");
                CommandScheduleKey key = new CommandScheduleKey(command.Tick, command.Sequence);
                if (_bySequence.TryGetValue(command.Sequence, out ReceivedAuthorityFrame duplicate))
                    return DuplicateResult(duplicate, item);
                if (_commands.Count >= _capacity)
                    return ClientStepResult.Terminal(
                        ClientFailureCode.BufferCapacityExceeded,
                        "Scheduled command buffer capacity was exceeded.");
                _commands.Add(key, item);
                _bySequence.Add(command.Sequence, item);
                return ClientStepResult.Of(ClientStepStatus.Accepted);
            }
        }

        public ClientStepResult FreezeTick(
            TickExecutionWindow window,
            out IReadOnlyList<ReceivedAuthorityFrame> commands)
        {
            if (window == null)
                throw new ArgumentNullException(nameof(window));
            lock (_gate)
            {
                if (window.LastExecutedSequence < _appliedReceipt.LastExecutedSequence
                    || window.Tick <= _appliedReceipt.CompletedTick)
                {
                    commands = Array.Empty<ReceivedAuthorityFrame>();
                    return ClientStepResult.Terminal(
                        ClientFailureCode.TickRegression,
                        "Tick execution window regresses the applied frontier.");
                }
                ReceivedAuthorityFrame[] ordered = _commands.Values
                    .Where(item => item.Command.Sequence > window.LastExecutedSequence
                        && item.Command.Sequence <= window.ExecutableThroughSequence)
                    .OrderBy(item => item.Command.Sequence)
                    .ToArray();
                if (ordered.Any(item => item.Command.Tick != window.Tick))
                {
                    commands = Array.Empty<ReceivedAuthorityFrame>();
                    return ClientStepResult.Terminal(
                        ClientFailureCode.TickStartMismatch,
                        "Tick start frontier covers a command assigned to another tick.");
                }
                if (!SequencesAreContiguous(ordered, window.LastExecutedSequence))
                {
                    commands = Array.Empty<ReceivedAuthorityFrame>();
                    return ClientStepResult.Terminal(
                        ClientFailureCode.SequenceGap,
                        "Tick start frontier contains a command sequence gap.");
                }
                if (ordered.Length == 0
                    && window.ExecutableThroughSequence != window.LastExecutedSequence)
                {
                    commands = Array.Empty<ReceivedAuthorityFrame>();
                    return ClientStepResult.Terminal(
                        ClientFailureCode.SequenceGap,
                        "Tick start frontier references commands that were not received.");
                }
                commands = Array.AsReadOnly(ordered);
                return ClientStepResult.Of(ClientStepStatus.Ready);
            }
        }

        public ClientStepResult RemoveCompleted(AppliedSimulationReceipt receipt)
        {
            if (receipt == null)
                throw new ArgumentNullException(nameof(receipt));
            lock (_gate)
            {
                if (receipt.CanonicalGeneration != _generation
                    || receipt.CompletedTick != _appliedReceipt.CompletedTick + 1
                    || receipt.LastExecutedSequence < _appliedReceipt.LastExecutedSequence)
                {
                    return ClientStepResult.Terminal(
                        ClientFailureCode.TickRegression,
                        "Applied receipt does not extend the command buffer frontier.");
                }
                CommandScheduleKey[] completed = _commands.Keys
                    .Where(key => key.Tick == receipt.CompletedTick
                        && key.Sequence <= receipt.LastExecutedSequence)
                    .ToArray();
                foreach (CommandScheduleKey key in completed)
                {
                    _commands.Remove(key);
                    _bySequence.Remove(key.Sequence);
                }
                _appliedReceipt = receipt;
                return ClientStepResult.Of(ClientStepStatus.Applied);
            }
        }

        private static bool SequencesAreContiguous(
            IReadOnlyList<ReceivedAuthorityFrame> commands,
            long previousSequence)
        {
            for (int index = 0; index < commands.Count; index++)
            {
                if (commands[index].Command.Sequence != previousSequence + index + 1)
                    return false;
            }
            return true;
        }

        private static ClientStepResult DuplicateResult(
            ReceivedAuthorityFrame accepted,
            ReceivedAuthorityFrame duplicate)
        {
            return accepted.Frame.CanonicalBytes.Equals(duplicate.Frame.CanonicalBytes)
                && accepted.HasSameDecodedValue(duplicate)
                ? ClientStepResult.Of(ClientStepStatus.Duplicate)
                : ClientStepResult.Terminal(
                    ClientFailureCode.ConflictingDuplicate,
                    "A command sequence was reused with different canonical bytes.");
        }

        private readonly struct CommandScheduleKey : IComparable<CommandScheduleKey>
        {
            internal long Tick { get; }
            internal long Sequence { get; }

            internal CommandScheduleKey(long tick, long sequence)
            {
                Tick = tick;
                Sequence = sequence;
            }

            public int CompareTo(CommandScheduleKey other)
            {
                int tickOrder = Tick.CompareTo(other.Tick);
                return tickOrder != 0 ? tickOrder : Sequence.CompareTo(other.Sequence);
            }
        }
    }
}
