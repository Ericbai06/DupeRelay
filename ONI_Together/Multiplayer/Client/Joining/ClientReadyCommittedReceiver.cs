using System;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Client.Joining
{
    public sealed class ReadyCommittedReceiveEnvelope
    {
        public AuthorityReceiveBinding TrustedHostBinding { get; }
        public ImmutablePayload CanonicalMessageBytes { get; }

        public ReadyCommittedReceiveEnvelope(
            AuthorityReceiveBinding trustedHostBinding,
            ImmutablePayload canonicalMessageBytes)
        {
            TrustedHostBinding = trustedHostBinding
                ?? throw new ArgumentNullException(nameof(trustedHostBinding));
            CanonicalMessageBytes = canonicalMessageBytes == null
                ? throw new ArgumentNullException(nameof(canonicalMessageBytes))
                : new ImmutablePayload(canonicalMessageBytes.ToArray());
        }
    }

    public sealed class ClientReadyCommittedReceiver
    {
        private readonly object _gate = new object();
        private readonly ClientReadyHandoffService _handoff;
        private readonly ClientEpochBinding _epoch;
        private readonly ReadyCommittedMessageCodec _codec;
        private ClientStepResult _terminal;

        public ClientReadyCommittedReceiver(
            ClientReadyHandoffService handoff,
            ClientEpochBinding epoch,
            ReadyCommittedMessageCodec codec)
        {
            _handoff = handoff ?? throw new ArgumentNullException(nameof(handoff));
            _epoch = epoch ?? throw new ArgumentNullException(nameof(epoch));
            _codec = codec ?? throw new ArgumentNullException(nameof(codec));
        }

        public ClientStepResult Receive(
            ReadyCommittedReceiveEnvelope envelope,
            AppliedSimulationReceipt appliedReceipt,
            JournalPrefixCommitment receivedCommitment)
        {
            if (envelope == null)
                throw new ArgumentNullException(nameof(envelope));
            if (appliedReceipt == null)
                throw new ArgumentNullException(nameof(appliedReceipt));
            if (receivedCommitment == null)
                throw new ArgumentNullException(nameof(receivedCommitment));
            ConnectionGeneration incomingGeneration = envelope.TrustedHostBinding
                .Connection.ConnectionGeneration;
            ConnectionGeneration expectedGeneration = _epoch.Lease.Connection
                .ConnectionGeneration;
            if (incomingGeneration < expectedGeneration)
                return ClientStepResult.Of(ClientStepStatus.Ignored);
            lock (_gate)
            {
                if (_terminal != null)
                    return _terminal;
                if (!envelope.TrustedHostBinding.Connection.Equals(
                        _epoch.Lease.Connection)
                    || !string.Equals(
                        envelope.TrustedHostBinding.CapabilityId,
                        _epoch.Lease.CapabilityId,
                        StringComparison.Ordinal))
                    return Fail(
                        ClientFailureCode.HostBindingMismatch,
                        "ReadyCommitted arrived on an untrusted host binding.");
                if (!_codec.TryDecode(
                    envelope.CanonicalMessageBytes,
                    out ReadyCommittedMessage message,
                    out string failure))
                    return Fail(
                        ClientFailureCode.PayloadDecodeFailed,
                        string.IsNullOrWhiteSpace(failure)
                            ? "P13 ReadyCommitted decoding failed."
                            : failure);
                ClientStepResult result = _handoff.AdmitCommitted(
                    message,
                    appliedReceipt,
                    receivedCommitment);
                if (result.IsFailure)
                    _terminal = result;
                return result;
            }
        }

        private ClientStepResult Fail(ClientFailureCode code, string detail)
        {
            _terminal = ClientStepResult.Terminal(code, detail);
            return _terminal;
        }
    }
}
