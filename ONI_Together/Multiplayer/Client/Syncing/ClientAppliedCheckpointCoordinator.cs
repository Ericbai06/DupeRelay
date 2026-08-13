using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class ClientAppliedCheckpointCoordinator
    {
        private readonly ClientSessionStateGate _stateGate;
        private readonly SimulationApplyCursor _applyCursor;
        private readonly ClientPendingTickLedger _pendingTicks;
        private readonly ScheduledCommandBuffer _commands;
        private readonly ClientJournalCheckpointSource _journal;
        private readonly IClientAppliedCheckpointStore _store;
        private ClientAppliedCheckpoint _checkpoint;
        private bool _checkpointReleased;

        public ClientAppliedCheckpointCoordinator(
            ClientSessionStateGate stateGate,
            SimulationApplyCursor applyCursor,
            ClientPendingTickLedger pendingTicks,
            ScheduledCommandBuffer commands,
            ClientJournalCheckpointSource journal,
            IClientAppliedCheckpointStore store,
            ClientAppliedCheckpoint initialCheckpoint)
        {
            _stateGate = stateGate
                ?? throw new ArgumentNullException(nameof(stateGate));
            _applyCursor = applyCursor
                ?? throw new ArgumentNullException(nameof(applyCursor));
            _pendingTicks = pendingTicks
                ?? throw new ArgumentNullException(nameof(pendingTicks));
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
            _journal = journal ?? throw new ArgumentNullException(nameof(journal));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _checkpoint = initialCheckpoint
                ?? throw new ArgumentNullException(nameof(initialCheckpoint));
            ClientPendingJournalTail restoredTail = _journal.CaptureAfter(
                _applyCursor.Receipt.RequiredJournalCommitment);
            if (!_checkpoint.ExactlyEquals(new ClientAppliedCheckpoint(
                    _checkpoint.Identity,
                    _applyCursor.Receipt,
                    _journal.CurrentCommitment,
                    restoredTail,
                    _checkpoint.Revision)))
            {
                throw new ArgumentException(
                    "Initial client checkpoint does not match the session frontier.",
                    nameof(initialCheckpoint));
            }
            // This is where the session's identity becomes known, and the only
            // point at which a leftover checkpoint from a previous session can
            // be told apart from one this session may still want to reconnect
            // through. Without it the first Commit of every second-and-later
            // join fails its identity CAS and terminalizes the client.
            _store.DiscardForeign(_checkpoint.Identity);
        }

        public ClientAppliedCheckpoint Checkpoint => _checkpoint;

        public void ReleaseCheckpoint()
        {
            using (_stateGate.EnterRestore())
            {
                if (_checkpointReleased)
                    return;
                _store.Clear(_checkpoint.Identity);
                _checkpointReleased = true;
            }
        }

        public ClientStepResult ApplyMatchedTick(ClientMatchedTick matched)
        {
            if (matched == null) throw new ArgumentNullException(nameof(matched));
            using (_stateGate.EnterApply())
            {
                ClientStepResult prepared = _applyCursor.PrepareCandidate(
                    matched, out ClientApplyCandidate candidate);
                if (prepared.IsFailure || candidate == null) return prepared;
                ClientPendingJournalTail tail;
                try
                {
                    tail = _journal.CaptureAfter(
                        candidate.Receipt.RequiredJournalCommitment);
                }
                catch (Exception exception)
                {
                    return PersistenceFailure(exception.GetType().FullName);
                }
                var checkpoint = new ClientAppliedCheckpoint(
                    _checkpoint.Identity,
                    candidate.Receipt,
                    tail.EndCommitment,
                    tail,
                    _checkpoint.Revision + 1);
                ClientCheckpointCommitResult committed;
                try
                {
                    committed = _store.Commit(_checkpoint.Revision, checkpoint);
                }
                catch (Exception exception)
                {
                    return PersistenceFailure(exception.GetType().FullName);
                }
                if (committed == null
                    || (committed.Status != ClientCheckpointCommitStatus.Committed
                        && committed.Status != ClientCheckpointCommitStatus.AlreadyCommitted)
                    || committed.Checkpoint == null
                    || !committed.Checkpoint.ExactlyEquals(checkpoint))
                {
                    return PersistenceFailure(committed?.Detail);
                }
                ClientStepResult applied = _applyCursor.CommitCandidate(candidate);
                if (applied.IsFailure) return applied;
                _checkpoint = committed.Checkpoint;
                ClientStepResult committedMatch = _pendingTicks.CommitMatch(matched);
                if (committedMatch.IsFailure)
                    return committedMatch;
                ClientStepResult removed = _commands.RemoveCompleted(
                    committed.Checkpoint.AppliedReceipt);
                if (removed.IsFailure)
                    return removed;
                ClientStepResult journalCommitted = _journal.CommitApplied(
                    committed.Checkpoint.AppliedReceipt.RequiredJournalCommitment);
                if (journalCommitted.IsFailure)
                    return journalCommitted;
                return applied;
            }
        }

        public ClientStepResult Restore(ClientAppliedCheckpoint checkpoint)
        {
            if (checkpoint == null) throw new ArgumentNullException(nameof(checkpoint));
            using (_stateGate.EnterRestore())
            {
                if (!_checkpoint.Identity.ExactlyEquals(checkpoint.Identity)
                    || checkpoint.Revision < _checkpoint.Revision
                    || !ReceiptsEqual(_applyCursor.Receipt, checkpoint.AppliedReceipt))
                {
                    return ClientStepResult.Terminal(
                        ClientFailureCode.JournalCommitmentMismatch,
                        "Checkpoint restore does not bind the live native session frontier.");
                }
                ClientStepResult restored = _journal.RestoreExact(
                    checkpoint.PendingJournalTail);
                if (restored.IsFailure) return restored;
                _checkpoint = checkpoint;
                return ClientStepResult.Of(ClientStepStatus.Accepted);
            }
        }

        private static ClientStepResult PersistenceFailure(string detail)
        {
            return ClientStepResult.Freeze(
                ClientFailureCode.CheckpointPersistenceFailed,
                string.IsNullOrWhiteSpace(detail)
                    ? "Client checkpoint persistence failed."
                    : "Client checkpoint persistence failed: " + detail);
        }

        private static bool ReceiptsEqual(
            AppliedSimulationReceipt left,
            AppliedSimulationReceipt right)
        {
            return left.Peer.Equals(right.Peer)
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.CompletedTick == right.CompletedTick
                && left.LastExecutedSequence == right.LastExecutedSequence
                && left.StateHash.Equals(right.StateHash)
                && JournalReceiveCursor.CommitmentsEqual(
                    left.RequiredJournalCommitment,
                    right.RequiredJournalCommitment);
        }
    }
}
