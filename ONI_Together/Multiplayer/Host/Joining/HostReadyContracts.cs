using System;
using System.Threading;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Transport;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public sealed class ReadyPreparationRequest
    {
        public ReadyHandoffProof Proof { get; }
        public ReadyHandoffRevision Revision { get; }

        public ReadyPreparationRequest(
            ReadyHandoffProof proof,
            ReadyHandoffRevision revision)
        {
            Proof = proof ?? throw new ArgumentNullException(nameof(proof));
            if (revision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(revision));
            Revision = revision;
        }
    }

    public interface IReadyCommitTokenIssuer
    {
        ReadyCommitToken Issue(
            ReadyHandoffProof proof,
            ReadyHandoffRevision revision);
    }

    public sealed class HostReadyPreparedAction
    {
        public ReadyPreparedMessage Message { get; }
        public AuthorityEgressRequest Egress { get; }

        internal HostReadyPreparedAction(
            ReadyPreparedMessage message,
            AuthorityEgressRequest egress)
        {
            Message = message ?? throw new ArgumentNullException(nameof(message));
            Egress = egress ?? throw new ArgumentNullException(nameof(egress));
        }
    }

    internal sealed class HostReadyCommitAction
    {
        private readonly HostPeerAuthorityLeaseLedger _ledger;
        private readonly JournalPrefixCommitment _journalHead;
        private HostPeerAuthorityLease _committedLease;

        internal ReadyCommittedMessage Message { get; }
        internal AuthorityEgressRequest Egress { get; }

        internal HostReadyCommitAction(
            HostPeerAuthorityLeaseLedger ledger,
            ReadyCommittedMessage message,
            AuthorityEgressRequest egress,
            JournalPrefixCommitment journalHead)
        {
            _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
            Message = message ?? throw new ArgumentNullException(nameof(message));
            Egress = egress ?? throw new ArgumentNullException(nameof(egress));
            _journalHead = journalHead
                ?? throw new ArgumentNullException(nameof(journalHead));
        }

        internal HostPeerAuthorityLease CommitLeaseAfterReservationUnderGate(
            AuthorityTransactionGate gate,
            PreparedAuthorityEgress prepared)
        {
            if (gate == null) throw new ArgumentNullException(nameof(gate));
            if (prepared == null) throw new ArgumentNullException(nameof(prepared));
            if (!Monitor.IsEntered(gate.SyncRoot))
                throw new InvalidOperationException(
                    "Ready Live ownership must change under the authority transaction gate.");
            if (!MatchesEgress(Egress, prepared.Request))
                throw new InvalidOperationException(
                    "Ready Live ownership requires the exact prepared egress request.");
            if (_committedLease != null)
                return _committedLease;
            _committedLease = _ledger.CommitReady(
                Message.Proof,
                Message.Revision,
                Message.Token,
                _journalHead);
            return _committedLease;
        }

        private static bool MatchesEgress(
            AuthorityEgressRequest expected,
            AuthorityEgressRequest actual)
        {
            if (expected == null || actual == null
                || !expected.CanonicalMessage.Equals(actual.CanonicalMessage)
                || expected.FrozenRemoteLiveLeases.Count
                    != actual.FrozenRemoteLiveLeases.Count)
                return false;
            for (int index = 0; index < expected.FrozenRemoteLiveLeases.Count; index++)
            {
                AuthorityEgressLeaseClaim left =
                    expected.FrozenRemoteLiveLeases[index];
                AuthorityEgressLeaseClaim right =
                    actual.FrozenRemoteLiveLeases[index];
                if (!left.Peer.Equals(right.Peer)
                    || !left.Binding.Equals(right.Binding)
                    || left.LeaseRevision != right.LeaseRevision)
                    return false;
            }
            return true;
        }
    }

    internal static class HostReadyEgress
    {
        internal static AuthorityEgressRequest Create(
            HostPeerAuthorityLease lease,
            ImmutablePayload canonicalMessage)
        {
            if (lease == null) throw new ArgumentNullException(nameof(lease));
            if (canonicalMessage == null || canonicalMessage.Length == 0)
                throw new ArgumentException(
                    "A canonical Ready message is required.",
                    nameof(canonicalMessage));
            var claim = new AuthorityEgressLeaseClaim(
                lease.Peer,
                lease.Binding,
                lease.LeaseRevision);
            return new AuthorityEgressRequest(
                canonicalMessage,
                new[] { claim });
        }
    }
}
