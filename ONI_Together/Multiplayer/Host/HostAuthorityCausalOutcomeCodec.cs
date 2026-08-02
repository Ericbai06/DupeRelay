using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Host
{
    internal sealed class HostAuthorityCausalOutcomeCodec
    {
        private const uint Magic = 0x43414f48;
        private const int SchemaVersion = 1;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        private readonly AuthorityFrameEnvelopeCodec _envelopeCodec;
        private readonly CommandCodec _commandCodec;
        private readonly SyncRegistry _registry;

        internal HostAuthorityCausalOutcomeCodec(
            AuthorityFrameEnvelopeCodec envelopeCodec,
            CommandCodec commandCodec,
            SyncRegistry registry)
        {
            _envelopeCodec = envelopeCodec
                ?? throw new ArgumentNullException(nameof(envelopeCodec));
            _commandCodec = commandCodec
                ?? throw new ArgumentNullException(nameof(commandCodec));
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        internal ImmutablePayload Encode(AuthorityProposalOutcome outcome)
        {
            if (outcome == null) throw new ArgumentNullException(nameof(outcome));
            if (!outcome.IsAccepted)
                throw new ArgumentException(
                    "Only accepted authority outcomes are persistable.", nameof(outcome));
            if (outcome.Commands == null || outcome.Frames == null
                || outcome.Commands.Count != outcome.Frames.Count)
                throw new ArgumentException(
                    "Accepted authority outcome commands and frames must be paired.",
                    nameof(outcome));

            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Utf8, true))
            {
                writer.Write(Magic);
                writer.Write(ProtocolCompatibility.Current);
                writer.Write(SchemaVersion);
                writer.Write(outcome.Frames.Count);

                JournalPrefixCommitment expectedPrior = null;
                for (int index = 0; index < outcome.Frames.Count; index++)
                {
                    AuthorityFrame frame = outcome.Frames[index];
                    ONIScheduledCommand command = outcome.Commands[index];
                    ValidatePair(frame, command, expectedPrior);
                    byte[] bytes = frame.CanonicalBytes.ToArray();
                    writer.Write(bytes.Length);
                    writer.Write(bytes);
                    expectedPrior = frame.Commitment;
                }
                writer.Flush();
                return new ImmutablePayload(stream.ToArray());
            }
        }

        internal bool TryDecode(
            ImmutablePayload persistedBytes,
            out AuthorityProposalOutcome outcome,
            out string failure)
        {
            outcome = null;
            failure = string.Empty;
            try
            {
                outcome = DecodeChecked(persistedBytes);
                return true;
            }
            catch (Exception exception) when (
                exception is IOException
                || exception is ArgumentException
                || exception is InvalidOperationException)
            {
                failure = exception.Message;
                return false;
            }
        }

        private void ValidatePair(
            AuthorityFrame frame,
            ONIScheduledCommand command,
            JournalPrefixCommitment expectedPrior)
        {
            if (frame == null || command == null)
                throw new ArgumentException(
                    "Accepted authority outcome pairs must be non-null.");
            DecodedCommandFrame decoded = DecodeFrame(
                frame.CanonicalBytes, expectedPrior);
            if (!FramesEqual(frame, decoded.Frame)
                || !_commandCodec.Encode(command, _registry)
                    .Equals(decoded.Body))
                throw new ArgumentException(
                    "Accepted authority outcome command/frame pair is inconsistent.");
        }

        private AuthorityProposalOutcome DecodeChecked(ImmutablePayload persistedBytes)
        {
            if (persistedBytes == null || persistedBytes.Length == 0)
                throw new InvalidDataException("Persisted causal outcome is absent.");
            using (MemoryStream stream = new MemoryStream(
                       persistedBytes.ToArray(), false))
            using (BinaryReader reader = new BinaryReader(stream, Utf8, true))
            {
                ReadHeader(reader);
                int frameCount = reader.ReadInt32();
                long remaining = stream.Length - stream.Position;
                if (frameCount < 0 || frameCount > remaining / sizeof(int))
                    throw new InvalidDataException(
                        "Persisted causal outcome frame count is invalid.");
                var commands = new List<ONIScheduledCommand>(frameCount);
                var frames = new List<AuthorityFrame>(frameCount);
                JournalPrefixCommitment expectedPrior = null;
                for (int index = 0; index < frameCount; index++)
                {
                    DecodedCommandFrame decoded = DecodeFrame(
                        ReadEnvelope(reader), expectedPrior);
                    commands.Add(decoded.Command);
                    frames.Add(decoded.Frame);
                    expectedPrior = decoded.Frame.Commitment;
                }
                if (stream.Position != stream.Length)
                    throw new InvalidDataException(
                        "Persisted causal outcome has trailing bytes.");
                return AuthorityProposalOutcome.Accepted(
                    commands.AsReadOnly(), frames.AsReadOnly());
            }
        }

        private static void ReadHeader(BinaryReader reader)
        {
            if (reader.ReadUInt32() != Magic)
                throw new InvalidDataException(
                    "Persisted causal outcome magic does not match.");
            if (reader.ReadInt32() != ProtocolCompatibility.Current)
                throw new InvalidDataException(
                    "Persisted causal outcome protocol is unsupported.");
            if (reader.ReadInt32() != SchemaVersion)
                throw new InvalidDataException(
                    "Persisted causal outcome schema is unsupported.");
        }

        private DecodedCommandFrame DecodeFrame(
            ImmutablePayload exactEnvelopeBytes,
            JournalPrefixCommitment expectedPrior)
        {
            if (!_envelopeCodec.TryDecode(
                    exactEnvelopeBytes,
                    out CanonicalAuthorityEnvelope envelope,
                    out string envelopeFailure))
                throw new InvalidDataException(
                    "Persisted authority envelope is invalid: " + envelopeFailure);
            if (envelope.ProtocolVersion != ProtocolCompatibility.Current
                || envelope.Kind != AuthorityFrameKind.Command)
                throw new InvalidDataException(
                    "Persisted authority envelope is not a Protocol 13 command.");
            if (expectedPrior != null)
                envelope.RequireExactPrior(expectedPrior);
            if (!_commandCodec.TryDecode(
                    envelope.Body,
                    _registry,
                    out ONIScheduledCommand command,
                    out CommandRejection rejection))
                throw new InvalidDataException(
                    "Persisted authority command is invalid: " + rejection);
            if (command.CanonicalGeneration != envelope.CanonicalGeneration
                || command.Sequence != envelope.LastPublishedCommandSequence)
                throw new InvalidDataException(
                    "Persisted authority command does not match its envelope.");

            JournalPrefixCommitment commitment = JournalCommitmentCodec.Append(
                envelope.PriorJournalCommitment,
                envelope.Identity,
                envelope.Body,
                envelope.LastPublishedCommandSequence);
            return new DecodedCommandFrame(command, envelope.Body,
                new AuthorityFrame(
                    envelope,
                    exactEnvelopeBytes,
                    commitment));
        }

        private ImmutablePayload ReadEnvelope(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (length <= 0 || length > _envelopeCodec.MaximumFrameBytes
                || length > remaining)
                throw new InvalidDataException(
                    "Persisted authority envelope length is invalid.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException(
                    "Persisted authority envelope is truncated.");
            return new ImmutablePayload(bytes);
        }

        private static bool FramesEqual(AuthorityFrame left, AuthorityFrame right)
            => left.CanonicalGeneration == right.CanonicalGeneration
                && left.FrameOrdinal == right.FrameOrdinal
                && left.Kind == right.Kind
                && left.CanonicalBytes.Equals(right.CanonicalBytes)
                && left.Commitment.Equals(right.Commitment);

        private sealed class DecodedCommandFrame
        {
            internal ONIScheduledCommand Command { get; }
            internal ImmutablePayload Body { get; }
            internal AuthorityFrame Frame { get; }

            internal DecodedCommandFrame(
                ONIScheduledCommand command,
                ImmutablePayload body,
                AuthorityFrame frame)
            {
                Command = command;
                Body = body;
                Frame = frame;
            }
        }
    }
}
