using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Host.Journal
{
    internal sealed class AuthorityFrameSubmission
    {
        internal AuthorityFrame Frame { get; }
        internal ONIScheduledCommand Command { get; }
        internal TickStartFrame TickStart { get; }
        internal TickCompletionFrame TickCompletion { get; }

        private AuthorityFrameSubmission(
            AuthorityFrame frame,
            ONIScheduledCommand command,
            TickStartFrame tickStart,
            TickCompletionFrame tickCompletion)
        {
            Frame = frame;
            Command = command;
            TickStart = tickStart;
            TickCompletion = tickCompletion;
        }

        internal static AuthorityFrameSubmission ForCommand(AuthorityFrame frame, ONIScheduledCommand command)
            => new AuthorityFrameSubmission(frame, command, null, null);

        internal static AuthorityFrameSubmission ForStart(AuthorityFrame frame, TickStartFrame tickStart)
            => new AuthorityFrameSubmission(frame, null, tickStart, null);

        internal static AuthorityFrameSubmission ForCompletion(AuthorityFrame frame, TickCompletionFrame completion)
            => new AuthorityFrameSubmission(frame, null, null, completion);
    }

    internal sealed class AuthorityFrameFactory
    {
        private readonly AuthoritativeCommandJournal _journal;
        private readonly AuthorityFrameEnvelopeCodec _envelopeCodec;
        private readonly CommandCodec _commandCodec;
        private readonly TickStartFrameCodec _tickStartCodec;
        private readonly TickCompletionFrameCodec _tickCompletionCodec;
        private readonly SyncRegistry _registry;

        internal AuthorityFrameFactory(
            AuthoritativeCommandJournal journal,
            AuthorityFrameEnvelopeCodec envelopeCodec,
            CommandCodec commandCodec,
            TickStartFrameCodec tickStartCodec,
            TickCompletionFrameCodec tickCompletionCodec,
            SyncRegistry registry)
        {
            _journal = journal ?? throw new ArgumentNullException(nameof(journal));
            _envelopeCodec = envelopeCodec ?? throw new ArgumentNullException(nameof(envelopeCodec));
            _commandCodec = commandCodec ?? throw new ArgumentNullException(nameof(commandCodec));
            _tickStartCodec = tickStartCodec ?? throw new ArgumentNullException(nameof(tickStartCodec));
            _tickCompletionCodec = tickCompletionCodec
                ?? throw new ArgumentNullException(nameof(tickCompletionCodec));
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        internal AuthorityFrameSubmission CreateCommand(
            ONIScheduledCommand command,
            ImmutablePayload canonical)
        {
            JournalHead head = _journal.Head;
            RequireCommandFrontier(command, head);
            RequireExactBody(
                _commandCodec.Encode(command, _registry), canonical);
            return AuthorityFrameSubmission.ForCommand(
                Create(AuthorityFrameKind.Command, canonical, head), command);
        }

        internal AuthorityFrameSubmission PreviewCommand(
            ONIScheduledCommand command,
            ImmutablePayload canonical,
            JournalHead head)
        {
            RequireCommandFrontier(command, head);
            RequireExactBody(
                _commandCodec.Encode(command, _registry), canonical);
            return AuthorityFrameSubmission.ForCommand(
                Create(AuthorityFrameKind.Command, canonical, head), command);
        }

        internal AuthorityFrameSubmission CreateTickStart(
            TickStartFrame tickStart,
            ImmutablePayload canonical)
        {
            if (tickStart == null) throw new ArgumentNullException(nameof(tickStart));
            JournalHead head = _journal.Head;
            RequireGeneration(tickStart.CanonicalGeneration, head);
            RequireExactBody(_tickStartCodec.Encode(tickStart), canonical);
            return AuthorityFrameSubmission.ForStart(
                Create(AuthorityFrameKind.TickStart, canonical, head), tickStart);
        }

        internal AuthorityFrameSubmission CreateTickCompletion(
            TickCompletionFrame completion,
            ImmutablePayload canonical)
        {
            if (completion == null) throw new ArgumentNullException(nameof(completion));
            JournalHead head = _journal.Head;
            RequireGeneration(completion.CanonicalGeneration, head);
            RequireExactBody(
                _tickCompletionCodec.Encode(completion), canonical);
            return AuthorityFrameSubmission.ForCompletion(
                Create(AuthorityFrameKind.TickCompletion, canonical, head), completion);
        }

        private AuthorityFrame Create(
            AuthorityFrameKind kind,
            ImmutablePayload canonicalBytes,
            JournalHead head)
        {
            if (head == null) throw new ArgumentNullException(nameof(head));
            if (canonicalBytes == null || canonicalBytes.Length == 0)
                throw new ArgumentException("Canonical authority bytes are required.", nameof(canonicalBytes));
            if (head.FrameOrdinal == long.MaxValue)
                throw new HostAuthorityTerminalException(HostAuthorityFailureCode.FrameConflict,
                    "Authority frame ordinal overflowed.");
            long ordinal = head.FrameOrdinal + 1;
            long lastPublishedCommandSequence = kind == AuthorityFrameKind.Command
                ? NextCommandSequence(head)
                : head.LastCommandSequence;
            CanonicalAuthorityEnvelope envelope = new CanonicalAuthorityEnvelope(
                ProtocolCompatibility.Current,
                _envelopeCodec.SchemaVersion,
                head.CanonicalGeneration,
                ordinal,
                kind,
                head.Commitment,
                lastPublishedCommandSequence,
                canonicalBytes);
            ImmutablePayload frameBytes = _envelopeCodec.Encode(envelope);
            JournalPrefixCommitment commitment = JournalCommitmentCodec.Append(
                head.Commitment,
                envelope.Identity,
                envelope.Body,
                lastPublishedCommandSequence);
            AuthorityFrame frame = new AuthorityFrame(
                envelope,
                frameBytes,
                commitment);
            return frame;
        }

        private static void RequireCommandFrontier(
            ONIScheduledCommand command,
            JournalHead head)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (head == null) throw new ArgumentNullException(nameof(head));
            RequireGeneration(command.CanonicalGeneration, head);
            if (command.Sequence != NextCommandSequence(head))
            {
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.SequenceConflict,
                    "Command does not extend the exact journal sequence frontier.");
            }
        }

        private static long NextCommandSequence(JournalHead head)
        {
            if (head.LastCommandSequence == long.MaxValue)
            {
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.SequenceConflict,
                    "Published command sequence overflowed.");
            }
            return head.LastCommandSequence + 1;
        }

        private static void RequireGeneration(
            CanonicalEpochGeneration generation,
            JournalHead head)
        {
            if (generation != head.CanonicalGeneration)
            {
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.FrameConflict,
                    "Authority frame generation conflicts with the journal head.");
            }
        }

        private static void RequireExactBody(
            ImmutablePayload expected,
            ImmutablePayload supplied)
        {
            if (supplied == null || !expected.Equals(supplied))
            {
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.FrameConflict,
                    "Typed authority value does not match its exact canonical body.");
            }
        }
    }
}
