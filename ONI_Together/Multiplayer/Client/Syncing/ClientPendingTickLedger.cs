using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class ClientPendingTickLedger
    {
        private readonly object _gate = new object();
        private readonly SortedDictionary<long, ClientArmedTick> _starts = new();
        private readonly SortedDictionary<long, ReceivedAuthorityFrame> _completions = new();
        private readonly int _capacity;
        private ClientArmedTick _active;
        private SimulationTickLease _activeLease;
        private ImmutableDigest _localStateHash;
        private ClientStepResult _terminal;
        private bool _mismatchReported;

        public ClientPendingTickLedger(int capacity)
        {
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
        }

        /// <summary>
        /// Ticks this client has been handed but has not applied yet -- exactly
        /// what the host needs to know to decide whether to wait for it.
        /// </summary>
        public int PendingTickCount
        {
            get { lock (_gate) return _starts.Count; }
        }

        public ClientStepResult Admit(
            ReceivedAuthorityFrame control,
            CommandExecutionMode mode,
            AppliedSimulationReceipt receipt)
        {
            if (control == null || control.IsCommand)
                throw new ArgumentException("A tick control frame is required.", nameof(control));
            if (receipt == null)
                throw new ArgumentNullException(nameof(receipt));
            lock (_gate)
            {
                if (_terminal != null)
                    return _terminal;
                if (control.Frame.CanonicalGeneration != receipt.CanonicalGeneration)
                    return ClientStepResult.Of(ClientStepStatus.Ignored);
                return control.IsTickStart
                    ? AdmitStart(control, mode, receipt.CompletedTick)
                    : AdmitCompletion(control, receipt.CompletedTick);
            }
        }

        /// <summary>
        /// The armed start for the tick that must run next, if it has arrived.
        /// </summary>
        public bool TryPeekNextStart(
            AppliedSimulationReceipt receipt,
            out ClientArmedTick armed)
        {
            if (receipt == null) throw new ArgumentNullException(nameof(receipt));
            lock (_gate)
            {
                armed = null;
                return _terminal == null
                    && _active == null
                    && _localStateHash == null
                    && _starts.TryGetValue(receipt.CompletedTick + 1, out armed);
            }
        }

        public ClientStepResult PreviewArm(
            TickStartFrame start,
            AppliedSimulationReceipt receipt,
            out long lastExecutedSequence)
        {
            if (start == null)
                throw new ArgumentNullException(nameof(start));
            if (receipt == null)
                throw new ArgumentNullException(nameof(receipt));
            lock (_gate)
            {
                lastExecutedSequence = 0;
                if (_terminal != null)
                    return _terminal;
                long expectedTick = receipt.CompletedTick + _starts.Count + 1;
                if (start.Tick != expectedTick)
                    return Fail(
                        ClientFailureCode.TickStartMismatch,
                        "Tick starts must arm the client in exact tick order.");
                lastExecutedSequence = _starts.Count == 0
                    ? receipt.LastExecutedSequence
                    : _starts[start.Tick - 1].Start.ExecutableThroughSequence;
                return ClientStepResult.Of(ClientStepStatus.Ready);
            }
        }

        public ClientStepResult TryOpen(
            AppliedSimulationReceipt receipt,
            out ClientArmedTick armed,
            out SimulationTickLease lease)
        {
            if (receipt == null)
                throw new ArgumentNullException(nameof(receipt));
            lock (_gate)
            {
                armed = null;
                lease = null;
                if (_terminal != null)
                    return _terminal;
                if (_active != null || _localStateHash != null)
                    return ClientStepResult.Of(ClientStepStatus.Waiting);
                long nextTick = receipt.CompletedTick + 1;
                if (!_starts.TryGetValue(nextTick, out armed))
                    return ClientStepResult.Of(ClientStepStatus.Waiting);
                _active = armed;
                _activeLease = new SimulationTickLease(
                    armed.Start.CanonicalGeneration,
                    armed.Start.Tick,
                    armed.Start.ExecutableThroughSequence,
                    armed.Start.NativeStepPlan);
                lease = _activeLease;
                return ClientStepResult.Of(ClientStepStatus.Ready);
            }
        }

        public ClientStepResult RecordLocalCompletion(
            SimulationTickLease lease,
            ImmutableDigest stateHash,
            out ClientMatchedTick matched)
        {
            if (lease == null)
                throw new ArgumentNullException(nameof(lease));
            if (stateHash == null)
                throw new ArgumentNullException(nameof(stateHash));
            lock (_gate)
            {
                matched = null;
                if (_terminal != null)
                    return _terminal;
                if (!MatchesActiveLease(lease) || _localStateHash != null)
                    return Fail("Only the active client tick lease can record a local hash.");
                _localStateHash = stateHash;
                _mismatchReported = false;
                _active = null;
                _activeLease = null;
                return TryMatch(lease.Tick, out matched);
            }
        }

        public ClientStepResult TryMatchPending(out ClientMatchedTick matched)
        {
            lock (_gate)
            {
                matched = null;
                if (_terminal != null)
                    return _terminal;
                if (_localStateHash == null)
                    return ClientStepResult.Of(ClientStepStatus.Waiting);
                long tick = FirstPendingStartTick();
                return TryMatch(tick, out matched);
            }
        }

        public ClientStepResult CommitMatch(ClientMatchedTick matched)
        {
            if (matched == null)
                throw new ArgumentNullException(nameof(matched));
            lock (_gate)
            {
                if (_terminal != null)
                    return _terminal;
                long tick = matched.Completion.Tick;
                if (_localStateHash == null
                    || !_localStateHash.Equals(matched.LocalStateHash)
                    || !_starts.TryGetValue(tick, out ClientArmedTick armed)
                    || !ReferenceEquals(armed, matched.Armed))
                    return Fail(
                        ClientFailureCode.TickCompletionMismatch,
                        "Client tick match is no longer current.");
                _starts.Remove(tick);
                _completions.Remove(tick);
                _localStateHash = null;
                return ClientStepResult.Of(ClientStepStatus.Applied);
            }
        }

        public ClientStepResult Abort(SimulationTickLease lease, string detail)
        {
            if (lease == null)
                throw new ArgumentNullException(nameof(lease));
            lock (_gate)
            {
                if (_terminal != null)
                    return _terminal;
                return MatchesActiveLease(lease)
                    ? Fail(detail)
                    : Fail("Aborted client tick lease does not match the active tick.");
            }
        }

        public ClientStepResult Terminate(ClientFailureCode code, string detail)
        {
            lock (_gate)
            {
                _terminal ??= ClientStepResult.Terminal(code, detail);
                return _terminal;
            }
        }

        private ClientStepResult AdmitStart(
            ReceivedAuthorityFrame control,
            CommandExecutionMode mode,
            long completedTick)
        {
            TickStartFrame start = control.TickStart;
            long expectedTick = completedTick + _starts.Count + 1;
            if (start.Tick != expectedTick)
                return Fail(
                    ClientFailureCode.TickStartMismatch,
                    "Tick starts must arm the client in exact tick order.");
            if (_starts.ContainsKey(start.Tick))
                return Fail(
                    ClientFailureCode.TickStartMismatch,
                    "A tick already has an armed start frame.");
            if (_starts.Count >= _capacity)
                return Fail(
                    ClientFailureCode.BufferCapacityExceeded,
                    "Pending client tick ledger capacity was exceeded.");
            _starts.Add(start.Tick, new ClientArmedTick(start, control.Frame.Commitment, mode));
            return ClientStepResult.Of(ClientStepStatus.Accepted);
        }

        private ClientStepResult AdmitCompletion(
            ReceivedAuthorityFrame control,
            long completedTick)
        {
            long tick = control.TickCompletion.Tick;
            long expectedTick = completedTick + _completions.Count + 1;
            if (tick != expectedTick || !_starts.ContainsKey(tick))
                return Fail(
                    ClientFailureCode.TickCompletionMismatch,
                    "Tick completions must follow armed starts in exact tick order.");
            if (_completions.ContainsKey(tick))
                return Fail(
                    ClientFailureCode.TickCompletionMismatch,
                    "A tick already has an authoritative completion frame.");
            _completions.Add(tick, control);
            return ClientStepResult.Of(ClientStepStatus.Accepted);
        }

        public bool TryReadPendingCorrection(out TickCompletionFrame completion)
        {
            lock (_gate)
            {
                completion = null;
                if (_terminal != null || _localStateHash == null || _starts.Count == 0) return false;
                if (!_completions.TryGetValue(FirstPendingStartTick(), out var frame) || _localStateHash.Equals(frame.TickCompletion.StateHash)) return false;
                completion = frame.TickCompletion; return true;
            }
        }

        public ClientStepResult ReplacePendingCorrectionHash(TickCompletionFrame completion, ImmutableDigest hash)
        {
            lock (_gate)
            {
                if (_terminal != null) return _terminal;
                if (hash == null || _localStateHash == null || !_completions.TryGetValue(completion.Tick, out var frame) || !ReferenceEquals(completion, frame.TickCompletion))
                    return Fail("Correction does not identify the pending completion.");
                _localStateHash = hash; return ClientStepResult.Of(ClientStepStatus.Ready);
            }
        }

        private ClientStepResult TryMatch(long tick, out ClientMatchedTick matched)
        {
            matched = null;
            if (!_starts.TryGetValue(tick, out ClientArmedTick armed)
                || !_completions.TryGetValue(tick, out ReceivedAuthorityFrame completion))
                return ClientStepResult.Of(ClientStepStatus.Waiting);
            TickCompletionFrame seal = completion.TickCompletion;
            if (!Matches(armed.Start, seal))
                return Fail("Authoritative completion does not match the armed tick start.");
            if (!_localStateHash.Equals(seal.StateHash))
            {
                // Name the tick and both digests. Without them a desync is one
                // unlabelled exception, and the tick number is what makes the
                // two machines' recorded seals comparable at all.
                if (!_mismatchReported)
                {
                ONI_Together.Diagnostics.ProductionLog.LogWarning(
                    "[desync] tick=" + tick
                    + " local=" + _localStateHash.ToHex()
                    + " authoritative=" + seal.StateHash.ToHex());
                // Durable: Player.log rotates on the next launch and the seal
                // ring keeps overwriting while the other side runs on.
                ONI_Together.Diagnostics.DesyncReport.Write(
                    tick, _localStateHash.ToHex(), seal.StateHash.ToHex());
                    _mismatchReported = true;
                }
                var recovery = Integration.Transport.PhysicalGridCorrectionRuntime.Active?.Begin(seal);
                if (recovery != null && !recovery.IsFailure) return recovery;
                return Fail(ClientFailureCode.StateHashMismatch, recovery?.Detail
                    ?? "Local state hash does not match the authoritative tick seal.");
            }
            matched = new ClientMatchedTick(
                armed, completion, _localStateHash);
            return ClientStepResult.Of(ClientStepStatus.Ready);
        }

        private long FirstPendingStartTick()
        {
            foreach (long tick in _starts.Keys)
                return tick;
            throw new InvalidOperationException("A local completion has no armed tick.");
        }

        private bool MatchesActiveLease(SimulationTickLease lease)
            => _active != null
               && ReferenceEquals(lease, _activeLease)
               && lease.CanonicalGeneration == _active.Start.CanonicalGeneration
               && lease.Tick == _active.Start.Tick
               && lease.LastExecutedSequence == _active.Start.ExecutableThroughSequence
               && ReferenceEquals(
                   lease.NativeStepPlan,
                   _active.Start.NativeStepPlan);

        private static bool Matches(TickStartFrame start, TickCompletionFrame completion)
            => start.CanonicalGeneration == completion.CanonicalGeneration
               && start.Tick == completion.Tick
               && start.ExecutableThroughSequence == completion.LastExecutedSequence
               && start.SchedulerVersion == completion.SchedulerVersion
               && start.RandomAlgorithmVersion == completion.RandomAlgorithmVersion;

        private ClientStepResult Fail(string detail)
            => Fail(ClientFailureCode.TickCompletionMismatch, detail);

        private ClientStepResult Fail(ClientFailureCode code, string detail)
        {
            _terminal = ClientStepResult.Terminal(code, detail);
            return _terminal;
        }
    }
}
