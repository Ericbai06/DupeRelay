using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class ClientJournalCheckpointSource
    {
        private readonly ClientSessionStateGate _stateGate;
        private readonly JournalReceiveCursor _cursor;
        private readonly AuthorityFrameDecoder _decoder;
        private readonly AuthorityFrameEnvelopeCodec _envelopeCodec;

        public ClientJournalCheckpointSource(
            ClientSessionStateGate stateGate,
            JournalReceiveCursor cursor,
            AuthorityFrameDecoder decoder,
            AuthorityFrameEnvelopeCodec envelopeCodec)
        {
            _stateGate = stateGate
                ?? throw new ArgumentNullException(nameof(stateGate));
            _cursor = cursor ?? throw new ArgumentNullException(nameof(cursor));
            _decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
            _envelopeCodec = envelopeCodec
                ?? throw new ArgumentNullException(nameof(envelopeCodec));
        }

        public JournalPrefixCommitment CurrentCommitment => _cursor.Commitment;

        public ClientPendingJournalTail CaptureAfter(
            JournalPrefixCommitment appliedCommitment)
        {
            if (appliedCommitment == null)
                throw new ArgumentNullException(nameof(appliedCommitment));
            using (_stateGate.EnterApply())
            {
                IReadOnlyList<ReceivedAuthorityFrame> frames = _cursor
                    .CaptureFramesAfter(appliedCommitment);
                var bytes = new List<ImmutablePayload>(frames.Count);
                JournalPrefixCommitment expected = appliedCommitment;
                foreach (ReceivedAuthorityFrame frame in frames)
                {
                    ImmutablePayload exact = frame.Frame.CanonicalBytes;
                    ClientStepResult decoded = DecodeExact(exact, out ReceivedAuthorityFrame replayed);
                    if (decoded.IsFailure
                        || !replayed.Frame.CanonicalBytes.Equals(exact)
                        || !JournalReceiveCursor.CommitmentsEqual(
                            replayed.Frame.Envelope.PriorJournalCommitment, expected))
                    {
                        throw new InvalidOperationException(
                            "Pending journal tail cannot be replayed through the frozen decoder.");
                    }
                    expected = replayed.Frame.Commitment;
                    bytes.Add(exact);
                }
                if (!JournalReceiveCursor.CommitmentsEqual(
                        expected, _cursor.Commitment))
                {
                    throw new InvalidOperationException(
                        "Pending journal tail does not reproduce the receive frontier.");
                }
                return new ClientPendingJournalTail(
                    appliedCommitment, expected, bytes);
            }
        }

        internal ClientStepResult CommitApplied(
            JournalPrefixCommitment appliedCommitment)
        {
            if (appliedCommitment == null)
                throw new ArgumentNullException(nameof(appliedCommitment));
            return _cursor.CommitApplied(appliedCommitment);
        }

        public ClientStepResult RestoreExact(ClientPendingJournalTail tail)
        {
            if (tail == null) throw new ArgumentNullException(nameof(tail));
            using (_stateGate.EnterRestore())
            {
                if (!JournalReceiveCursor.CommitmentsEqual(
                        _cursor.Commitment, tail.BaseCommitment))
                {
                    return ClientStepResult.Terminal(
                        ClientFailureCode.JournalCommitmentMismatch,
                        "Checkpoint tail base does not match the new cursor frontier.");
                }
                foreach (ImmutablePayload exact in tail.ExactEnvelopeBytes)
                {
                    ClientStepResult decoded = DecodeExact(
                        exact, out ReceivedAuthorityFrame frame);
                    if (decoded.IsFailure) return decoded;
                    ClientStepResult received = _cursor.Receive(frame);
                    if (received.IsFailure) return received;
                }
                return JournalReceiveCursor.CommitmentsEqual(
                    _cursor.Commitment, tail.EndCommitment)
                    ? ClientStepResult.Of(ClientStepStatus.Accepted)
                    : ClientStepResult.Terminal(
                        ClientFailureCode.JournalCommitmentMismatch,
                        "Checkpoint tail does not reproduce its exact end commitment.");
            }
        }

        private ClientStepResult DecodeExact(
            ImmutablePayload exact,
            out ReceivedAuthorityFrame frame)
        {
            frame = null;
            if (!_envelopeCodec.TryDecode(
                    exact, out CanonicalAuthorityEnvelope envelope, out string failure))
            {
                return ClientStepResult.Terminal(
                    ClientFailureCode.AuthorityEnvelopeInvalid,
                    string.IsNullOrWhiteSpace(failure)
                        ? "Checkpoint tail envelope cannot be decoded."
                        : failure);
            }
            return _decoder.Decode(envelope, exact, out frame);
        }
    }
}
