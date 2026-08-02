using System;
using System.Globalization;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Control;

namespace ONI_Together.Multiplayer.Client.Joining
{
    public sealed class ClientPreparedProofBody
    {
        public ClientEpochBinding Binding { get; }
        public AppliedSimulationReceipt AppliedReceipt { get; }
        public JournalPrefixCommitment JournalCommitment { get; }
        public JournalPrefixCommitment TailReplayTarget { get; }

        public ClientPreparedProofBody(
            ClientEpochBinding binding,
            AppliedSimulationReceipt appliedReceipt,
            JournalPrefixCommitment journalCommitment,
            JournalPrefixCommitment tailReplayTarget)
        {
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            AppliedReceipt = appliedReceipt ?? throw new ArgumentNullException(nameof(appliedReceipt));
            JournalCommitment = journalCommitment
                ?? throw new ArgumentNullException(nameof(journalCommitment));
            TailReplayTarget = tailReplayTarget
                ?? throw new ArgumentNullException(nameof(tailReplayTarget));
        }
    }

    public sealed class ClientPreparedProof : IEquatable<ClientPreparedProof>
    {
        public ClientEpochBinding Binding { get; }
        public AppliedSimulationReceipt AppliedReceipt { get; }
        public JournalPrefixCommitment PreparedJournalCommitment { get; }
        public JournalPrefixCommitment TailReplayTarget { get; }
        public ImmutableDigest ProofDigest { get; }

        public ClientPreparedProof(
            ClientPreparedProofBody body,
            ImmutableDigest proofDigest)
        {
            if (body == null)
                throw new ArgumentNullException(nameof(body));
            Binding = body.Binding;
            AppliedReceipt = body.AppliedReceipt;
            PreparedJournalCommitment = body.JournalCommitment;
            TailReplayTarget = body.TailReplayTarget;
            ProofDigest = proofDigest ?? throw new ArgumentNullException(nameof(proofDigest));
            if (Binding.CanonicalGeneration != AppliedReceipt.CanonicalGeneration
                || PreparedJournalCommitment.CanonicalGeneration
                    != AppliedReceipt.CanonicalGeneration
                || PreparedJournalCommitment.FrameOrdinal
                    < AppliedReceipt.RequiredJournalCommitment.FrameOrdinal
                || PreparedJournalCommitment.LastPublishedCommandSequence
                    < AppliedReceipt.LastExecutedSequence)
                throw new ArgumentException(
                    "Prepared proof journal head must cover its applied receipt.",
                    nameof(body));
            if (!JournalReceiveCursor.CommitmentsEqual(
                    PreparedJournalCommitment,
                    TailReplayTarget))
            {
                throw new ArgumentException(
                    "Prepared proof must finish at its immutable tail replay target.",
                    nameof(body));
            }
            if (!ProofDigest.Equals(ComputeProofDigest(
                Binding,
                AppliedReceipt,
                PreparedJournalCommitment,
                TailReplayTarget)))
                throw new ArgumentException("Prepared proof digest is not content-bound.", nameof(proofDigest));
        }

        public bool Equals(ClientPreparedProof other)
        {
            return other != null
                && Binding.HasSameIdentity(other.Binding)
                && ClientTailReplayer.AppliedReceiptsEqual(AppliedReceipt, other.AppliedReceipt)
                && JournalReceiveCursor.CommitmentsEqual(
                    PreparedJournalCommitment,
                    other.PreparedJournalCommitment)
                && JournalReceiveCursor.CommitmentsEqual(
                    TailReplayTarget,
                    other.TailReplayTarget)
                && ProofDigest.Equals(other.ProofDigest);
        }

        public override bool Equals(object obj) => Equals(obj as ClientPreparedProof);
        public override int GetHashCode() => ProofDigest.GetHashCode();

        public static ImmutableDigest ComputeProofDigest(
            ClientEpochBinding binding,
            AppliedSimulationReceipt receipt,
            JournalPrefixCommitment preparedJournalCommitment,
            JournalPrefixCommitment tailReplayTarget)
        {
            if (binding == null)
                throw new ArgumentNullException(nameof(binding));
            if (receipt == null)
                throw new ArgumentNullException(nameof(receipt));
            if (preparedJournalCommitment == null)
                throw new ArgumentNullException(nameof(preparedJournalCommitment));
            if (tailReplayTarget == null)
                throw new ArgumentNullException(nameof(tailReplayTarget));
            return StableFingerprint.FromOrderedValues(new[]
            {
                binding.Lease.CapabilityId,
                binding.Lease.LeaseBinding.LeaseBindingId,
                binding.Lease.LeaseBinding.ConnectionGeneration.Value.ToString(
                    CultureInfo.InvariantCulture),
                binding.Lease.LeaseRevision.ToString(),
                binding.Lease.BarrierOwnerId,
                binding.Lease.TailOwnerId,
                binding.Lease.WorldFenceId,
                binding.CanonicalGeneration.Value.ToString(
                    CultureInfo.InvariantCulture),
                binding.MarkerOrdinal.ToString(CultureInfo.InvariantCulture),
                binding.SnapshotId,
                binding.Lease.ProposalRegistryFingerprint.Hex,
                binding.Lease.RegistryFingerprint.Hex,
                receipt.Peer.Value,
                receipt.CompletedTick.ToString(CultureInfo.InvariantCulture),
                receipt.LastExecutedSequence.ToString(CultureInfo.InvariantCulture),
                receipt.StateHash.ToHex(),
                preparedJournalCommitment.FrameOrdinal.ToString(CultureInfo.InvariantCulture),
                preparedJournalCommitment.LastPublishedCommandSequence.ToString(CultureInfo.InvariantCulture),
                preparedJournalCommitment.PrefixDigest.ToHex(),
                tailReplayTarget.CanonicalGeneration.Value.ToString(CultureInfo.InvariantCulture),
                tailReplayTarget.FrameOrdinal.ToString(CultureInfo.InvariantCulture),
                tailReplayTarget.LastPublishedCommandSequence.ToString(CultureInfo.InvariantCulture),
                tailReplayTarget.PrefixDigest.ToHex()
            });
        }
    }

    public sealed class ClientReadyHandoffService
    {
        private readonly object _gate = new object();
        private readonly ClientEpochTransaction _epoch;
        private readonly ClientEpochBinding _binding;
        private ClientPreparedProof _prepared;
        private ReadyCommitToken _expectedToken;
        private ReadyCommittedMessage _committed;
        private ClientStepResult _terminal;

        public ClientReadyHandoffService(
            ClientEpochTransaction epoch,
            ClientEpochBinding binding)
        {
            _epoch = epoch ?? throw new ArgumentNullException(nameof(epoch));
            _binding = binding ?? throw new ArgumentNullException(nameof(binding));
        }

        public bool GameplayGranted
            => _epoch.State == ClientEpochState.Gameplay
                && ReferenceEquals(_epoch.Binding, _binding);

        public ClientStepResult Prepare(
            ClientPreparedProof proof,
            AppliedSimulationReceipt appliedReceipt,
            JournalPrefixCommitment receivedCommitment,
            JournalPrefixCommitment tailReplayTarget,
            ReadyCommitToken expectedToken)
        {
            if (proof == null)
                throw new ArgumentNullException(nameof(proof));
            if (appliedReceipt == null)
                throw new ArgumentNullException(nameof(appliedReceipt));
            if (receivedCommitment == null)
                throw new ArgumentNullException(nameof(receivedCommitment));
            if (tailReplayTarget == null)
                throw new ArgumentNullException(nameof(tailReplayTarget));
            if (expectedToken == null)
                throw new ArgumentNullException(nameof(expectedToken));
            lock (_gate)
            {
                if (proof.Binding.CanonicalGeneration < _binding.CanonicalGeneration)
                    return ClientStepResult.Of(ClientStepStatus.Ignored);
                if (_terminal != null)
                    return _terminal;
                bool exact = _epoch.State == ClientEpochState.ReplayingTail
                    && ReferenceEquals(_epoch.Binding, _binding)
                    && proof.Binding.HasSameIdentity(_binding)
                    && ClientTailReplayer.AppliedReceiptsEqual(proof.AppliedReceipt, appliedReceipt)
                    && JournalReceiveCursor.CommitmentsEqual(
                        proof.PreparedJournalCommitment,
                        receivedCommitment)
                    && JournalReceiveCursor.CommitmentsEqual(
                        proof.TailReplayTarget,
                        tailReplayTarget)
                    && JournalReceiveCursor.CommitmentsEqual(
                        proof.PreparedJournalCommitment,
                        tailReplayTarget)
                    && JournalReceiveCursor.CommitmentsEqual(
                        receivedCommitment,
                        tailReplayTarget);
                if (!exact)
                    return Fail(
                        ClientFailureCode.ReadyProofMismatch,
                        "Prepared proof does not bind the exact epoch, immutable tail target, and applied receipt.");

                ClientStepResult transition = _epoch.Transition(
                    _binding,
                    ClientEpochState.ReplayingTail,
                    ClientEpochState.Prepared);
                if (!transition.IsFailure)
                {
                    _prepared = proof;
                    _expectedToken = expectedToken;
                }
                return transition;
            }
        }

        public ClientStepResult AdmitCommitted(
            ReadyCommittedMessage message,
            AppliedSimulationReceipt appliedReceipt,
            JournalPrefixCommitment receivedCommitment)
        {
            if (message == null)
                throw new ArgumentNullException(nameof(message));
            if (appliedReceipt == null)
                throw new ArgumentNullException(nameof(appliedReceipt));
            if (receivedCommitment == null)
                throw new ArgumentNullException(nameof(receivedCommitment));
            lock (_gate)
            {
                ReadyHandoffProof proof = message.Proof;
                if (proof.AppliedReceipt.CanonicalGeneration
                    < _binding.CanonicalGeneration)
                    return ClientStepResult.Of(ClientStepStatus.Ignored);
                if (_terminal != null)
                    return _terminal;
                bool exact = (_epoch.State == ClientEpochState.Prepared
                        || _epoch.State == ClientEpochState.Gameplay)
                    && _prepared != null
                    && _expectedToken != null
                    && _expectedToken.Equals(message.Token)
                    && proof.Peer.Equals(_prepared.AppliedReceipt.Peer)
                    && string.Equals(
                        proof.SnapshotId,
                        _binding.SnapshotId,
                        StringComparison.Ordinal)
                    && BindingMatches(proof.Binding)
                    && ClientTailReplayer.AppliedReceiptsEqual(
                        proof.AppliedReceipt,
                        appliedReceipt)
                    && ClientTailReplayer.AppliedReceiptsEqual(_prepared.AppliedReceipt, appliedReceipt)
                    && JournalReceiveCursor.CommitmentsEqual(
                        proof.JournalCommitment,
                        receivedCommitment)
                    && JournalReceiveCursor.CommitmentsEqual(
                        _prepared.PreparedJournalCommitment,
                        receivedCommitment)
                    && JournalReceiveCursor.CommitmentsEqual(
                        _prepared.TailReplayTarget,
                        receivedCommitment)
                    && JournalReceiveCursor.CommitmentsEqual(
                        _prepared.TailReplayTarget,
                        _prepared.PreparedJournalCommitment);
                if (!exact)
                    return Fail(
                        ClientFailureCode.ReadyProofMismatch,
                        "Committed proof does not match the exact Prepared proof and applied receipt.");
                if (_epoch.State == ClientEpochState.Gameplay)
                    return _committed != null
                        ? ClientStepResult.Of(ClientStepStatus.Duplicate)
                        : Fail(
                            ClientFailureCode.ReadyProofMismatch,
                            "Gameplay has no accepted P13 ReadyCommitted proof.");
                ClientStepResult transition = _epoch.Transition(
                    _binding,
                    ClientEpochState.Prepared,
                    ClientEpochState.Gameplay);
                if (!transition.IsFailure)
                    _committed = message;
                return transition;
            }
        }

        private bool BindingMatches(ReadyHandoffBinding binding)
            => binding != null
                && binding.LeaseBinding.Equals(_binding.Lease.LeaseBinding)
                && binding.LeaseRevision == _binding.Lease.LeaseRevision
                && string.Equals(
                    binding.CapabilityId,
                    _binding.Lease.CapabilityId,
                    StringComparison.Ordinal)
                && string.Equals(
                    binding.BarrierOwnerId,
                    _binding.Lease.BarrierOwnerId,
                    StringComparison.Ordinal)
                && string.Equals(
                    binding.TailOwnerId,
                    _binding.Lease.TailOwnerId,
                    StringComparison.Ordinal);

        private ClientStepResult Fail(ClientFailureCode code, string detail)
        {
            _terminal = ClientStepResult.Terminal(code, detail);
            return _terminal;
        }
    }
}
