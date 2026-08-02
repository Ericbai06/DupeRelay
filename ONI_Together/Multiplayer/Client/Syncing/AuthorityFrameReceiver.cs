using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class AuthorityReceiveBinding
    {
        public ConnectionBinding Connection { get; }
        public string CapabilityId { get; }

        public AuthorityReceiveBinding(
            ConnectionBinding connection,
            string capabilityId)
        {
            Connection = connection
                ?? throw new ArgumentNullException(nameof(connection));
            if (string.IsNullOrWhiteSpace(capabilityId))
                throw new ArgumentException("Authority capability is required.", nameof(capabilityId));
            CapabilityId = capabilityId;
        }
    }

    public sealed class AuthorityReceiveEnvelope
    {
        public AuthorityReceiveBinding Binding { get; }
        public ReceivedAuthorityFrame AuthorityFrame { get; }

        public AuthorityReceiveEnvelope(
            AuthorityReceiveBinding binding,
            ReceivedAuthorityFrame authorityFrame)
        {
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            AuthorityFrame = authorityFrame ?? throw new ArgumentNullException(nameof(authorityFrame));
        }
    }

    public sealed class AuthorityFrameReceiver
    {
        private readonly ClientSessionStateGate _stateGate;
        private readonly ClientEpochBinding _epoch;
        private readonly JournalReceiveCursor _cursor;
        private ClientStepResult _terminal;

        public AuthorityFrameReceiver(
            ClientEpochBinding epoch,
            JournalReceiveCursor cursor,
            ClientSessionStateGate stateGate)
        {
            _epoch = epoch ?? throw new ArgumentNullException(nameof(epoch));
            _cursor = cursor ?? throw new ArgumentNullException(nameof(cursor));
            _stateGate = stateGate
                ?? throw new ArgumentNullException(nameof(stateGate));
            if (cursor.Commitment.CanonicalGeneration != epoch.CanonicalGeneration)
                throw new ArgumentException("Receiver cursor is not bound to the client epoch.", nameof(cursor));
        }

        public JournalPrefixCommitment Commitment => _cursor.Commitment;

        public ClientStepResult Receive(AuthorityReceiveEnvelope envelope)
        {
            if (envelope == null)
                throw new ArgumentNullException(nameof(envelope));
            if (envelope.AuthorityFrame.Frame.CanonicalGeneration != _epoch.CanonicalGeneration)
                return ClientStepResult.Of(ClientStepStatus.Ignored);
            if (envelope.Binding.Connection.ConnectionGeneration
                < _epoch.Lease.Connection.ConnectionGeneration)
                return ClientStepResult.Of(ClientStepStatus.Ignored);

            using (_stateGate.EnterReceive())
            {
                if (_terminal != null)
                    return _terminal;
                if (!envelope.Binding.Connection.Equals(_epoch.Lease.Connection)
                    || envelope.Binding.CapabilityId != _epoch.Lease.CapabilityId)
                    return Fail("Authority frame arrived on an untrusted host binding.");
                ClientStepResult received = _cursor.Receive(envelope.AuthorityFrame);
                if (received.IsFailure)
                    _terminal = received;
                return received;
            }
        }

        public bool TryDequeueControl(out ReceivedAuthorityFrame item)
        {
            using (_stateGate.EnterReceive())
                return _cursor.TryDequeueControl(out item);
        }

        private ClientStepResult Fail(string detail)
        {
            _terminal = ClientStepResult.Terminal(ClientFailureCode.HostBindingMismatch, detail);
            return _terminal;
        }
    }
}
