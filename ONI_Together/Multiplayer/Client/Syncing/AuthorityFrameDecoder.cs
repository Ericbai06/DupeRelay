using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class ClientAuthorityCodecSet
    {
        public CommandCodec Command { get; }
        public ClientAuthorityTickCodecs Tick { get; }
        public AuthorityFrameEnvelopeCodec Envelope { get; }

        public ClientAuthorityCodecSet(
            CommandCodec command,
            ClientAuthorityTickCodecs tick,
            AuthorityFrameEnvelopeCodec envelope)
        {
            Command = command ?? throw new ArgumentNullException(nameof(command));
            Tick = tick ?? throw new ArgumentNullException(nameof(tick));
            Envelope = envelope ?? throw new ArgumentNullException(nameof(envelope));
        }
    }

    public sealed class ClientAuthorityTickCodecs
    {
        public TickStartFrameCodec Start { get; }
        public TickCompletionFrameCodec Completion { get; }

        public ClientAuthorityTickCodecs(
            TickStartFrameCodec start,
            TickCompletionFrameCodec completion)
        {
            Start = start ?? throw new ArgumentNullException(nameof(start));
            Completion = completion
                ?? throw new ArgumentNullException(nameof(completion));
        }
    }

    public sealed class AuthorityFrameDecoder
    {
        private readonly ClientAuthorityCodecSet _codecs;
        private readonly SyncRegistry _executions;
        private readonly ExecutableTickStartCodec _executableTickStart;

        public AuthorityFrameDecoder(
            ClientAuthorityCodecSet codecs,
            SyncRegistry executions)
        {
            _codecs = codecs ?? throw new ArgumentNullException(nameof(codecs));
            _executions = executions ?? throw new ArgumentNullException(nameof(executions));
            _executableTickStart = new ExecutableTickStartCodec(
                codecs.Tick.Start,
                codecs.Command,
                _executions);
        }

        /// <summary>
        /// The envelope codec this decoder verifies against, so a caller holding
        /// raw canonical frame bytes -- the snapshot transfer's journal backlog
        /// -- can produce the envelope Decode expects without a second catalog.
        /// </summary>
        public AuthorityFrameEnvelopeCodec Envelope => _codecs.Envelope;

        public ClientStepResult Decode(
            CanonicalAuthorityEnvelope envelope,
            ImmutablePayload exactEnvelopeBytes,
            out ReceivedAuthorityFrame decoded)
        {
            if (envelope == null)
                throw new ArgumentNullException(nameof(envelope));
            if (exactEnvelopeBytes == null)
                throw new ArgumentNullException(nameof(exactEnvelopeBytes));
            decoded = null;
            if (!_codecs.Envelope.TryDecode(
                    exactEnvelopeBytes,
                    out CanonicalAuthorityEnvelope verified,
                    out string envelopeFailure))
                return Invalid(envelopeFailure);
            if (!EnvelopesEqual(envelope, verified))
                return Invalid("Decoded canonical envelope conflicts with its exact bytes.");

            JournalPrefixCommitment commitment = JournalCommitmentCodec.Append(
                verified.PriorJournalCommitment,
                verified.Identity,
                verified.Body,
                verified.LastPublishedCommandSequence);
            var frame = new AuthorityFrame(
                verified,
                exactEnvelopeBytes,
                commitment);

            switch (verified.Kind)
            {
                case AuthorityFrameKind.Command:
                    if (!_codecs.Command.TryDecode(
                            verified.Body,
                            _executions,
                            out ONIScheduledCommand command,
                            out CommandRejection commandRejection))
                        return Invalid(commandRejection?.ToString());
                    decoded = ReceivedAuthorityFrame.FromCommand(frame, command);
                    break;
                case AuthorityFrameKind.TickStart:
                    if (_codecs.Tick.Start.TryDecode(
                            verified.Body,
                            out TickStartFrame start,
                            out _))
                    {
                        decoded = ReceivedAuthorityFrame.FromTickStart(frame, start);
                    }
                    else if (_executableTickStart.TryDecode(
                            verified.Body,
                            out start,
                            out ONIScheduledCommand embedded,
                            out string executableFailure))
                    {
                        decoded = ReceivedAuthorityFrame.FromExecutableTickStart(
                            frame,
                            start,
                            embedded);
                    }
                    else
                    {
                        return Invalid(executableFailure);
                    }
                    break;
                case AuthorityFrameKind.TickCompletion:
                    if (!_codecs.Tick.Completion.TryDecode(
                            verified.Body,
                            out TickCompletionFrame completion,
                            out string completionFailure))
                        return Invalid(completionFailure);
                    decoded = ReceivedAuthorityFrame.FromTickCompletion(frame, completion);
                    break;
                default:
                    return Invalid("Authority envelope kind is unsupported.");
            }
            return ClientStepResult.Of(ClientStepStatus.Accepted);
        }

        private static bool EnvelopesEqual(
            CanonicalAuthorityEnvelope left,
            CanonicalAuthorityEnvelope right)
        {
            return left.ProtocolVersion == right.ProtocolVersion
                && left.SchemaVersion == right.SchemaVersion
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.FrameOrdinal == right.FrameOrdinal
                && left.Kind == right.Kind
                && left.LastPublishedCommandSequence
                    == right.LastPublishedCommandSequence
                && JournalReceiveCursor.CommitmentsEqual(
                    left.PriorJournalCommitment,
                    right.PriorJournalCommitment)
                && left.Body.Equals(right.Body);
        }

        private static ClientStepResult Invalid(string detail)
            => ClientStepResult.Terminal(
                ClientFailureCode.AuthorityEnvelopeInvalid,
                string.IsNullOrWhiteSpace(detail)
                    ? "Canonical authority envelope is invalid."
                    : detail);
    }
}
