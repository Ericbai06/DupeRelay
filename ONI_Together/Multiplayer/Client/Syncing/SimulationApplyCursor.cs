using System;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public sealed class ClientApplyCandidate
    {
        public AppliedSimulationReceipt Receipt { get; }

        internal ClientApplyCandidate(AppliedSimulationReceipt receipt)
        {
            Receipt = receipt ?? throw new ArgumentNullException(nameof(receipt));
        }
    }

    public sealed class SimulationApplyCursor
    {
        private readonly object _gate = new object();
        private AppliedSimulationReceipt _receipt;

        public SimulationApplyCursor(AppliedSimulationReceipt initialReceipt)
        {
            _receipt = initialReceipt
                ?? throw new ArgumentNullException(nameof(initialReceipt));
        }

        public AppliedSimulationReceipt Receipt
        {
            get { lock (_gate) return _receipt; }
        }

        public ClientStepResult PrepareCandidate(
            ClientMatchedTick matched,
            out ClientApplyCandidate candidate)
        {
            if (matched == null)
                throw new ArgumentNullException(nameof(matched));
            candidate = null;
            lock (_gate)
            {
                TickCompletionFrame completion = matched.Completion;
                if (completion.CanonicalGeneration != _receipt.CanonicalGeneration)
                    return ClientStepResult.Of(ClientStepStatus.Ignored);
                ClientStepResult validation = Validate(matched);
                if (validation.IsFailure)
                    return validation;
                candidate = new ClientApplyCandidate(new AppliedSimulationReceipt(
                    _receipt.Peer,
                    completion.CanonicalGeneration,
                    completion.Tick,
                    completion.LastExecutedSequence,
                    completion.StateHash,
                    completion.RequiredJournalCommitment));
                return ClientStepResult.Of(ClientStepStatus.Ready);
            }
        }

        public ClientStepResult CommitCandidate(ClientApplyCandidate candidate)
        {
            if (candidate == null)
                throw new ArgumentNullException(nameof(candidate));
            lock (_gate)
            {
                AppliedSimulationReceipt receipt = candidate.Receipt;
                if (receipt.CanonicalGeneration != _receipt.CanonicalGeneration
                    || receipt.CompletedTick != _receipt.CompletedTick + 1
                    || receipt.LastExecutedSequence < _receipt.LastExecutedSequence)
                {
                    return ClientStepResult.Terminal(
                        ClientFailureCode.TickRegression,
                        "Apply candidate does not extend the current receipt.");
                }
                _receipt = receipt;
                return ClientStepResult.Of(ClientStepStatus.Applied);
            }
        }

        private ClientStepResult Validate(ClientMatchedTick matched)
        {
            TickStartFrame start = matched.Armed.Start;
            TickCompletionFrame completion = matched.Completion;
            JournalPrefixCommitment completionCommitment =
                matched.CompletionCommitment;
            JournalPrefixCommitment required =
                completion.RequiredJournalCommitment;
            if (start.Tick != _receipt.CompletedTick + 1
                || start.ExecutableThroughSequence < _receipt.LastExecutedSequence)
                return Failure(
                    ClientFailureCode.TickRegression,
                    "Matched tick does not extend the applied simulation frontier.");
            if (completion.Tick != start.Tick
                || completion.LastExecutedSequence != start.ExecutableThroughSequence
                || completion.SchedulerVersion != start.SchedulerVersion
                || completion.RandomAlgorithmVersion != start.RandomAlgorithmVersion)
                return Failure(
                    ClientFailureCode.TickCompletionMismatch,
                    "Tick completion does not match the armed tick start.");
            if (completionCommitment.CanonicalGeneration
                    != completion.CanonicalGeneration
                || completionCommitment.FrameOrdinal
                    < matched.Armed.StartCommitment.FrameOrdinal
                || required.CanonicalGeneration
                    != completion.CanonicalGeneration
                || !JournalReceiveCursor.CommitmentsEqual(
                    completionCommitment,
                    required)
                || matched.Armed.StartCommitment.LastPublishedCommandSequence
                    < start.ExecutableThroughSequence
                || completionCommitment.LastPublishedCommandSequence
                    < completion.LastExecutedSequence)
                return Failure(
                    ClientFailureCode.JournalCommitmentMismatch,
                    "Tick completion is not covered by its journal commitment.");
            if (!matched.LocalStateHash.Equals(completion.StateHash))
                return Failure(
                    ClientFailureCode.StateHashMismatch,
                    "Local state hash does not match the authority tick seal.");
            return ClientStepResult.Of(ClientStepStatus.Ready);
        }

        private static ClientStepResult Failure(
            ClientFailureCode code,
            string detail)
            => ClientStepResult.Terminal(code, detail);
    }
}
