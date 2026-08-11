using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public sealed partial class HostAuthorityAdmissionMaterialIssuer
        : IAuthorityAdmissionMaterialIssuer,
          ISnapshotTransferIdentitySource
    {
        private readonly object _gate = new object();
        private readonly IHostGenerationAdmissionFactsSource _generationFacts;
        private readonly CanonicalSnapshotTransferVerifier _snapshotTransfers;
        private readonly IHostAuthorityLifecycleBindingProjection _lifecycleBindings;
        private readonly HashSet<string> _reservedRotations =
            new HashSet<string>(StringComparer.Ordinal);
        private SnapshotTransferIdentity _freshGenesisTransfer;

        public HostAuthorityAdmissionMaterialIssuer(
            IHostGenerationAdmissionFactsSource generationFacts,
            CanonicalSnapshotTransferVerifier snapshotTransfers,
            IHostAuthorityLifecycleBindingProjection lifecycleBindings)
        {
            _generationFacts = generationFacts
                ?? throw new ArgumentNullException(nameof(generationFacts));
            _snapshotTransfers = snapshotTransfers
                ?? throw new ArgumentNullException(nameof(snapshotTransfers));
            _lifecycleBindings = lifecycleBindings
                ?? throw new ArgumentNullException(nameof(lifecycleBindings));
        }

        public bool TryIssueInitial(
            InitialPeerAdmissionRequest request,
            out PeerAdmissionMaterial material)
        {
            material = null;
            if (request == null) return false;
            try
            {
                if (!TryReadFacts(request.Authority, out HostGenerationAdmissionFacts facts))
                    return false;
                LogicalPeerId peer = new LogicalPeerId(
                    request.Binding.AuthenticatedSenderId);
                var revision = new PeerLeaseRevision(1);
                LeaseBinding leaseBinding = LeaseBinding
                    .FromTrustedConnection(request.Binding);
                ReconnectCredentialVerifier verifier = CreateVerifier(
                    request.Hello.ReconnectProof);
                ReconnectCredentialLineage lineage = CreateLineage(
                    facts, peer, request.Binding, revision, verifier);
                ReadyHandoffBinding ready = CreateReadyBinding(
                    facts, peer, request.Binding, revision, verifier, lineage);
                AppliedSimulationReceipt receipt = CreateSnapshotReceipt(
                    peer, request.Authority, facts);
                material = new PeerAdmissionMaterial(
                    peer,
                    revision,
                    ready,
                    facts.WorldFenceId,
                    verifier,
                    lineage,
                    // The cursor records what this peer has actually been
                    // given, which is the snapshot and nothing past it. Setting
                    // it to the head asserted a delivery that never happened
                    // and made the host resume from a frame the joiner had no
                    // way to reach.
                    new TailAcceptedCursor(
                        peer,
                        revision,
                        receipt.RequiredJournalCommitment),
                    receipt,
                    facts.SnapshotTransfer);
                return material.ReadyBinding.LeaseBinding.Equals(leaseBinding);
            }
            catch (ArgumentException)
            {
                material = null;
                return false;
            }
            catch (InvalidOperationException)
            {
                material = null;
                return false;
            }
        }

        public bool TryIssueReconnect(
            ReconnectPeerAdmissionRequest request,
            out PeerAdmissionMaterial material)
        {
            material = null;
            if (request == null) return false;
            try
            {
                HostPeerAuthorityLease lease = request.ReplacementLease;
                if (!TryReadFacts(
                        request.Authority,
                        out HostGenerationAdmissionFacts facts)
                    || lease.CredentialLineage.CanonicalGeneration
                        != facts.CanonicalGeneration
                    || !lease.ReadyBinding.LeaseBinding.Equals(
                        LeaseBinding.FromTrustedConnection(lease.Binding))
                    || !lease.Peer.Equals(lease.TailAccepted.Peer)
                    || !lease.Peer.Equals(lease.AppliedReceipt.Peer))
                {
                    return false;
                }
                material = new PeerAdmissionMaterial(
                    lease.Peer,
                    lease.LeaseRevision,
                    lease.ReadyBinding,
                    facts.WorldFenceId,
                    lease.CredentialVerifier,
                    lease.CredentialLineage,
                    lease.TailAccepted,
                    lease.AppliedReceipt,
                    facts.SnapshotTransfer);
                return true;
            }
            catch (ArgumentException)
            {
                material = null;
                return false;
            }
            catch (InvalidOperationException)
            {
                material = null;
                return false;
            }
        }

        public bool TryReserveRotation(
            ReconnectCredentialRotationRequest request,
            out IReconnectCredentialRotationReservation reservation)
        {
            reservation = null;
            if (request?.Claim == null || request.CurrentLease == null)
                return false;
            try
            {
                HostPeerAuthorityLease current = request.CurrentLease;
                ONI_Together.Multiplayer.Common.Control.ReconnectClaim claim = request.Claim;
                if (!claim.Peer.Equals(current.Peer)
                    || !claim.PreviousBinding.Equals(current.Binding)
                    || !claim.CredentialLineage.Equals(current.CredentialLineage)
                    || request.NextRevision.Value != current.LeaseRevision.Value + 1
                    || !VerifierMatches(
                        current.CredentialVerifier,
                        claim.CredentialProof)
                    || !TryReadFacts(
                        current.CredentialLineage.CanonicalGeneration,
                        out HostGenerationAdmissionFacts facts))
                {
                    return false;
                }
                ReconnectCredentialVerifier verifier = CreateVerifier(
                    claim.CredentialProof);
                ReconnectCredentialLineage lineage = CreateLineage(
                    facts,
                    current.Peer,
                    claim.ReplacementBinding,
                    request.NextRevision,
                    verifier);
                ReadyHandoffBinding ready = CreateReadyBinding(
                    facts,
                    current.Peer,
                    claim.ReplacementBinding,
                    request.NextRevision,
                    verifier,
                    lineage);
                string key = RotationKey(
                    current.Peer,
                    current.LeaseRevision,
                    request.NextRevision,
                    claim.ReplacementBinding);
                lock (_gate)
                {
                    if (!_reservedRotations.Add(key)) return false;
                }
                reservation = new RotationReservation(
                    this,
                    key,
                    new ReconnectCredentialRotation(
                        verifier,
                        lineage,
                        ready));
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        public ReadyCommitToken Issue(AdmissionReadyTokenRequest request)
        {
            PeerAdmissionMaterial material = request?.Material;
            if (material == null
                || !TryReadFacts(
                    material.CredentialLineage.CanonicalGeneration,
                    out HostGenerationAdmissionFacts facts)
                || !string.Equals(
                    material.WorldFenceId,
                    facts.WorldFenceId,
                    StringComparison.Ordinal))
            {
                return null;
            }
            return CreateToken(facts, new[]
            {
                "p13.admission-ready-token.v1",
                material.Peer.Value,
                Number(material.LeaseRevision.Value),
                material.ReadyBinding.LeaseBinding.LeaseBindingId,
                Number(material.ReadyBinding.LeaseBinding.ConnectionGeneration.Value),
                material.ReadyBinding.CapabilityId,
                material.ReadyBinding.BarrierOwnerId,
                material.ReadyBinding.TailOwnerId,
                material.CredentialVerifier.VerifierDigest.ToHex(),
                material.CredentialLineage.LineageDigest.ToHex(),
                material.TailAccepted.Commitment.PrefixDigest.ToHex(),
                material.AppliedReceipt.StateHash.ToHex(),
                material.SnapshotTransfer.TransferDigest.ToHex(),
                material.WorldFenceId
            });
        }

        public ReadyCommitToken Issue(
            ReadyHandoffProof proof,
            ReadyHandoffRevision revision)
        {
            if (proof == null || revision.Value <= 0
                || !TryReadFacts(
                    proof.AppliedReceipt.CanonicalGeneration,
                    out HostGenerationAdmissionFacts facts))
            {
                return null;
            }
            return CreateToken(facts, new[]
            {
                "p13.ready-commit-token.v1",
                proof.Peer.Value,
                proof.Binding.LeaseBinding.LeaseBindingId,
                Number(proof.Binding.LeaseBinding.ConnectionGeneration.Value),
                Number(proof.Binding.LeaseRevision.Value),
                proof.Binding.CapabilityId,
                proof.Binding.BarrierOwnerId,
                proof.Binding.TailOwnerId,
                proof.SnapshotId,
                Number(proof.AppliedReceipt.CompletedTick),
                Number(proof.AppliedReceipt.LastExecutedSequence),
                proof.AppliedReceipt.StateHash.ToHex(),
                proof.JournalCommitment.PrefixDigest.ToHex(),
                Number(revision.Value),
                facts.WorldFenceId
            });
        }

        private bool TryReadFacts(
            AdmissionAuthorityState authority,
            out HostGenerationAdmissionFacts facts)
        {
            facts = null;
            if (authority?.Snapshot?.Manifest?.PrefixAnchor == null)
                return false;
            CanonicalEpochGeneration generation = authority.Snapshot.Manifest
                .PrefixAnchor.CanonicalGeneration;
            if (!TryReadFacts(generation, out facts)
                || authority.JournalHead.CanonicalGeneration != generation
                || !authority.Snapshot.Manifest.PrefixAnchor.PrefixCommitment
                    .CanonicalGeneration.Equals(generation)
                || !_snapshotTransfers.IsExactTransfer(
                    authority.Snapshot,
                    facts.SnapshotTransfer))
            {
                facts = null;
                return false;
            }
            return true;
        }

        private bool TryReadFacts(
            CanonicalEpochGeneration generation,
            out HostGenerationAdmissionFacts facts)
        {
            facts = null;
            try
            {
                if (!_generationFacts.TryRead(generation, out facts)
                    || facts == null
                    || facts.CanonicalGeneration != generation)
                {
                    facts = null;
                    return false;
                }
                HostAuthorityLifecycleBinding lifecycle = _lifecycleBindings
                    .Require(generation);
                if (!string.Equals(
                        facts.WorldFenceId,
                        lifecycle.LifecycleBindingId,
                        StringComparison.Ordinal))
                {
                    facts = null;
                    return false;
                }
                return true;
            }
            catch (InvalidOperationException)
            {
                facts = null;
                return false;
            }
        }

        private static ReconnectCredentialVerifier CreateVerifier(
            ReconnectCredentialProof proof)
            => new ReconnectCredentialVerifier(
                proof?.OpaqueProof?.Digest
                ?? throw new ArgumentNullException(nameof(proof)));

        private static bool VerifierMatches(
            ReconnectCredentialVerifier verifier,
            ReconnectCredentialProof proof)
            => verifier != null
                && proof != null
                && verifier.VerifierDigest.Equals(proof.OpaqueProof.Digest);

        private static ReconnectCredentialLineage CreateLineage(
            HostGenerationAdmissionFacts facts,
            LogicalPeerId peer,
            ConnectionBinding binding,
            PeerLeaseRevision revision,
            ReconnectCredentialVerifier verifier)
        {
            return new ReconnectCredentialLineage(
                facts.CanonicalGeneration,
                revision,
                Seal(facts, new[]
                {
                    "p13.reconnect-lineage.v1",
                    peer.Value,
                    Number(revision.Value),
                    binding.BindingId,
                    Number(binding.ConnectionGeneration.Value),
                    binding.AuthenticatedSenderId,
                    verifier.VerifierDigest.ToHex(),
                    facts.WorldFenceId
                }));
        }

        private static ReadyHandoffBinding CreateReadyBinding(
            HostGenerationAdmissionFacts facts,
            LogicalPeerId peer,
            ConnectionBinding binding,
            PeerLeaseRevision revision,
            ReconnectCredentialVerifier verifier,
            ReconnectCredentialLineage lineage)
        {
            LeaseBinding lease = LeaseBinding.FromTrustedConnection(binding);
            string[] basis =
            {
                peer.Value,
                Number(revision.Value),
                lease.LeaseBindingId,
                Number(lease.ConnectionGeneration.Value),
                verifier.VerifierDigest.ToHex(),
                lineage.LineageDigest.ToHex(),
                facts.WorldFenceId
            };
            return new ReadyHandoffBinding(
                lease,
                revision,
                Identifier("p13-capability", facts, basis),
                Identifier("p13-barrier", facts, basis),
                Identifier("p13-tail", facts, basis));
        }

        private static AppliedSimulationReceipt CreateSnapshotReceipt(
            LogicalPeerId peer,
            AdmissionAuthorityState authority,
            HostGenerationAdmissionFacts facts)
        {
            CommandPrefixAnchor anchor = authority.Snapshot.Manifest.PrefixAnchor;
            return new AppliedSimulationReceipt(
                peer,
                anchor.CanonicalGeneration,
                anchor.CutTick,
                anchor.CutSequence,
                facts.SnapshotCutStateHash,
                anchor.PrefixCommitment);
        }

        private static ReadyCommitToken CreateToken(
            HostGenerationAdmissionFacts facts,
            string[] values)
            => new ReadyCommitToken(new ImmutablePayload(
                Seal(facts, values).ToArray()));

        private static string Identifier(
            string prefix,
            HostGenerationAdmissionFacts facts,
            string[] basis)
        {
            var values = new string[basis.Length + 1];
            values[0] = prefix;
            Array.Copy(basis, 0, values, 1, basis.Length);
            return prefix + ":" + Seal(facts, values).ToHex();
        }

        private static ImmutableDigest Seal(
            HostGenerationAdmissionFacts facts,
            string[] values)
        {
            if (facts == null) throw new ArgumentNullException(nameof(facts));
            if (values == null) throw new ArgumentNullException(nameof(values));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, new UTF8Encoding(false, true), true);
            writer.Write(values.Length);
            foreach (string value in values)
            {
                if (value == null)
                    throw new ArgumentException("Sealed  values cannot be null.", nameof(values));
                byte[] bytes = Encoding.UTF8.GetBytes(value);
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
            writer.Flush();
            using var hmac = new HMACSHA256(
                facts.Entropy.CaptureForIssuer().ToArray());
            return new ImmutableDigest(hmac.ComputeHash(stream.ToArray()));
        }

        private static string RotationKey(
            LogicalPeerId peer,
            PeerLeaseRevision current,
            PeerLeaseRevision next,
            ConnectionBinding replacement)
            => string.Concat(
                peer.Value,
                "\n",
                Number(current.Value),
                "\n",
                Number(next.Value),
                "\n",
                replacement.BindingId,
                "\n",
                Number(replacement.ConnectionGeneration.Value));

        private static string Number(long value)
            => value.ToString(CultureInfo.InvariantCulture);

        private void ReleaseRotation(string key)
        {
            lock (_gate) _reservedRotations.Remove(key);
        }

        private sealed class RotationReservation
            : IReconnectCredentialRotationReservation
        {
            private HostAuthorityAdmissionMaterialIssuer _owner;
            private readonly string _key;

            public ReconnectCredentialRotation Rotation { get; }

            internal RotationReservation(
                HostAuthorityAdmissionMaterialIssuer owner,
                string key,
                ReconnectCredentialRotation rotation)
            {
                _owner = owner ?? throw new ArgumentNullException(nameof(owner));
                _key = key ?? throw new ArgumentNullException(nameof(key));
                Rotation = rotation ?? throw new ArgumentNullException(nameof(rotation));
            }

            public void CommitAfterLedgerRebind() => Release();

            public void Abort() => Release();

            public void Dispose() => Release();

            private void Release()
            {
                HostAuthorityAdmissionMaterialIssuer owner = _owner;
                if (owner == null) return;
                _owner = null;
                owner.ReleaseRotation(_key);
            }
        }
    }
}
