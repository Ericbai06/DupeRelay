using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Client.Joining
{
    public sealed class ClientTailReplayResult
    {
        public ClientStepResult Step { get; }
        public JournalPrefixCommitment ReceivedCommitment { get; }
        public AppliedSimulationReceipt AppliedReceipt { get; }
        public bool PageAcknowledged { get; }
        public bool TargetReached { get; }

        public ClientTailReplayResult(
            ClientStepResult step,
            ClientTailReplayProgress progress,
            bool pageAcknowledged,
            bool targetReached)
        {
            Step = step ?? throw new ArgumentNullException(nameof(step));
            if (progress == null)
                throw new ArgumentNullException(nameof(progress));
            ReceivedCommitment = progress.ReceivedCommitment;
            AppliedReceipt = progress.AppliedReceipt;
            PageAcknowledged = pageAcknowledged;
            TargetReached = targetReached;
        }
    }

    public sealed class ClientTailReplayProgress
    {
        public JournalPrefixCommitment ReceivedCommitment { get; }
        public AppliedSimulationReceipt AppliedReceipt { get; }

        public ClientTailReplayProgress(
            JournalPrefixCommitment receivedCommitment,
            AppliedSimulationReceipt appliedReceipt)
        {
            ReceivedCommitment = receivedCommitment
                ?? throw new ArgumentNullException(nameof(receivedCommitment));
            AppliedReceipt = appliedReceipt ?? throw new ArgumentNullException(nameof(appliedReceipt));
        }
    }

    public sealed class ClientTailReplayPlane
    {
        public AuthorityFrameReceiver Receiver { get; }
        public ClientSimulatorEngine Simulator { get; }

        public ClientTailReplayPlane(
            AuthorityFrameReceiver receiver,
            ClientSimulatorEngine simulator)
        {
            Receiver = receiver ?? throw new ArgumentNullException(nameof(receiver));
            Simulator = simulator ?? throw new ArgumentNullException(nameof(simulator));
        }
    }

    public sealed class TailReplayCheckpoint
    {
        public ClientEpochBinding Binding { get; }
        public JournalPrefixCommitment ReceivedCommitment { get; }
        public AppliedSimulationReceipt AppliedReceipt { get; }
        public JournalPrefixCommitment TailReplayTarget { get; }
        public bool TargetReached { get; }

        internal TailReplayCheckpoint(
            ClientEpochBinding binding,
            JournalPrefixCommitment receivedCommitment,
            AppliedSimulationReceipt appliedReceipt,
            JournalPrefixCommitment tailReplayTarget,
            bool targetReached)
        {
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            ReceivedCommitment = receivedCommitment
                ?? throw new ArgumentNullException(nameof(receivedCommitment));
            AppliedReceipt = appliedReceipt
                ?? throw new ArgumentNullException(nameof(appliedReceipt));
            TailReplayTarget = tailReplayTarget
                ?? throw new ArgumentNullException(nameof(tailReplayTarget));
            TargetReached = targetReached;
            if (Binding.CanonicalGeneration != ReceivedCommitment.CanonicalGeneration
                || Binding.CanonicalGeneration != AppliedReceipt.CanonicalGeneration
                || Binding.CanonicalGeneration != TailReplayTarget.CanonicalGeneration)
            {
                throw new ArgumentException(
                    "tail checkpoint identities must bind one canonical generation.");
            }
            if (TargetReached && !JournalReceiveCursor.CommitmentsEqual(
                    ReceivedCommitment,
                    TailReplayTarget))
            {
                throw new ArgumentException(
                    "A final  tail checkpoint must equal its immutable target.");
            }
        }
    }

    public sealed class ClientTailReplayer
    {
        private readonly ClientSessionStateGate _stateGate;
        private readonly ClientEpochTransaction _epoch;
        private readonly ClientEpochBinding _binding;
        private readonly AuthorityFrameReceiver _receiver;
        private readonly ClientSimulatorEngine _simulator;
        private readonly JournalPrefixCommitment _tailReplayTarget;
        private ClientStepResult _terminal;
        private TailReplayCheckpoint _checkpoint;
        private bool _targetReached;

        public JournalPrefixCommitment TailReplayTarget => _tailReplayTarget;

        public bool TargetReached
        {
            get
            {
                using (_stateGate.EnterRestore()) return _targetReached;
            }
        }

        public ClientTailReplayer(
            ClientEpochTransaction epoch,
            ClientEpochBinding binding,
            ClientTailReplayPlane plane,
            JournalPrefixCommitment tailReplayTarget,
            ClientSessionStateGate stateGate)
        {
            _epoch = epoch ?? throw new ArgumentNullException(nameof(epoch));
            _binding = binding ?? throw new ArgumentNullException(nameof(binding));
            if (plane == null)
                throw new ArgumentNullException(nameof(plane));
            _receiver = plane.Receiver;
            _simulator = plane.Simulator;
            _tailReplayTarget = tailReplayTarget
                ?? throw new ArgumentNullException(nameof(tailReplayTarget));
            _stateGate = stateGate
                ?? throw new ArgumentNullException(nameof(stateGate));
            if (plane.Receiver.Commitment.CanonicalGeneration != binding.CanonicalGeneration
                || plane.Simulator.AppliedReceipt.CanonicalGeneration != binding.CanonicalGeneration
                || !DoesNotExceedTarget(plane.Receiver.Commitment))
                throw new ArgumentException("Tail replay components must share the bound generation.");
        }

        public ClientStepResult BeginReplay()
        {
            using (_stateGate.EnterRestore())
            {
                ClientStepResult transition = _epoch.Transition(
                    _binding,
                    ClientEpochState.SnapshotValidated,
                    ClientEpochState.ReplayingTail);
                if (!transition.IsFailure
                    && JournalReceiveCursor.CommitmentsEqual(
                        _receiver.Commitment,
                        _tailReplayTarget))
                {
                    _targetReached = true;
                }
                if (!transition.IsFailure)
                    _checkpoint = CreateCheckpoint();
                // Tail replay advances on authority frames from the host, not
                // on local ticks, so a joiner parked in ReplayingTail is either
                // already at its target and waiting on the ready handoff, or
                // waiting for frames that are not arriving. Those are opposite
                // problems and the state alone does not tell them apart.
                Diagnostics.ProductionLog.Log(
                    "[tail-replay] begin: transitioned=" + !transition.IsFailure
                    + " targetReached=" + _targetReached
                    + " commitment=" + Describe(_receiver.Commitment)
                    + " target=" + Describe(_tailReplayTarget)
                    + (transition.IsFailure
                        ? " detail=" + transition.Detail : string.Empty)
                    + ".");
                return transition;
            }
        }

        private static string Describe(JournalPrefixCommitment commitment)
            => commitment == null
                ? "<none>"
                : "gen" + commitment.CanonicalGeneration.Value
                    + "/frame" + commitment.FrameOrdinal
                    + "/seq" + commitment.LastPublishedCommandSequence;

        internal ClientTailReplayResult ReplayFrame(
            AuthorityReceiveEnvelope frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            using (_stateGate.EnterRestore())
            {
                if (_terminal != null) return Result(_terminal, false);
                if (_targetReached)
                    return Failure(
                        ClientFailureCode.TailPageMismatch,
                        "Tail replay received a frame after reaching its immutable target.");
                if (_epoch.State != ClientEpochState.ReplayingTail)
                    return Failure(
                        ClientFailureCode.InvalidStateTransition,
                        "Client epoch is not accepting tail replay.");
                ClientStepResult received = _receiver.Receive(frame);
                if (received.IsFailure) return TerminalResult(received);
                if (!DoesNotExceedTarget(_receiver.Commitment))
                    return Failure(
                        ClientFailureCode.TailPageMismatch,
                        "Tail replay advanced beyond or conflicted with its immutable target.");
                ClientStepResult controls = DrainControls();
                if (controls.IsFailure) return TerminalResult(controls);
                _targetReached = JournalReceiveCursor.CommitmentsEqual(
                    _receiver.Commitment, _tailReplayTarget);
                _checkpoint = CreateCheckpoint();
                return Result(ClientStepResult.Of(ClientStepStatus.Accepted), true);
            }
        }

        public ClientStepResult TryCaptureFinalCheckpoint(
            out TailReplayCheckpoint checkpoint)
        {
            using (_stateGate.EnterRestore())
            {
                checkpoint = null;
                if (_terminal != null) return _terminal;
                if (!_targetReached || _checkpoint == null || !_checkpoint.TargetReached)
                {
                    return ClientStepResult.Terminal(
                        ClientFailureCode.TailPageMismatch,
                        "Ready preparation requires the exact immutable tail target.");
                }
                checkpoint = _checkpoint;
                return ClientStepResult.Of(ClientStepStatus.Accepted);
            }
        }

        internal void Terminate(string detail)
        {
            using (_stateGate.EnterRestore())
            {
                if (_terminal != null) return;
                _terminal = ClientStepResult.Terminal(
                    ClientFailureCode.TailPageMismatch,
                    string.IsNullOrWhiteSpace(detail)
                        ? "tail replay terminated."
                        : detail);
                if (_epoch.State != ClientEpochState.Terminal)
                    _epoch.Transition(
                        _binding, _epoch.State, ClientEpochState.Terminal);
            }
        }

        private bool DoesNotExceedTarget(JournalPrefixCommitment commitment)
        {
            if (commitment == null
                || commitment.CanonicalGeneration
                    != _tailReplayTarget.CanonicalGeneration)
            {
                return false;
            }
            if (commitment.FrameOrdinal < _tailReplayTarget.FrameOrdinal)
            {
                return commitment.LastPublishedCommandSequence
                    <= _tailReplayTarget.LastPublishedCommandSequence;
            }
            return commitment.FrameOrdinal == _tailReplayTarget.FrameOrdinal
                && JournalReceiveCursor.CommitmentsEqual(
                    commitment,
                    _tailReplayTarget);
        }

        private ClientStepResult DrainControls()
        {
            while (_receiver.TryDequeueControl(out ReceivedAuthorityFrame control))
            {
                if (IsAlreadyInTheSnapshot(control))
                    continue;
                ClientStepResult step = _simulator.AdmitControl(
                    control,
                    CommandExecutionMode.TailReplay);
                if (step.IsFailure)
                    return step;
            }
            return ClientStepResult.Of(ClientStepStatus.Accepted);
        }

        /// <summary>
        /// True for a control frame describing a tick the loaded world has
        /// already executed.
        /// </summary>
        /// <remarks>
        /// The snapshot is captured after its CUT tick runs, so the joiner's
        /// applied receipt already sits at that tick. The host retains that
        /// tick's completion as the first frame past the anchor, and the
        /// receive cursor must still cross it to reach the head -- but the
        /// simulator must not see it. Handing it to the pending-tick ledger
        /// asks for a completion one tick behind the applied receipt, which it
        /// refuses outright ("Tick completions must follow armed starts in
        /// exact tick order"), and that refusal is terminal. The host reaches
        /// the same conclusion from the other side, in
        /// AuthoritativeCommandJournal.PrepareFirstRestoredFrame.
        /// </remarks>
        private bool IsAlreadyInTheSnapshot(ReceivedAuthorityFrame control)
        {
            long applied = _simulator.AppliedReceipt.CompletedTick;
            if (control.IsTickStart)
                return control.TickStart.Tick <= applied;
            if (control.IsTickCompletion)
                return control.TickCompletion.Tick <= applied;
            return false;
        }

        private TailReplayCheckpoint CreateCheckpoint()
            => new TailReplayCheckpoint(
                _binding,
                _receiver.Commitment,
                _simulator.AppliedReceipt,
                _tailReplayTarget,
                _targetReached);

        private ClientTailReplayResult Failure(ClientFailureCode code, string detail)
        {
            _terminal = ClientStepResult.Terminal(code, detail);
            return Result(_terminal, false);
        }

        private ClientTailReplayResult TerminalResult(ClientStepResult terminal)
        {
            _terminal = terminal;
            return Result(_terminal, false);
        }

        private ClientTailReplayResult Result(ClientStepResult step, bool acknowledged)
            => new ClientTailReplayResult(
                step,
                new ClientTailReplayProgress(
                    _receiver.Commitment,
                    _simulator.AppliedReceipt),
                acknowledged,
                _targetReached);

        internal static bool AppliedReceiptsEqual(
            AppliedSimulationReceipt left,
            AppliedSimulationReceipt right)
        {
            return left != null && right != null
                && left.Peer.Equals(right.Peer)
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.CompletedTick == right.CompletedTick
                && left.LastExecutedSequence == right.LastExecutedSequence
                && left.StateHash.Equals(right.StateHash)
                && JournalReceiveCursor.CommitmentsEqual(
                    left.RequiredJournalCommitment,
                    right.RequiredJournalCommitment);
        }
    }

    public sealed class ClientTailBuffer
    {
        private readonly object _gate = new object();
        private readonly int _capacity;
        private readonly Queue<BufferedAuthorityEnvelope> _pending = new();
        private ClientTailReplayer _tail;
        private AuthorityFrameDecoder _decoder;
        private ClientCommandPlane _plane;
        private bool _readyReleased;
        private bool _terminal;

        public ClientTailBuffer(int capacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
        }

        public bool TryBind(
            ClientTailReplayer tail,
            AuthorityFrameDecoder decoder,
            ClientCommandPlane plane)
        {
            if (tail == null) throw new ArgumentNullException(nameof(tail));
            if (decoder == null) throw new ArgumentNullException(nameof(decoder));
            if (plane == null) throw new ArgumentNullException(nameof(plane));
            lock (_gate)
            {
                if (_terminal || _tail != null) return false;
                _tail = tail;
                _decoder = decoder;
                _plane = plane;
                return DrainTailLocked();
            }
        }

        public bool TryReceive(
            CanonicalAuthorityEnvelope envelope,
            ImmutablePayload exactEnvelopeBytes,
            AuthorityReceiveBinding binding)
        {
            if (envelope == null) throw new ArgumentNullException(nameof(envelope));
            if (exactEnvelopeBytes == null)
                throw new ArgumentNullException(nameof(exactEnvelopeBytes));
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            lock (_gate)
            {
                if (_terminal) return false;
                var item = new BufferedAuthorityEnvelope(
                    envelope, exactEnvelopeBytes, binding);
                if (_tail == null || !_tail.TargetReached || !_readyReleased)
                    return EnqueueOrReplayLocked(item);
                return _plane.TryReceiveAuthorityEnvelope(
                    item.Envelope, item.ExactEnvelopeBytes, item.Binding);
            }
        }

        public bool TryReleasePostTail()
        {
            lock (_gate)
            {
                if (_terminal || _tail == null || !_tail.TargetReached)
                    return false;
                while (_pending.Count > 0)
                {
                    BufferedAuthorityEnvelope item = _pending.Dequeue();
                    if (!_plane.TryReceiveAuthorityEnvelope(
                            item.Envelope, item.ExactEnvelopeBytes, item.Binding))
                    {
                        return FailLocked(
                            "post-tail authority frame was rejected.");
                    }
                }
                _readyReleased = true;
                return true;
            }
        }

        public void Terminate(string detail)
        {
            lock (_gate)
                FailLocked(string.IsNullOrWhiteSpace(detail)
                    ? "tail buffer terminated."
                    : detail);
        }

        private bool EnqueueOrReplayLocked(BufferedAuthorityEnvelope item)
        {
            if (_tail != null && !_tail.TargetReached)
                return ReplayTailLocked(item);
            if (_pending.Count >= _capacity)
                return FailLocked("tail/post-tail buffer capacity was exceeded.");
            _pending.Enqueue(item);
            return true;
        }

        private bool DrainTailLocked()
        {
            while (!_tail.TargetReached && _pending.Count > 0)
            {
                BufferedAuthorityEnvelope item = _pending.Dequeue();
                if (!ReplayTailLocked(item)) return false;
            }
            return !_terminal;
        }

        private bool ReplayTailLocked(BufferedAuthorityEnvelope item)
        {
            ClientStepResult decoded = _decoder.Decode(
                item.Envelope,
                item.ExactEnvelopeBytes,
                out ReceivedAuthorityFrame frame);
            if (decoded.IsFailure)
                return FailLocked(
                    "tail authority frame " + item.Envelope.FrameOrdinal
                    + " decoding failed: " + decoded.Detail);
            ClientTailReplayResult replay = _tail.ReplayFrame(
                new AuthorityReceiveEnvelope(item.Binding, frame));
            if (replay.Step.IsFailure)
                return FailLocked(
                    "tail authority frame " + item.Envelope.FrameOrdinal
                    + " was rejected: " + replay.Step.Detail);
            return true;
        }

        private bool FailLocked(string detail)
        {
            if (_terminal) return false;
            // The callers turn every one of these into the same opaque
            // "was rejected", and which check refused the frame is the entire
            // question when a join stops here.
            Diagnostics.ProductionLog.LogError("[tail-buffer] " + detail);
            _terminal = true;
            _pending.Clear();
            _tail?.Terminate(detail);
            _plane?.TerminateSession(detail);
            return false;
        }

        private sealed class BufferedAuthorityEnvelope
        {
            internal CanonicalAuthorityEnvelope Envelope { get; }
            internal ImmutablePayload ExactEnvelopeBytes { get; }
            internal AuthorityReceiveBinding Binding { get; }

            internal BufferedAuthorityEnvelope(
                CanonicalAuthorityEnvelope envelope,
                ImmutablePayload exactEnvelopeBytes,
                AuthorityReceiveBinding binding)
            {
                Envelope = envelope ?? throw new ArgumentNullException(nameof(envelope));
                ExactEnvelopeBytes = new ImmutablePayload(
                    exactEnvelopeBytes?.ToArray()
                    ?? throw new ArgumentNullException(nameof(exactEnvelopeBytes)));
                Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            }
        }
    }
}
