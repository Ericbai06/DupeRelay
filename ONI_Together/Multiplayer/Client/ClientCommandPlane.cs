using System;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Client
{
    public sealed class ClientAuthorityIngress
    {
        public AuthorityFrameDecoder Decoder { get; }
        public AuthorityFrameReceiver Receiver { get; }

        public ClientAuthorityIngress(
            AuthorityFrameDecoder decoder,
            AuthorityFrameReceiver receiver)
        {
            Decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
            Receiver = receiver ?? throw new ArgumentNullException(nameof(receiver));
        }
    }

    public sealed class ClientCommandPlane
    {
        private readonly ClientSessionStateGate _stateGate;
        private readonly AuthorityFrameDecoder _decoder;
        private readonly AuthorityFrameReceiver _receiver;
        private ClientStepResult _terminal;

		public ClientSimulatorEngine Simulator { get; }
		public JournalPrefixCommitment ReceivedCommitment
			=> _receiver.Commitment;
		public bool IsTerminal
		{
			get
            {
                using (_stateGate.EnterReceive()) return _terminal != null;
            }
		}

        public ClientCommandPlane(
            ClientAuthorityIngress ingress,
            ClientSimulatorEngine simulator,
            ClientSessionStateGate stateGate)
        {
            if (ingress == null)
                throw new ArgumentNullException(nameof(ingress));
            _decoder = ingress.Decoder;
            _receiver = ingress.Receiver;
            Simulator = simulator ?? throw new ArgumentNullException(nameof(simulator));
            _stateGate = stateGate
                ?? throw new ArgumentNullException(nameof(stateGate));
        }

        public bool TryReceiveAuthorityEnvelope(
            CanonicalAuthorityEnvelope envelope,
            ImmutablePayload exactEnvelopeBytes,
            AuthorityReceiveBinding binding)
        {
            using (_stateGate.EnterReceive())
            {
                if (_terminal != null)
                    return false;
                if (envelope == null)
                    throw new ArgumentNullException(nameof(envelope));
                if (exactEnvelopeBytes == null)
                    throw new ArgumentNullException(nameof(exactEnvelopeBytes));
                if (binding == null)
                    throw new ArgumentNullException(nameof(binding));
                if (envelope.FrameOrdinal == _receiver.Commitment.FrameOrdinal + 1
                    && !JournalReceiveCursor.CommitmentsEqual(
                        envelope.PriorJournalCommitment,
                        _receiver.Commitment))
                    return Terminate(ClientStepResult.Terminal(
                        ClientFailureCode.JournalCommitmentMismatch,
                        "Authority envelope prior commitment does not match the receive cursor."));
                ClientStepResult decode = _decoder.Decode(
                    envelope, exactEnvelopeBytes, out ReceivedAuthorityFrame decoded);
                if (decode.IsFailure)
                    return Terminate(decode);
                ClientStepResult received = _receiver.Receive(
                    new AuthorityReceiveEnvelope(binding, decoded));
                if (received.IsFailure)
                    return Terminate(received);
                return DrainControls(CommandExecutionMode.Live);
            }
        }

        private bool DrainControls(CommandExecutionMode mode)
        {
            while (_receiver.TryDequeueControl(out ReceivedAuthorityFrame control))
            {
                ClientStepResult result = Simulator.AdmitControl(control, mode);
                if (result.IsFailure)
                    return Terminate(result);
            }
            return true;
        }

        public void TerminateSession(string detail)
        {
            using (_stateGate.EnterReceive())
            {
                if (_terminal != null)
                    return;
                _terminal = Simulator.EnterTerminal(
                    string.IsNullOrWhiteSpace(detail)
                        ? "Client session was reset."
                        : detail);
            }
        }

        private bool Terminate(ClientStepResult terminal)
        {
            _terminal = terminal;
            // The wire ingress reduces this result to a bool and the transport
            // reports that bool as a generic pump fault, so this line is the
            // only record of which check actually refused the frame. A live
            // session died at t990 with no trace but "NativePumpThrew (no
            // exception)" before it existed.
            ONI_Together.Diagnostics.ProductionLog.LogError(
                "[client-plane] receive went terminal: " + terminal.FailureCode
                + ": " + terminal.Detail);
            return false;
        }
    }
}
