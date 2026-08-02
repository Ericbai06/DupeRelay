using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public sealed class HostPeerAuthorityLease
    {
        public LogicalPeerId Peer { get; }
        public ConnectionBinding Binding { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public ReadyHandoffBinding ReadyBinding { get; }
        public ReconnectCredentialVerifier CredentialVerifier { get; }
        public ReconnectCredentialLineage CredentialLineage { get; }
        public TailAcceptedCursor TailAccepted { get; }
        public AppliedSimulationReceipt AppliedReceipt { get; }
        public ReadyHandoffRecord Ready { get; }
        public HostPeerLeaseStage Stage { get; }

        public HostPeerAuthorityLease(
            LogicalPeerId peer,
            ConnectionBinding binding,
            PeerLeaseRevision leaseRevision,
            ReadyHandoffBinding readyBinding,
            ReconnectCredentialVerifier credentialVerifier,
            ReconnectCredentialLineage credentialLineage,
            TailAcceptedCursor tailAccepted,
            AppliedSimulationReceipt appliedReceipt,
            ReadyHandoffRecord ready,
            HostPeerLeaseStage stage)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            if (leaseRevision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            LeaseRevision = leaseRevision;
            ReadyBinding = readyBinding
                ?? throw new ArgumentNullException(nameof(readyBinding));
            CredentialVerifier = credentialVerifier
                ?? throw new ArgumentNullException(nameof(credentialVerifier));
            CredentialLineage = credentialLineage
                ?? throw new ArgumentNullException(nameof(credentialLineage));
            TailAccepted = tailAccepted ?? throw new ArgumentNullException(nameof(tailAccepted));
            AppliedReceipt = appliedReceipt
                ?? throw new ArgumentNullException(nameof(appliedReceipt));
            if (!Enum.IsDefined(typeof(HostPeerLeaseStage), stage))
                throw new ArgumentOutOfRangeException(nameof(stage));
            if (!peer.Equals(tailAccepted.Peer)
                || !peer.Equals(appliedReceipt.Peer)
                || !leaseRevision.Equals(tailAccepted.LeaseRevision)
                || !readyBinding.LeaseBinding.Equals(
                    P13LeaseBinding.FromTrustedConnection(binding))
                || !leaseRevision.Equals(readyBinding.LeaseRevision)
                || !leaseRevision.Equals(credentialLineage.LeaseRevision)
                || credentialLineage.CanonicalGeneration
                    != appliedReceipt.CanonicalGeneration
                || tailAccepted.Commitment.CanonicalGeneration
                    != appliedReceipt.CanonicalGeneration
                || appliedReceipt.RequiredJournalCommitment.FrameOrdinal
                    > tailAccepted.Commitment.FrameOrdinal
                || appliedReceipt.LastExecutedSequence
                    > tailAccepted.Commitment.LastPublishedCommandSequence)
            {
                throw new ArgumentException(
                    "Peer lease cursor state conflicts with its peer, revision, or authority generation.");
            }
            if (ready != null
                && (!ready.Proof.Peer.Equals(peer)
                    || !ready.Proof.Binding.Equals(readyBinding)
                    || !ReceiptEquals(ready.Proof.AppliedReceipt, appliedReceipt)
                    || !ready.Proof.JournalCommitment.Equals(
                        appliedReceipt.RequiredJournalCommitment)))
            {
                throw new ArgumentException(
                    "Ready handoff state conflicts with its peer lease binding.",
                    nameof(ready));
            }
            if (stage == HostPeerLeaseStage.Live
                && (ready == null || ready.Stage != ReadyHandoffStage.Committed))
            {
                throw new ArgumentException(
                    "A live peer lease requires a committed Ready handoff.",
                    nameof(stage));
            }
            if (stage == HostPeerLeaseStage.ReadyReserved && ready == null)
            {
                throw new ArgumentException(
                    "A Ready-reserved peer lease requires a typed Ready handoff.",
                    nameof(stage));
            }
            if ((stage == HostPeerLeaseStage.Loading
                    || stage == HostPeerLeaseStage.ReconnectReserved)
                && ready != null)
            {
                throw new ArgumentException(
                    "Loading and reconnect-reserved leases cannot retain a Ready record.",
                    nameof(ready));
            }
            Ready = ready;
            Stage = stage;
        }

        internal HostPeerAuthorityLease WithTail(TailAcceptedCursor tail)
            => new HostPeerAuthorityLease(
                Peer, Binding, LeaseRevision, ReadyBinding, CredentialVerifier, CredentialLineage,
                tail, AppliedReceipt, Ready, Stage);

        internal HostPeerAuthorityLease WithApplied(AppliedSimulationReceipt receipt)
            => new HostPeerAuthorityLease(
                Peer, Binding, LeaseRevision, ReadyBinding, CredentialVerifier, CredentialLineage,
                TailAccepted, receipt, Ready, Stage);

        internal HostPeerAuthorityLease WithReady(
            ReadyHandoffRecord ready,
            HostPeerLeaseStage stage)
            => new HostPeerAuthorityLease(
                Peer, Binding, LeaseRevision, ReadyBinding, CredentialVerifier, CredentialLineage,
                TailAccepted, AppliedReceipt, ready, stage);

        internal HostPeerAuthorityLease WithReconnect(
            ConnectionBinding binding,
            PeerLeaseRevision revision,
            ReadyHandoffBinding readyBinding,
            ReconnectCredentialVerifier verifier,
            ReconnectCredentialLineage lineage)
            => new HostPeerAuthorityLease(
                Peer,
                binding,
                revision,
                readyBinding,
                verifier,
                lineage,
                new TailAcceptedCursor(Peer, revision, TailAccepted.Commitment),
                AppliedReceipt,
                null,
                HostPeerLeaseStage.ReconnectReserved);

        internal HostPeerAuthorityLease WithStage(HostPeerLeaseStage stage)
            => new HostPeerAuthorityLease(
                Peer, Binding, LeaseRevision, ReadyBinding, CredentialVerifier,
                CredentialLineage, TailAccepted, AppliedReceipt, Ready, stage);

        private static bool ReceiptEquals(
            AppliedSimulationReceipt left,
            AppliedSimulationReceipt right)
        {
            return left != null
                && right != null
                && left.Peer.Equals(right.Peer)
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.CompletedTick == right.CompletedTick
                && left.LastExecutedSequence == right.LastExecutedSequence
                && left.StateHash.Equals(right.StateHash)
                && left.RequiredJournalCommitment.Equals(
                    right.RequiredJournalCommitment);
        }
    }

    public sealed class ReconnectCredentialRotationRequest
    {
        public ONI_Together.Multiplayer.Common.Control.ReconnectClaim Claim { get; }
        public HostPeerAuthorityLease CurrentLease { get; }
        public PeerLeaseRevision NextRevision { get; }

        public ReconnectCredentialRotationRequest(
            ONI_Together.Multiplayer.Common.Control.ReconnectClaim claim,
            HostPeerAuthorityLease currentLease,
            PeerLeaseRevision nextRevision)
        {
            Claim = claim ?? throw new ArgumentNullException(nameof(claim));
            CurrentLease = currentLease
                ?? throw new ArgumentNullException(nameof(currentLease));
            NextRevision = nextRevision;
        }
    }

    public sealed class ReconnectCredentialRotation
    {
        public ReconnectCredentialVerifier Verifier { get; }
        public ReconnectCredentialLineage Lineage { get; }
        public ReadyHandoffBinding ReadyBinding { get; }

        public ReconnectCredentialRotation(
            ReconnectCredentialVerifier verifier,
            ReconnectCredentialLineage lineage,
            ReadyHandoffBinding readyBinding)
        {
            Verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
            Lineage = lineage ?? throw new ArgumentNullException(nameof(lineage));
            ReadyBinding = readyBinding
                ?? throw new ArgumentNullException(nameof(readyBinding));
        }
    }

    public interface IReconnectCredentialRotationReservation : IDisposable
    {
        ReconnectCredentialRotation Rotation { get; }
        void CommitAfterLedgerRebind();
        void Abort();
    }

    public interface IReconnectCredentialAuthority
    {
        bool TryReserveRotation(
            ReconnectCredentialRotationRequest request,
            out IReconnectCredentialRotationReservation reservation);
    }

    internal sealed class HostPeerReconnectReservation : IDisposable
    {
        private readonly HostPeerAuthorityLeaseLedger _ledger;
        private readonly HostPeerAuthorityLease _replacement;
        private readonly IReconnectCredentialRotationReservation _credentials;
        private bool _released;
        private bool _committed;

        internal HostPeerReconnectReservation(
            HostPeerAuthorityLeaseLedger ledger,
            HostPeerAuthorityLease replacement,
            IReconnectCredentialRotationReservation credentials)
        {
            _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
            _replacement = replacement
                ?? throw new ArgumentNullException(nameof(replacement));
            _credentials = credentials
                ?? throw new ArgumentNullException(nameof(credentials));
        }

        internal HostPeerAuthorityLease Replacement => _replacement;

        internal HostPeerAuthorityLease Commit()
            => Commit(_ledger.CommitReconnect);

        internal HostPeerAuthorityLease CommitLoading()
            => Commit(_ledger.CommitReconnectLoading);

        public void Dispose() => Release();

        private HostPeerAuthorityLease Commit(
            Func<HostPeerAuthorityLease, HostPeerAuthorityLease> commitLedger)
        {
            if (commitLedger == null) throw new ArgumentNullException(nameof(commitLedger));
            if (_released)
                throw new InvalidOperationException(
                    "Reconnect reservation was already released.");
            try
            {
                HostPeerAuthorityLease committed = commitLedger(_replacement);
                _credentials.CommitAfterLedgerRebind();
                _committed = true;
                return committed;
            }
            catch (HostAuthorityTerminalException) { throw; }
            catch (Exception exception)
            {
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.BindingConflict,
                    "Credential rotation could not commit after ledger rebind: "
                    + exception.Message);
            }
            finally { Release(); }
        }

        private void Release()
        {
            if (_released) return;
            _released = true;
            try
            {
                if (!_committed) _credentials.Abort();
                _credentials.Dispose();
            }
            catch (Exception exception)
            {
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.BindingConflict,
                    "Credential rotation reservation could not be released: "
                    + exception.Message);
            }
        }
    }
}
