using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Host.Joining
{
    internal sealed class SessionAdmissionService : ISessionAdmissionPort, IHostHelloPrevalidationPort
    {
        private readonly AuthorityTransactionGate _gate;
        private readonly HostAuthorityConfiguration _configuration;
        private readonly SessionAdmissionPorts _ports;
        private readonly HostPeerAuthorityLeaseLedger _leases;
        private readonly Func<AdmissionAuthorityState> _readAuthority;
        private readonly Func<JournalPrefixCommitment, bool> _containsCommitment;
        private readonly System.Action _ensureActive;

        internal SessionAdmissionService(
            AuthorityTransactionGate gate,
            HostAuthorityConfiguration configuration,
            SessionAdmissionPorts ports,
            HostPeerAuthorityLeaseLedger leases,
            Func<AdmissionAuthorityState> readAuthority,
            Func<JournalPrefixCommitment, bool> containsCommitment,
            System.Action ensureActive)
        {
            _gate = gate ?? throw new ArgumentNullException(nameof(gate));
            _configuration = configuration
                ?? throw new ArgumentNullException(nameof(configuration));
            _ports = ports ?? throw new ArgumentNullException(nameof(ports));
            _leases = leases ?? throw new ArgumentNullException(nameof(leases));
            _readAuthority = readAuthority
                ?? throw new ArgumentNullException(nameof(readAuthority));
            _containsCommitment = containsCommitment
                ?? throw new ArgumentNullException(nameof(containsCommitment));
            _ensureActive = ensureActive
                ?? throw new ArgumentNullException(nameof(ensureActive));
        }

        public string ValidateHelloForDeferral(ClientHello hello)
        {
            if (hello == null) return "admission hello is absent.";
            // This reads only frozen configuration and the lobby policy. In
            // particular it never reads/captures a snapshot or mints a lease.
            try { ValidateHello(hello); return null; }
            catch (InvalidOperationException error) { return error.Message; }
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
                ReleaseSupersededLease(material.Peer, binding);
                if (_leases.ContainsPeer(material.Peer))
                    throw Reject("Logical peer already has an active authority lease.");
                return AttachInitial(material, binding, authority);
            }
        }

        /// <summary>
        /// Drops a standing lease that this very connection has superseded.
        /// </summary>
        /// <remarks>
        /// A peer that leaves takes its carrier with it but left its lease
        /// behind, and the lease is what the next hello collides with, so
        /// returning to a host was impossible for the rest of its session.
        ///
        /// Connection generations are the proof, not a guess: the host's own
        /// allocator issues them, and the carrier registry only ever replaces a
        /// peer's carrier with one carrying a strictly greater generation. A
        /// hello arriving on a generation above the standing lease's therefore
        /// belongs to a connection that has already displaced it. Equal or
        /// lower stays refused -- that is a second live connection claiming a
        /// peer that is still here, which is the case the check was written for.
        /// </remarks>
        private void ReleaseSupersededLease(
            LogicalPeerId peer,
            ConnectionBinding binding)
        {
            if (!_leases.ContainsPeer(peer)) return;
            HostPeerAuthorityLease standing = _leases.Read(peer);
            if (standing.Binding == null
                || binding.ConnectionGeneration.Value
                    <= standing.Binding.ConnectionGeneration.Value)
                return;
            if (_leases.ReleasePeer(peer))
                Diagnostics.ProductionLog.Log(
                    "[session-control] released the superseded lease for peer "
                    + peer.Value + " (connection generation "
                    + standing.Binding.ConnectionGeneration.Value + " -> "
                    + binding.ConnectionGeneration.Value + ").");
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

        /// <summary>
        /// Everything a hello has to be right about before this host will mint
        /// it any admission material.
        /// </summary>
        /// <remarks>
        /// The lobby password is checked here, beside the frozen configuration,
        /// and nowhere else. Both are the same kind of fact -- something the
        /// joiner asserts that the host can verify from what it already holds
        /// -- and putting them on one path means there is no second gate to
        /// drift out of step with this one, and no transport that reaches
        /// admission without passing it. A refusal from here travels the
        /// existing fail-closed route: the exception becomes
        /// <see cref="Integration.Transport.SessionAdmissionDisposition.Rejected"/>,
        /// which the ingress answers with a refusal carrying this reason.
        /// </remarks>
        private void ValidateHello(ClientHello hello)
        {
            if (hello.ProtocolVersion != _configuration.ProtocolVersion)
                throw Reject(
                    "hello does not match the frozen host authority configuration: "
                    + "protocol version " + hello.ProtocolVersion
                    + " does not match this host's " + _configuration.ProtocolVersion + ".");
            if (!string.Equals(hello.GameBuildId, _configuration.GameBuildId,
                    StringComparison.Ordinal))
                throw Reject(
                    "hello does not match the frozen host authority configuration: "
                    + "game build " + hello.GameBuildId
                    + " does not match this host's " + _configuration.GameBuildId + ".");
            if (!hello.ProposalRegistryFingerprint.Equals(
                    _configuration.Proposals.Fingerprint))
                throw Reject(
                    "hello does not match the frozen host authority configuration: "
                    + "proposal registry fingerprint "
                    + hello.ProposalRegistryFingerprint.Digest.ToHex()
                    + " does not match this host's "
                    + _configuration.Proposals.Fingerprint.Digest.ToHex() + ".");
            if (!hello.ExecutionRegistryFingerprint.Equals(
                    _configuration.Registry.Fingerprint))
                throw Reject(
                    "hello does not match the frozen host authority configuration: "
                    + "execution registry fingerprint "
                    + hello.ExecutionRegistryFingerprint.Digest.ToHex()
                    + " does not match this host's "
                    + _configuration.Registry.Fingerprint.Digest.ToHex() + ".");
            if (!hello.FrozenManifest.Bytes.Equals(_ports.FrozenManifest.Bytes))
                throw Reject(
                    "hello does not match the frozen host authority configuration: "
                    + "frozen manifest " + hello.FrozenManifest.Digest.ToHex()
                    + " (" + hello.FrozenManifest.Bytes.Length + " bytes)"
                    + " does not match this host's "
                    + _ports.FrozenManifest.Digest.ToHex()
                    + " (" + _ports.FrozenManifest.Bytes.Length + " bytes)"
                    + "; compare the [frozen-manifest] line in both Player.log files.");
            if (!_ports.LobbyAccess.Accepts(hello.LobbyPassword))
                throw Reject(LobbyAccessPolicy.RefusalReason);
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
                || receipt.CanonicalGeneration
                    != authority.Snapshot.Manifest.PrefixAnchor.CanonicalGeneration
                || tail.CanonicalGeneration != receipt.CanonicalGeneration
                || receipt.CanonicalGeneration != authority.JournalHead.CanonicalGeneration
                || !tail.Equals(receipt.RequiredJournalCommitment)
                || tail.FrameOrdinal < receipt.RequiredJournalCommitment.FrameOrdinal
                || tail.LastPublishedCommandSequence < receipt.LastExecutedSequence)
                throw Reject("admission lease lineage is inconsistent.");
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
            // A fresh joiner's tail target is its own snapshot anchor, not the
            // host's head. The Ready contract leaves no choice: ReadyHandoffProof
            // ties its JournalCommitment to the applied receipt, AdmitCommitted
            // compares that same commitment against the client's receive cursor,
            // and a joiner cannot advance its applied receipt before it goes Live
            // -- the dispatch gate skips its simulation loop until then. So the
            // three can only agree where the cursor never moved, which is the
            // anchor. Journal the host published past the anchor reaches this
            // peer after its lease turns Live, as ordinary authority frames.
            JournalPrefixCommitment tailTarget =
                material.AppliedReceipt.RequiredJournalCommitment;
            ClientAppliedCheckpointIdentity checkpointIdentity =
                new ClientAppliedCheckpointIdentity(
                    material.Peer,
                    generation,
                    material.SnapshotTransfer.Manifest.SnapshotId,
                    material.SnapshotTransfer.Manifest.ProposalRegistryFingerprint,
                    material.SnapshotTransfer.Manifest.ExecutionRegistryFingerprint,
                    material.SnapshotTransfer.Manifest.PrefixAnchor.PrefixCommitment);
            var descriptor = new ClientRestoreDescriptor(
                mode,
                ClientRestoreSourceKind.AdmissionSnapshot,
                ClientRestoreExecutionKind.ColdNativeSnapshot,
                checkpointIdentity,
                tailTarget);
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
                tailTarget,
                _ports.Capacities,
                token);
        }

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
