using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class JournalReceiveCursor
    {
        private readonly ClientSessionStateGate _stateGate;
        private readonly Dictionary<long, ReceivedAuthorityFrame> _accepted = new();
        private readonly Dictionary<long, ReceivedAuthorityFrame> _lineage = new();
        private readonly JournalPrefixCommitment _initialCommitment;
        private readonly Queue<ReceivedAuthorityFrame> _controlFrames = new();
        private readonly ScheduledCommandBuffer _commands;
        private readonly int _capacity;
        private JournalPrefixCommitment _commitment;
        private ClientStepResult _terminal;

        public JournalReceiveCursor(
            JournalPrefixCommitment initialCommitment,
            ScheduledCommandBuffer commands,
            int capacity,
            ClientSessionStateGate stateGate)
        {
            _commitment = initialCommitment ?? throw new ArgumentNullException(nameof(initialCommitment));
            _initialCommitment = initialCommitment;
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
            if (commands.CanonicalGeneration != initialCommitment.CanonicalGeneration)
                throw new ArgumentException("Receive cursor and command buffer generations differ.", nameof(commands));
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
            _stateGate = stateGate
                ?? throw new ArgumentNullException(nameof(stateGate));
        }

        public JournalPrefixCommitment Commitment
        {
            get
            {
                using (_stateGate.EnterReceive()) return _commitment;
            }
        }

        public ClientStepResult Receive(ReceivedAuthorityFrame item)
        {
            if (item == null)
                throw new ArgumentNullException(nameof(item));
            using (_stateGate.EnterReceive())
            {
                if (item.Frame.CanonicalGeneration != _commitment.CanonicalGeneration)
                    return ClientStepResult.Of(ClientStepStatus.Ignored);
                if (_terminal != null)
                    return _terminal;
                if (_lineage.TryGetValue(item.Frame.FrameOrdinal, out ReceivedAuthorityFrame accepted))
                    return CheckDuplicate(accepted, item);
                if (item.Frame.FrameOrdinal != _commitment.FrameOrdinal + 1)
                    return Fail(ClientFailureCode.FrameGap, "Authority frame ordinal is not contiguous.");
                if (_accepted.Count >= _capacity)
                    return Fail(ClientFailureCode.BufferCapacityExceeded, "Journal receive cursor capacity was exceeded.");

                ClientStepResult commitment = ValidateCommitment(item, out JournalPrefixCommitment expected);
                if (commitment.IsFailure)
                    return commitment;
                ClientStepResult sequence = ValidatePublishedSequence(item);
                if (sequence.IsFailure)
                    return sequence;
                if (item.IsTickCompletion
                    && !CommitmentsEqual(
                        item.TickCompletion.RequiredJournalCommitment,
                        _commitment))
                    return Fail(
                        ClientFailureCode.JournalCommitmentMismatch,
                        "Tick completion requires a journal prefix outside the received lineage.");

                ClientStepResult buffered = Buffer(item);
                if (buffered.IsFailure)
                    return Fail(buffered.FailureCode, buffered.Detail);
                _accepted.Add(item.Frame.FrameOrdinal, item);
                _lineage.Add(item.Frame.FrameOrdinal, item);
                _commitment = expected;
                return ClientStepResult.Of(ClientStepStatus.Accepted);
            }
        }

        public bool TryDequeueControl(out ReceivedAuthorityFrame item)
        {
            using (_stateGate.EnterReceive())
            {
                if (_controlFrames.Count == 0)
                {
                    item = null;
                    return false;
                }
                item = _controlFrames.Dequeue();
                return true;
            }
        }

        public static bool CommitmentsEqual(
            JournalPrefixCommitment left,
            JournalPrefixCommitment right)
        {
            return left != null && right != null
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.FrameOrdinal == right.FrameOrdinal
                && left.LastPublishedCommandSequence == right.LastPublishedCommandSequence
                && left.PrefixDigest.Equals(right.PrefixDigest);
        }

        internal IReadOnlyList<ReceivedAuthorityFrame> CaptureFramesAfter(
            JournalPrefixCommitment appliedCommitment)
        {
            if (appliedCommitment == null)
                throw new ArgumentNullException(nameof(appliedCommitment));
            using (_stateGate.EnterApply())
            {
                if (appliedCommitment.CanonicalGeneration != _commitment.CanonicalGeneration
                    || appliedCommitment.FrameOrdinal > _commitment.FrameOrdinal)
                {
                    throw new InvalidOperationException(
                        "Applied receipt is outside the receive cursor frontier.");
                }
                if (!IsKnownCommitment(appliedCommitment))
                    throw new InvalidOperationException(
                        "Applied receipt is not part of the receive cursor lineage.");
                var frames = new List<ReceivedAuthorityFrame>();
                for (long ordinal = appliedCommitment.FrameOrdinal + 1;
                    ordinal <= _commitment.FrameOrdinal;
                    ordinal++)
                {
                    if (!_accepted.TryGetValue(ordinal, out ReceivedAuthorityFrame frame))
                    {
                        throw new InvalidOperationException(
                            "Receive cursor does not retain an exact pending frame.");
                    }
                    frames.Add(frame);
                }
                return frames.AsReadOnly();
            }
        }

        internal ClientStepResult CommitApplied(JournalPrefixCommitment appliedCommitment)
        {
            if (appliedCommitment == null)
                throw new ArgumentNullException(nameof(appliedCommitment));
            using (_stateGate.EnterApply())
            {
                if (appliedCommitment.CanonicalGeneration != _commitment.CanonicalGeneration
                    || appliedCommitment.FrameOrdinal > _commitment.FrameOrdinal
                    || appliedCommitment.LastPublishedCommandSequence
                        > _commitment.LastPublishedCommandSequence)
                {
                    return ClientStepResult.Terminal(
                        ClientFailureCode.JournalCommitmentMismatch,
                        "Applied journal commitment is outside the receive frontier.");
                }
                if (!IsKnownCommitment(appliedCommitment))
                {
                    return ClientStepResult.Terminal(
                        ClientFailureCode.JournalCommitmentMismatch,
                        "Applied journal commitment is not part of the received lineage.");
                }
                long[] completed = _accepted.Keys
                    .Where(ordinal => ordinal <= appliedCommitment.FrameOrdinal)
                    .ToArray();
                foreach (long ordinal in completed)
                    _accepted.Remove(ordinal);
                if (_controlFrames.Count > 0)
                {
                    var retained = new Queue<ReceivedAuthorityFrame>();
                    while (_controlFrames.Count > 0)
                    {
                        ReceivedAuthorityFrame frame = _controlFrames.Dequeue();
                        if (frame.Frame.FrameOrdinal > appliedCommitment.FrameOrdinal)
                            retained.Enqueue(frame);
                    }
                    while (retained.Count > 0)
                        _controlFrames.Enqueue(retained.Dequeue());
                }
                return ClientStepResult.Of(ClientStepStatus.Applied);
            }
        }

        private bool IsKnownCommitment(JournalPrefixCommitment commitment)
        {
            if (commitment.FrameOrdinal == _initialCommitment.FrameOrdinal)
                return CommitmentsEqual(commitment, _initialCommitment);
            return _lineage.TryGetValue(
                       commitment.FrameOrdinal,
                       out ReceivedAuthorityFrame frame)
                && CommitmentsEqual(commitment, frame.Frame.Commitment);
        }

        private ClientStepResult ValidateCommitment(
            ReceivedAuthorityFrame item,
            out JournalPrefixCommitment expected)
        {
            expected = null;
            try
            {
                item.Frame.Envelope.PriorJournalCommitment.RequireExactIdentity(_commitment);
                expected = JournalCommitmentCodec.Append(
                    _commitment,
                    item.Frame.Envelope.Identity,
                    item.Frame.Envelope.Body,
                    item.Frame.Envelope.LastPublishedCommandSequence);
                expected.RequireExactIdentity(item.Frame.Commitment);
                return ClientStepResult.Of(ClientStepStatus.Ready);
            }
            catch (ArgumentException)
            {
                return Fail(
                    ClientFailureCode.JournalCommitmentMismatch,
                    "Authority frame journal commitment is invalid.");
            }
            catch (InvalidOperationException)
            {
                return Fail(
                    ClientFailureCode.JournalCommitmentMismatch,
                    "Authority frame journal commitment is invalid.");
            }
        }

        private ClientStepResult ValidatePublishedSequence(ReceivedAuthorityFrame item)
        {
            long expectedSequence = _commitment.LastPublishedCommandSequence;
            if (item.IsCommand)
            {
                expectedSequence++;
                if (item.Command.Sequence != expectedSequence)
                    return Fail(
                        ClientFailureCode.SequenceGap,
                        "Received command sequence is not contiguous.");
            }
            if (item.Frame.Envelope.LastPublishedCommandSequence != expectedSequence)
                return Fail(
                    ClientFailureCode.SequenceGap,
                    "Authority envelope published command sequence is not contiguous.");
            return ClientStepResult.Of(ClientStepStatus.Ready);
        }

        private ClientStepResult Buffer(ReceivedAuthorityFrame item)
        {
            if (item.IsCommand)
            {
                ClientStepResult command = _commands.Add(item);
                if (command.IsFailure)
                    return command;
            }
            if (!item.IsTickStart && item.IsCommand)
                return ClientStepResult.Of(ClientStepStatus.Accepted);
            _controlFrames.Enqueue(item);
            return ClientStepResult.Of(ClientStepStatus.Accepted);
        }

        private ClientStepResult CheckDuplicate(
            ReceivedAuthorityFrame accepted,
            ReceivedAuthorityFrame duplicate)
        {
            if (accepted.Frame.CanonicalBytes.Equals(duplicate.Frame.CanonicalBytes)
                && accepted.HasSameDecodedValue(duplicate))
                return ClientStepResult.Of(ClientStepStatus.Duplicate);
            return Fail(
                ClientFailureCode.ConflictingDuplicate,
                "A received frame ordinal was reused with different canonical bytes.");
        }

        private ClientStepResult Fail(ClientFailureCode code, string detail)
        {
            _terminal = ClientStepResult.Terminal(code, detail);
            return _terminal;
        }
    }
}
