using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Host.Journal
{
    public sealed class JournalHead
    {
        public CanonicalEpochGeneration CanonicalGeneration
            => Commitment.CanonicalGeneration;
        public long FrameOrdinal => Commitment.FrameOrdinal;
        public long LastCommandSequence => Commitment.LastPublishedCommandSequence;
        public long AuthoritativeTick { get; }
        public JournalPrefixCommitment Commitment { get; }

        internal JournalHead(JournalPrefixCommitment commitment, long authoritativeTick)
        {
            Commitment = commitment ?? throw new ArgumentNullException(nameof(commitment));
            if (authoritativeTick < 0) throw new ArgumentOutOfRangeException(nameof(authoritativeTick));
            AuthoritativeTick = authoritativeTick;
        }
    }

    internal sealed partial class AuthoritativeCommandJournal
    {
        private readonly List<AuthorityFrame> _frames = new List<AuthorityFrame>();
        private readonly List<ONIScheduledCommand> _pendingCommands
            = new List<ONIScheduledCommand>();
        private JournalPrefixCommitment _initialCommitment;
        private JournalHead _head;
        private long _lastScheduledTick;
        private long _lastExecutedSequence;
        private long? _openTick;
        private long? _openTickExecutableThroughSequence;
        private TickCompletionFrame _lastCompletion;
        private CommandPrefixAnchor _tailAnchor;

        internal JournalHead Head => new JournalHead(_head.Commitment, _head.AuthoritativeTick);

        internal AuthoritativeCommandJournal(
            JournalPrefixCommitment prefix,
            HostAuthorityPosition position,
            long lastScheduledTick)
        {
            if (prefix == null) throw new ArgumentNullException(nameof(prefix));
            if (position == null) throw new ArgumentNullException(nameof(position));
            if (lastScheduledTick < position.CurrentTick
                || prefix.CanonicalGeneration != position.CanonicalGeneration
                || position.LastExecutedSequence > prefix.LastPublishedCommandSequence)
                throw new ArgumentOutOfRangeException(nameof(lastScheduledTick));
            _head = new JournalHead(prefix, position.CurrentTick);
            _initialCommitment = prefix;
            _lastScheduledTick = lastScheduledTick;
            _lastExecutedSequence = position.LastExecutedSequence;
        }

        internal AuthoritativeCommandJournal(
            JournalPrefixCommitment prefix,
            HostAuthorityPosition position,
            HostSchedulerRestoreState scheduler,
            HostCutCoordinatorRestoreState cut,
            CanonicalTailRestoreState postCutTail,
            AuthorityFrameEnvelopeCodec envelopeCodec,
            CommandCodec commandCodec,
            TickStartFrameCodec tickStartCodec,
            TickCompletionFrameCodec tickCompletionCodec,
            SyncRegistry registry)
        {
            if (prefix == null) throw new ArgumentNullException(nameof(prefix));
            if (position == null) throw new ArgumentNullException(nameof(position));
            if (scheduler == null) throw new ArgumentNullException(nameof(scheduler));
            if (cut == null) throw new ArgumentNullException(nameof(cut));
            if (postCutTail == null) throw new ArgumentNullException(nameof(postCutTail));
            if (envelopeCodec == null) throw new ArgumentNullException(nameof(envelopeCodec));
            if (commandCodec == null) throw new ArgumentNullException(nameof(commandCodec));
            if (tickStartCodec == null) throw new ArgumentNullException(nameof(tickStartCodec));
            if (tickCompletionCodec == null) throw new ArgumentNullException(nameof(tickCompletionCodec));
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            InitializeFromTailAnchor(postCutTail.Anchor);
            var restoredPending = new List<ONIScheduledCommand>();
            var restoredTail = new List<AuthorityFrameSubmission>();
            foreach (ImmutablePayload bytes in postCutTail.ExactEnvelopeBytes)
            {
                AuthorityFrameSubmission submission = RestoreSubmission(
                    bytes,
                    envelopeCodec,
                    commandCodec,
                    tickStartCodec,
                    tickCompletionCodec,
                    registry);
                ValidateRestoredVersions(submission, scheduler);
                PrepareFirstRestoredFrame(submission);
                Append(submission);
                restoredTail.Add(submission);
                if (submission.Command != null
                    && submission.Command.Tick > position.CurrentTick)
                {
                    restoredPending.Add(submission.Command);
                }
            }
            ValidateRestoredHead(
                prefix,
                position,
                scheduler,
                restoredPending,
                commandCodec,
                registry);
            ValidateRestoredCutState(restoredTail, scheduler, cut, position);
        }

        internal void Append(AuthorityFrameSubmission submission)
        {
            if (submission == null) throw new ArgumentNullException(nameof(submission));
            ValidateFrame(submission);
            if (submission.Command != null) AppendCommand(submission.Command);
            else if (submission.TickStart != null) AppendTickStart(submission.TickStart);
            else AppendTickCompletion(submission.TickCompletion);
            _frames.Add(submission.Frame);
            _head = new JournalHead(submission.Frame.Commitment,
                submission.TickCompletion == null ? _head.AuthoritativeTick : submission.TickCompletion.Tick);
        }

        internal IReadOnlyList<AuthorityFrame> ReadTail(long afterFrameOrdinal)
        {
            if (afterFrameOrdinal < 0 || afterFrameOrdinal > _head.FrameOrdinal)
                throw new ArgumentOutOfRangeException(nameof(afterFrameOrdinal));
            int first = TailStartIndex(afterFrameOrdinal);
            return _frames.GetRange(first, _frames.Count - first).AsReadOnly();
        }

        internal bool ContainsCommitment(JournalPrefixCommitment commitment)
        {
            if (commitment == null) throw new ArgumentNullException(nameof(commitment));
            if (_initialCommitment.Equals(commitment))
                return true;
            if (commitment.CanonicalGeneration != _initialCommitment.CanonicalGeneration
                || commitment.FrameOrdinal <= _initialCommitment.FrameOrdinal
                || commitment.FrameOrdinal > _head.FrameOrdinal)
                return false;
            long index = commitment.FrameOrdinal - _initialCommitment.FrameOrdinal - 1;
            return index < _frames.Count
                && _frames[(int)index].Commitment.Equals(commitment);
        }

        internal IReadOnlyList<ImmutablePayload> CaptureExactEnvelopeTail(
            CommandPrefixAnchor anchor)
        {
            if (anchor == null) throw new ArgumentNullException(nameof(anchor));
            if (!_initialCommitment.CanonicalGeneration.Equals(
                    anchor.CanonicalGeneration)
                || anchor.MarkerOrdinal > _head.FrameOrdinal
                || !ContainsCommitment(anchor.PrefixCommitment))
            {
                throw new InvalidOperationException(
                    "Canonical tail anchor is not retained by this journal.");
            }
            int first = TailStartIndex(anchor.MarkerOrdinal);
            var tail = new List<ImmutablePayload>(_frames.Count - first);
            for (int index = first; index < _frames.Count; index++)
                tail.Add(_frames[index].CanonicalBytes);
            return tail.AsReadOnly();
        }

        // Append validates consecutive ordinals, including during restore. The
        // initial commitment is the frame immediately before _frames[0]; using
        // their nonnegative difference also works near long.MaxValue without
        // overflowing an initialOrdinal + Count calculation. An older ordinal
        // still requests every retained frame, as ReadTail has always allowed.
        private int TailStartIndex(long afterFrameOrdinal)
            => afterFrameOrdinal <= _initialCommitment.FrameOrdinal
                ? 0
                : checked((int)(afterFrameOrdinal - _initialCommitment.FrameOrdinal));

        private void InitializeFromTailAnchor(CommandPrefixAnchor anchor)
        {
            if (anchor == null) throw new ArgumentNullException(nameof(anchor));
            if (anchor.CutTick <= 0)
                Fail("A published CUT anchor must precede its positive execution tick.");
            _initialCommitment = anchor.PrefixCommitment;
            _tailAnchor = anchor;
            _head = new JournalHead(
                anchor.PrefixCommitment,
                checked(anchor.CutTick - 1));
            _lastScheduledTick = anchor.CutTick;
            _lastExecutedSequence = anchor.CutSequence;
        }

        private AuthorityFrameSubmission RestoreSubmission(
            ImmutablePayload bytes,
            AuthorityFrameEnvelopeCodec envelopeCodec,
            CommandCodec commandCodec,
            TickStartFrameCodec tickStartCodec,
            TickCompletionFrameCodec tickCompletionCodec,
            SyncRegistry registry)
        {
            if (!envelopeCodec.TryDecode(
                    bytes ?? throw new ArgumentNullException(nameof(bytes)),
                    out CanonicalAuthorityEnvelope envelope,
                    out string failure)
                || !envelope.PriorJournalCommitment.Equals(_head.Commitment))
            {
                Fail("Persisted authority envelope does not extend the exact journal tail.");
            }
            JournalPrefixCommitment commitment = JournalCommitmentCodec.Append(envelope);
            var frame = new AuthorityFrame(envelope, bytes, commitment);
            return RestoreTypedSubmission(
                frame,
                envelope,
                commandCodec,
                tickStartCodec,
                tickCompletionCodec,
                registry,
                failure);
        }

        private static AuthorityFrameSubmission RestoreTypedSubmission(
            AuthorityFrame frame,
            CanonicalAuthorityEnvelope envelope,
            CommandCodec commandCodec,
            TickStartFrameCodec tickStartCodec,
            TickCompletionFrameCodec tickCompletionCodec,
            SyncRegistry registry,
            string failure)
        {
            switch (envelope.Kind)
            {
                case AuthorityFrameKind.Command:
                    if (commandCodec.TryDecode(
                            envelope.Body,
                            registry,
                            out ONIScheduledCommand command,
                            out CommandRejection rejection)
                        && command.CanonicalGeneration == envelope.CanonicalGeneration
                        && command.Sequence == envelope.LastPublishedCommandSequence)
                    {
                        return AuthorityFrameSubmission.ForCommand(frame, command);
                    }
                    break;
                case AuthorityFrameKind.TickStart:
                    if (tickStartCodec.TryDecode(
                            envelope.Body,
                            out TickStartFrame start,
                            out failure)
                        && start.CanonicalGeneration == envelope.CanonicalGeneration
                        && start.ExecutableThroughSequence
                            == envelope.LastPublishedCommandSequence)
                    {
                        return AuthorityFrameSubmission.ForStart(frame, start);
                    }
                    break;
                case AuthorityFrameKind.TickCompletion:
                    if (tickCompletionCodec.TryDecode(
                            envelope.Body,
                            out TickCompletionFrame completion,
                            out failure)
                        && completion.CanonicalGeneration == envelope.CanonicalGeneration
                        && completion.LastExecutedSequence
                            <= envelope.LastPublishedCommandSequence)
                    {
                        return AuthorityFrameSubmission.ForCompletion(frame, completion);
                    }
                    break;
            }
            throw new HostAuthorityTerminalException(
                HostAuthorityFailureCode.JournalConflict,
                "Persisted authority envelope body is invalid: "
                + (failure ?? "unknown failure"));
        }

        private void ValidateRestoredHead(
            JournalPrefixCommitment prefix,
            HostAuthorityPosition position,
            HostSchedulerRestoreState scheduler,
            IReadOnlyList<ONIScheduledCommand> restoredPending,
            CommandCodec commandCodec,
            SyncRegistry registry)
        {
            long schedulerSequenceFrontier = scheduler.PendingCommands.Count == 0
                ? position.LastExecutedSequence
                : scheduler.PendingCommands[scheduler.PendingCommands.Count - 1].Sequence;
            if (!_head.Commitment.Equals(prefix)
                || _head.AuthoritativeTick != position.CurrentTick
                || _lastExecutedSequence != position.LastExecutedSequence
                || _lastScheduledTick != scheduler.LastScheduledTick
                || _head.LastCommandSequence != schedulerSequenceFrontier
                || _openTick.HasValue
                || !CompletionMatchesReceipt(
                    _lastCompletion,
                    position.HostAppliedReceipt))
            {
                Fail("Persisted authority tail does not reconstruct the seed frontier.");
            }
            ValidateRestoredPending(
                restoredPending,
                scheduler.PendingCommands,
                commandCodec,
                registry);
        }

        private static void ValidateRestoredVersions(
            AuthorityFrameSubmission submission,
            HostSchedulerRestoreState scheduler)
        {
            if (submission.TickStart != null
                && (submission.TickStart.SchedulerVersion
                        != scheduler.Versions.SchedulerVersion
                    || submission.TickStart.RandomAlgorithmVersion
                        != scheduler.Versions.RandomAlgorithmVersion))
            {
                Fail("Persisted tick-start determinism versions diverge from the scheduler.");
            }
            if (submission.TickCompletion != null
                && (submission.TickCompletion.SchedulerVersion
                        != scheduler.Versions.SchedulerVersion
                    || submission.TickCompletion.RandomAlgorithmVersion
                        != scheduler.Versions.RandomAlgorithmVersion))
            {
                Fail("Persisted tick-completion determinism versions diverge from the scheduler.");
            }
        }

        private static void ValidateRestoredPending(
            IReadOnlyList<ONIScheduledCommand> restored,
            IReadOnlyList<ONIScheduledCommand> persisted,
            CommandCodec commandCodec,
            SyncRegistry registry)
        {
            if (restored.Count != persisted.Count)
                Fail("Persisted scheduler pending commands do not match the journal tail.");
            for (int index = 0; index < restored.Count; index++)
            {
                if (!commandCodec.Encode(restored[index], registry).Equals(
                        commandCodec.Encode(persisted[index], registry)))
                {
                    Fail("Persisted scheduler command bytes diverge from the journal tail.");
                }
            }
        }

        private static bool CompletionMatchesReceipt(
            TickCompletionFrame completion,
            AppliedSimulationReceipt receipt)
        {
            if (completion == null)
                return false;
            return receipt != null
                && receipt.Peer.Equals(LogicalPeerId.HostSystem)
                && receipt.CanonicalGeneration == completion.CanonicalGeneration
                && receipt.CompletedTick == completion.Tick
                && receipt.LastExecutedSequence == completion.LastExecutedSequence
                && receipt.StateHash.Equals(completion.StateHash)
                && receipt.RequiredJournalCommitment.Equals(
                    completion.RequiredJournalCommitment);
        }

        private void ValidateFrame(AuthorityFrameSubmission submission)
        {
            AuthorityFrame frame = submission.Frame;
            if (frame == null)
                Fail("Authority frame submission has no canonical frame.");
            long expectedOrdinal = NextFrameOrdinal();
            long expectedSequence = ExpectedPublishedSequence(submission);
            if (frame.CanonicalGeneration != _head.CanonicalGeneration
                || frame.FrameOrdinal != expectedOrdinal
                || !frame.Envelope.PriorJournalCommitment.Equals(_head.Commitment)
                || frame.Envelope.LastPublishedCommandSequence != expectedSequence)
                Fail("Authority frame does not extend the journal exactly once.");
            JournalPrefixCommitment expectedCommitment = JournalCommitmentCodec.Append(frame.Envelope);
            if (!frame.Commitment.Equals(expectedCommitment)
                || frame.Commitment.CanonicalGeneration != _head.CanonicalGeneration
                || frame.Commitment.FrameOrdinal != frame.FrameOrdinal
                || frame.Commitment.LastPublishedCommandSequence
                    != expectedSequence)
                Fail("Authority frame commitment conflicts with canonical bytes.");
        }

        private long NextFrameOrdinal()
        {
            if (_head.FrameOrdinal == long.MaxValue)
                Fail("Authority frame ordinal cannot advance.");
            return _head.FrameOrdinal + 1;
        }

        private long ExpectedPublishedSequence(AuthorityFrameSubmission submission)
        {
            if (submission.Command != null)
            {
                if (submission.Frame.Kind != AuthorityFrameKind.Command
                    || submission.TickStart != null
                    || submission.TickCompletion != null
                    || _head.LastCommandSequence == long.MaxValue)
                    Fail("Command frame shape or sequence frontier is invalid.");
                return _head.LastCommandSequence + 1;
            }
            if (submission.TickStart != null)
            {
                if (submission.Frame.Kind != AuthorityFrameKind.TickStart
                    || submission.TickCompletion != null)
                    Fail("Tick-start frame shape is invalid.");
                return _head.LastCommandSequence;
            }
            if (submission.TickCompletion == null
                || submission.Frame.Kind != AuthorityFrameKind.TickCompletion)
                Fail("Tick-completion frame shape is invalid.");
            return _head.LastCommandSequence;
        }

        private void PrepareFirstRestoredFrame(
            AuthorityFrameSubmission submission)
        {
            if (_tailAnchor == null || _frames.Count != 0
                || submission.TickCompletion == null)
                return;
            TickCompletionFrame completion = submission.TickCompletion;
            if (completion.CanonicalGeneration != _tailAnchor.CanonicalGeneration
                || completion.Tick != _tailAnchor.CutTick
                || completion.LastExecutedSequence != _tailAnchor.CutSequence
                || !completion.RequiredJournalCommitment.Equals(
                    _tailAnchor.PrefixCommitment))
            {
                Fail("A retained completion directly after CUT does not bind the anchor.");
            }
            _openTick = completion.Tick;
            _openTickExecutableThroughSequence = completion.LastExecutedSequence;
        }

        private void AppendCommand(ONIScheduledCommand command)
        {
            if (command.Sequence != _head.LastCommandSequence + 1
                || command.Tick < _lastScheduledTick
                || command.Tick < EarliestJournalAdmissionTick()
                || command.CanonicalGeneration != _head.CanonicalGeneration)
                Fail("Command order conflicts with the journal schedule.");
            _pendingCommands.Add(command);
            _lastScheduledTick = command.Tick;
        }

        private void AppendTickStart(TickStartFrame start)
        {
            long expectedFrontier = PendingFrontierFor(start.Tick);
            if (_openTick.HasValue || start.CanonicalGeneration != _head.CanonicalGeneration
                || start.Tick != _head.AuthoritativeTick + 1
                || start.ExecutableThroughSequence != expectedFrontier
                || start.ExecutableThroughSequence > _head.LastCommandSequence)
                Fail("Tick-start frame conflicts with scheduler or journal frontiers.");
            _openTick = start.Tick;
            _openTickExecutableThroughSequence = expectedFrontier;
        }

        private void AppendTickCompletion(TickCompletionFrame completion)
        {
            if (!_openTick.HasValue || completion.CanonicalGeneration != _head.CanonicalGeneration
                || completion.Tick != _openTick.Value
                || !_openTickExecutableThroughSequence.HasValue
                || completion.LastExecutedSequence
                    != _openTickExecutableThroughSequence.Value
                || completion.LastExecutedSequence > _head.LastCommandSequence
                || !completion.RequiredJournalCommitment.Equals(_head.Commitment))
                Fail("Tick-completion frame conflicts with the open tick.");
            _lastExecutedSequence = completion.LastExecutedSequence;
            _pendingCommands.RemoveAll(command => command.Tick == completion.Tick);
            _openTick = null;
            _openTickExecutableThroughSequence = null;
            _lastCompletion = completion;
        }

        private long EarliestJournalAdmissionTick()
            => checked(_head.AuthoritativeTick + (_openTick.HasValue ? 2 : 1));

        private long PendingFrontierFor(long tick)
        {
            long frontier = _lastExecutedSequence;
            foreach (ONIScheduledCommand command in _pendingCommands)
            {
                if (command.Tick < tick)
                    Fail("Scheduled command missed its assigned execution tick.");
                if (command.Tick == tick) frontier = command.Sequence;
            }
            return frontier;
        }

        private static void Fail(string detail)
            => throw new HostAuthorityTerminalException(HostAuthorityFailureCode.JournalConflict, detail);

    }
}
