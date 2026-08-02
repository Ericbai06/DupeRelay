using System;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Admission
{
    internal sealed class SequenceAllocation
    {
        private readonly CommandSequencer _owner;
        internal CanonicalEpochGeneration CanonicalGeneration { get; }
        internal long Tick { get; }
        internal long Sequence { get; }

        internal SequenceAllocation(
            CommandSequencer owner,
            CanonicalEpochGeneration generation,
            long tick,
            long sequence)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            CanonicalGeneration = generation;
            Tick = tick;
            Sequence = sequence;
        }

        internal bool WasIssuedBy(CommandSequencer sequencer)
            => ReferenceEquals(_owner, sequencer);
    }

    internal sealed class CommandSequencer
    {
        private readonly CanonicalEpochGeneration _generation;
        private long _lastSequence;
        private long _lastScheduledTick;

        internal CommandSequencer(
            CanonicalEpochGeneration generation,
            long lastSequence,
            long lastScheduledTick)
        {
            if (generation.Value <= 0 || lastSequence < 0 || lastScheduledTick < 0)
                throw new ArgumentOutOfRangeException(nameof(generation));
            _generation = generation;
            _lastSequence = lastSequence;
            _lastScheduledTick = lastScheduledTick;
        }

        internal SequenceAllocation Preview(long earliestTick, int offset = 0)
        {
            if (earliestTick < 0 || offset < 0 || _lastSequence > long.MaxValue - offset - 1L)
                throw new HostAuthorityTerminalException(HostAuthorityFailureCode.SequenceConflict,
                    "Command sequence or scheduled tick cannot advance.");
            return new SequenceAllocation(this, _generation,
                Math.Max(earliestTick, _lastScheduledTick),
                _lastSequence + offset + 1L);
        }

        internal void Commit(SequenceAllocation allocation)
        {
            if (allocation == null || !allocation.WasIssuedBy(this)
                || allocation.CanonicalGeneration != _generation
                || allocation.Sequence != _lastSequence + 1 || allocation.Tick < _lastScheduledTick)
                throw new HostAuthorityTerminalException(HostAuthorityFailureCode.SequenceConflict,
                    "Sequence allocation no longer extends authority state.");
            _lastSequence = allocation.Sequence;
            _lastScheduledTick = allocation.Tick;
        }
    }
}
