using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Host.Joining
{
    internal sealed class SessionAdmissionService : ISessionAdmissionPort
    {
        private readonly AuthorityTransactionGate _gate;
        private readonly HostAuthorityConfiguration _configuration;
        private readonly SessionAdmissionPorts _ports;
        private readonly IReconnectCredentialAuthority _credentials;
        private readonly HostPeerAuthorityLeaseLedger _leases;
        private readonly Func<AdmissionAuthorityState> _readAuthority;
        private readonly Func<JournalPrefixCommitment, bool> _containsCommitment;
        private readonly System.Action _ensureActive;

        internal SessionAdmissionService(
            AuthorityTransactionGate gate,
            HostAuthorityConfiguration configuration,
            SessionAdmissionPorts ports,
            IReconnectCredentialAuthority credentials,
            HostPeerAuthorityLeaseLedger leases,
            Func<AdmissionAuthorityState> readAuthority,
            Func<JournalPrefixCommitment, bool> containsCommitment,
            System.Action ensureActive)
        {
            _gate = gate ?? throw new ArgumentNullException(nameof(gate));
            _configuration = configuration
                ?? throw new ArgumentNullException(nameof(configuration));
            _ports = ports ?? throw new ArgumentNullException(nameof(ports));
            _credentials = credentials
                ?? throw new ArgumentNullException(nameof(credentials));
            if (!ReferenceEquals(_ports.Issuer, _credentials))
            {
                throw new ArgumentException(
                    "admission material and reconnect credentials must be one issuer instance.",
                    nameof(credentials));
            }
            _leases = leases ?? throw new ArgumentNullException(nameof(leases));
            _readAuthority = readAuthority
                ?? throw new ArgumentNullException(nameof(readAuthority));
            _containsCommitment = containsCommitment
                ?? throw new ArgumentNullException(nameof(containsCommitment));
            _ensureActive = ensureActive
                ?? throw new ArgumentNullException(nameof(ensureActive));
        }

        public ClientAdmission Admit(
            ClientHello hello,
            TrustedTransportIdentity transport)
        {
            if (hello == null) throw new ArgumentNullException(nameof(hello));
            lock (_gate.SyncRoot)
            {
                _ensureActive.Invoke();
                ValidateHello(hello);
                ConnectionBinding binding = ResolveClientBinding(transport);
                AdmissionAuthorityState authority = _readAuthority();
                if (!_ports.Issuer.TryIssueInitial(
                        new InitialPeerAdmissionRequest(hello, binding, authority),
                        out PeerAdmissionMaterial material))
                    throw Reject("Host admission material was unavailable.");
                ValidateMaterial(material, binding, authority);
                if (_leases.ContainsPeer(material.Peer))
                    throw Reject("Logical peer already has an active authority lease.");
                return AttachInitial(material, binding, authority);
            }
        }

        public ClientAdmission Reconnect(
            ClientReconnect reconnect,
            TrustedTransportIdentity transport)
        {
            if (reconnect == null) throw new ArgumentNullException(nameof(reconnect));
            lock (_gate.SyncRoot)
            {
                _ensureActive.Invoke();
                ConnectionBinding replacementBinding = ResolveClientBinding(transport);
                HostPeerAuthorityLease current = _leases.Read(reconnect.Peer);
                ValidateReconnectRequest(reconnect, current, replacementBinding);
                var claim = new ONI_Together.Multiplayer.Common.Control.ReconnectClaim(
                    reconnect.Peer,
                    current.Binding,
                    replacementBinding,
                    reconnect.CredentialProof,
                    reconnect.CredentialLineage);
                using (HostPeerReconnectReservation reservation = _leases.ReserveReconnect(
                    claim, _credentials))
                    return ReconnectReserved(reconnect, reservation, _readAuthority());
            }
        }

        private ClientAdmission AttachInitial(
            PeerAdmissionMaterial material,
            ConnectionBinding binding,
            AdmissionAuthorityState authority)
        {
            HostPeerAuthorityLease lease = CreateLoadingLease(material, binding);
            ReadyCommitToken token = IssueAdmissionToken(material);
            ClientAdmission admission = CreateAdmission(
                AdmissionMode.Fresh, material, binding, authority, token);
            _leases.AttachAuthenticatedPeer(lease);
            return admission;
        }

        private ClientAdmission ReconnectReserved(
            ClientReconnect reconnect,
            HostPeerReconnectReservation reservation,
            AdmissionAuthorityState authority)
        {
            if (!_ports.Issuer.TryIssueReconnect(
                    new ReconnectPeerAdmissionRequest(
                        reconnect, reservation.Replacement, authority),
                    out PeerAdmissionMaterial material))
                throw Reject("Host reconnect admission material was unavailable.");
            ValidateReconnectMaterial(material, reservation.Replacement, authority);
            ReadyCommitToken token = IssueAdmissionToken(material);
            ClientAdmission admission = CreateAdmission(
                AdmissionMode.Reconnect,
                material,
                reservation.Replacement.Binding,
                authority,
                token);
            reservation.CommitLoading();
            return admission;
        }

        private void ValidateHello(ClientHello hello)
        {
            if (hello.ProtocolVersion != _configuration.ProtocolVersion
                || !string.Equals(hello.GameBuildId, _configuration.GameBuildId,
                    StringComparison.Ordinal)
                || !hello.ProposalRegistryFingerprint.Equals(
                    _configuration.Proposals.Fingerprint)
                || !hello.ExecutionRegistryFingerprint.Equals(
                    _configuration.Registry.Fingerprint)
                || !hello.FrozenManifest.Bytes.Equals(_ports.FrozenManifest.Bytes))
                throw Reject("hello does not match the frozen host authority configuration.");
        }

        private ConnectionBinding ResolveClientBinding(
            TrustedTransportIdentity transport)
        {
            if (transport == null || transport.SenderIsHost)
                throw Reject("admission requires a trusted remote-client transport identity.");
            if (!_ports.TrustedBindings.TryResolve(transport, out ConnectionBinding binding)
                || binding == null
                || binding.ConnectionGeneration.Value != transport.ConnectionGeneration)
                throw Reject("Trusted transport did not resolve an exact client binding.");
            return binding;
        }

        private void ValidateMaterial(
            PeerAdmissionMaterial material,
            ConnectionBinding binding,
            AdmissionAuthorityState authority)
        {
            if (material == null || material.Peer.Equals(LogicalPeerId.HostSystem))
                throw Reject("admission material lacks a remote logical peer.");
            ValidateTransfer(material.SnapshotTransfer, authority.Snapshot);
            ValidateLeaseLineage(material, binding, authority);
            if (!_containsCommitment(material.TailAccepted.Commitment)
                || !_containsCommitment(material.AppliedReceipt.RequiredJournalCommitment))
                throw Reject("admission material references an unretained journal commitment.");
        }

        private void ValidateTransfer(
            SnapshotTransferIdentity transfer,
            CanonicalSnapshot snapshot)
        {
            if (transfer == null || snapshot == null
                || !_ports.SnapshotTransfers.IsExactTransfer(snapshot, transfer))
                throw Reject("snapshot transfer does not verify against the frozen snapshot.");
            CanonicalSnapshotManifest expected = snapshot.Manifest;
            SnapshotManifestIdentity actual = transfer.Manifest;
            if (!string.Equals(actual.SnapshotId, expected.SnapshotId, StringComparison.Ordinal)
                || !string.Equals(actual.GameBuildId, expected.GameBuildId, StringComparison.Ordinal)
                || actual.CanonicalGeneration != expected.PrefixAnchor.CanonicalGeneration
                || !actual.PrefixAnchor.Equals(expected.PrefixAnchor)
                || !actual.ProposalRegistryFingerprint.Equals(
                    expected.ProposalRegistryFingerprint)
                || !actual.ExecutionRegistryFingerprint.Equals(expected.RegistryFingerprint))
                throw Reject("snapshot transfer identity diverges from the canonical snapshot.");
        }

        private static HostPeerAuthorityLease CreateLoadingLease(
            PeerAdmissionMaterial material,
            ConnectionBinding binding)
            => new HostPeerAuthorityLease(
                material.Peer, binding, material.LeaseRevision, material.ReadyBinding,
                material.CredentialVerifier, material.CredentialLineage,
                material.TailAccepted, material.AppliedReceipt, null,
                HostPeerLeaseStage.Loading);

        private void ValidateLeaseLineage(
            PeerAdmissionMaterial material,
            ConnectionBinding binding,
            AdmissionAuthorityState authority)
        {
            LeaseBinding expected = LeaseBinding.FromTrustedConnection(binding);
            JournalPrefixCommitment tail = material.TailAccepted.Commitment;
            AppliedSimulationReceipt receipt = material.AppliedReceipt;
            if (!material.ReadyBinding.LeaseBinding.Equals(expected)
                || !string.Equals(
                    material.Peer.Value,
                    binding.AuthenticatedSenderId,
                    StringComparison.Ordinal)
                || material.ReadyBinding.LeaseRevision != material.LeaseRevision
                || !material.Peer.Equals(material.TailAccepted.Peer)
                || material.TailAccepted.LeaseRevision != material.LeaseRevision
                || !material.Peer.Equals(receipt.Peer)
                || material.CredentialLineage.LeaseRevision != material.LeaseRevision
                || material.CredentialLineage.CanonicalGeneration
                    != authority.Snapshot.Manifest.PrefixAnchor.CanonicalGeneration
                || tail.CanonicalGeneration != receipt.CanonicalGeneration
                || receipt.CanonicalGeneration != authority.JournalHead.CanonicalGeneration
                || !tail.Equals(authority.JournalHead)
                || tail.FrameOrdinal < receipt.RequiredJournalCommitment.FrameOrdinal
                || tail.LastPublishedCommandSequence < receipt.LastExecutedSequence)
                throw Reject("admission lease lineage is inconsistent.");
        }

        private void ValidateReconnectRequest(
            ClientReconnect reconnect,
            HostPeerAuthorityLease current,
            ConnectionBinding replacementBinding)
        {
            if (current == null || replacementBinding == null
                || !string.Equals(
                    reconnect.Peer.Value,
                    replacementBinding.AuthenticatedSenderId,
                    StringComparison.Ordinal)
                || !string.Equals(
                    current.Peer.Value,
                    replacementBinding.AuthenticatedSenderId,
                    StringComparison.Ordinal)
                || !reconnect.PreviousLeaseBinding.Equals(
                    LeaseBinding.FromTrustedConnection(current.Binding))
                || !reconnect.CredentialLineage.Equals(current.CredentialLineage))
                throw Reject(
                    "reconnect does not match the current peer, transport, or lease lineage.");
        }

        private void ValidateReconnectMaterial(
            PeerAdmissionMaterial material,
            HostPeerAuthorityLease replacement,
            AdmissionAuthorityState authority)
        {
            ValidateMaterial(material, replacement.Binding, authority);
            if (!material.Peer.Equals(replacement.Peer)
                || material.LeaseRevision != replacement.LeaseRevision
                || !material.ReadyBinding.Equals(replacement.ReadyBinding)
                || !material.CredentialVerifier.Equals(replacement.CredentialVerifier)
                || !material.CredentialLineage.Equals(replacement.CredentialLineage)
                || !TailEquals(material.TailAccepted, replacement.TailAccepted)
                || !ReceiptEquals(material.AppliedReceipt, replacement.AppliedReceipt))
                throw Reject("reconnect material diverges from the reserved host lease.");
        }

        private ReadyCommitToken IssueAdmissionToken(
            PeerAdmissionMaterial material)
        {
            ReadyCommitToken token = _ports.Issuer.Issue(
                new AdmissionReadyTokenRequest(material));
            if (token == null)
                throw Reject("admission did not issue an opaque Ready token.");
            return token;
        }

        private ClientAdmission CreateAdmission(
            AdmissionMode mode,
            PeerAdmissionMaterial material,
            ConnectionBinding binding,
            AdmissionAuthorityState authority,
            ReadyCommitToken token)
        {
            if (material == null) throw new ArgumentNullException(nameof(material));
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            if (authority == null) throw new ArgumentNullException(nameof(authority));
            if (token == null) throw new ArgumentNullException(nameof(token));
            CanonicalEpochGeneration generation =
                authority.Snapshot.Manifest.PrefixAnchor.CanonicalGeneration;
            // A fresh joiner is handed the snapshot's world and told to replay
            // the journal from that snapshot's prefix up to the host's current
            // head. Nothing sends it those frames -- there is no backlog path
            // on the host at all, only live publication -- so admitting across
            // a non-empty gap produces a client that loads the world, reaches
            // ReplayingTail, and waits forever. Measured on hardware: prefix at
            // frame 1, head at frame 305, and the join simply hung.
            //
            // Refusing says so instead. This does not close the gap -- the join
            // model has to recapture the snapshot at admission the way
            // RimWorld's Multiplayer does, so that a joiner starts from now
            // rather than from genesis -- but it turns an unexplained hang into
            // an answer.
            if (mode == AdmissionMode.Fresh)
            {
                JournalPrefixCommitment anchor =
                    authority.Snapshot.Manifest.PrefixAnchor.PrefixCommitment;
                JournalPrefixCommitment head = authority.JournalHead;
                if (anchor != null && head != null && !head.Equals(anchor))
                    throw Reject(
                        "the host cannot serve this joiner: its snapshot anchors at"
                        + " frame " + anchor.FrameOrdinal + "/seq"
                        + anchor.LastPublishedCommandSequence
                        + " while the journal head is at frame " + head.FrameOrdinal
                        + "/seq" + head.LastPublishedCommandSequence
                        + ", and no journal backlog is sent to joiners. Host a"
                        + " session and have the other player join before the"
                        + " world advances.");
            }
            ClientAppliedCheckpointIdentity checkpointIdentity =
                new ClientAppliedCheckpointIdentity(
                    material.Peer,
                    generation,
                    material.SnapshotTransfer.Manifest.SnapshotId,
                    material.SnapshotTransfer.Manifest.ProposalRegistryFingerprint,
                    material.SnapshotTransfer.Manifest.ExecutionRegistryFingerprint,
                    material.SnapshotTransfer.Manifest.PrefixAnchor.PrefixCommitment);
            ReconnectCredentialLineage lineage = mode == AdmissionMode.Reconnect
                ? material.CredentialLineage
                : null;
            var descriptor = new ClientRestoreDescriptor(
                mode,
                mode == AdmissionMode.Fresh
                    ? ClientRestoreSourceKind.AdmissionSnapshot
                    : ClientRestoreSourceKind.AppliedCheckpointStore,
                mode == AdmissionMode.Fresh
                    ? ClientRestoreExecutionKind.ColdNativeSnapshot
                    : ClientRestoreExecutionKind.LiveNativeRebind,
                checkpointIdentity,
                authority.JournalHead,
                lineage);
            return new ClientAdmission(
                mode,
                descriptor,
                material.Peer,
                generation,
                material.LeaseRevision,
                LeaseBinding.FromTrustedConnection(binding),
                material.ReadyBinding,
                material.WorldFenceId,
                material.SnapshotTransfer,
                material.AppliedReceipt,
                material.AppliedReceipt.RequiredJournalCommitment,
                authority.JournalHead,
                _ports.Capacities,
                token);
        }

        private static bool TailEquals(
            TailAcceptedCursor left,
            TailAcceptedCursor right)
            => left != null
                && right != null
                && left.Peer.Equals(right.Peer)
                && left.LeaseRevision == right.LeaseRevision
                && left.Commitment.Equals(right.Commitment);

        private static bool ReceiptEquals(
            AppliedSimulationReceipt left,
            AppliedSimulationReceipt right)
            => left != null
                && right != null
                && left.Peer.Equals(right.Peer)
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.CompletedTick == right.CompletedTick
                && left.LastExecutedSequence == right.LastExecutedSequence
                && left.StateHash.Equals(right.StateHash)
                && left.RequiredJournalCommitment.Equals(
                    right.RequiredJournalCommitment);

        private static InvalidOperationException Reject(string detail)
            => new InvalidOperationException(detail);
    }
}
