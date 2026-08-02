using System;
using System.Text;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Session
{
    public static class P13SessionControlProtocol
    {
        public const int CurrentSchemaVersion = 3;
        public const int MaximumMessageBytes = 262144;
    }

    public enum P13SessionControlDiscriminant
    {
        Hello = 1,
        Admission = 2,
        Reconnect = 3
    }

    public interface IP13SessionControlMessage
    {
        P13SessionControlDiscriminant Discriminant { get; }
    }

    public sealed class P13FrozenManifest
    {
        public const int MaximumBytes = 262144;
        public ImmutablePayload Bytes { get; }
        public ImmutableDigest Digest => Bytes.Digest;

        public P13FrozenManifest(ImmutablePayload bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaximumBytes)
                throw new ArgumentException("A bounded frozen manifest is required.", nameof(bytes));
            Bytes = new ImmutablePayload(bytes.ToArray());
        }
    }

    public sealed class P13ClientHello : IP13SessionControlMessage
    {
        public int ProtocolVersion { get; }
        public string GameBuildId { get; }
        public ProposalRegistryFingerprint ProposalRegistryFingerprint { get; }
        public SyncRegistryFingerprint ExecutionRegistryFingerprint { get; }
        public P13FrozenManifest FrozenManifest { get; }
        public ReconnectCredentialProof ReconnectProof { get; }
        public P13SessionControlDiscriminant Discriminant
            => P13SessionControlDiscriminant.Hello;

        public P13ClientHello(
            int protocolVersion,
            string gameBuildId,
            ProposalRegistryFingerprint proposalRegistryFingerprint,
            SyncRegistryFingerprint executionRegistryFingerprint,
            P13FrozenManifest frozenManifest,
            ReconnectCredentialProof reconnectProof)
        {
            if (protocolVersion != ProtocolCompatibility.Current)
                throw new ArgumentOutOfRangeException(nameof(protocolVersion));
            ProtocolVersion = protocolVersion;
            GameBuildId = P13SessionControlValues.RequireIdentity(
                gameBuildId, nameof(gameBuildId));
            ProposalRegistryFingerprint = proposalRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(proposalRegistryFingerprint));
            ExecutionRegistryFingerprint = executionRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(executionRegistryFingerprint));
            FrozenManifest = frozenManifest
                ?? throw new ArgumentNullException(nameof(frozenManifest));
            ReconnectProof = reconnectProof
                ?? throw new ArgumentNullException(nameof(reconnectProof));
        }
    }

    public sealed class P13LeaseBinding : IEquatable<P13LeaseBinding>
    {
        public string LeaseBindingId { get; }
        public ConnectionGeneration ConnectionGeneration { get; }

        public P13LeaseBinding(
            string leaseBindingId,
            ConnectionGeneration connectionGeneration)
        {
            LeaseBindingId = P13SessionControlValues.RequireIdentity(
                leaseBindingId, nameof(leaseBindingId));
            if (connectionGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(connectionGeneration));
            ConnectionGeneration = connectionGeneration;
        }

        public static P13LeaseBinding FromTrustedConnection(ConnectionBinding binding)
        {
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            return new P13LeaseBinding(binding.BindingId, binding.ConnectionGeneration);
        }

        public bool Equals(P13LeaseBinding other)
            => other != null
                && ConnectionGeneration == other.ConnectionGeneration
                && string.Equals(LeaseBindingId, other.LeaseBindingId, StringComparison.Ordinal);
        public override bool Equals(object obj) => Equals(obj as P13LeaseBinding);
        public override int GetHashCode()
        {
            unchecked
            {
                return StringComparer.Ordinal.GetHashCode(LeaseBindingId) * 397
                    ^ ConnectionGeneration.GetHashCode();
            }
        }
    }

    public sealed class P13SnapshotManifestIdentity
    {
        public string SnapshotId { get; }
        public string GameBuildId { get; }
        public SnapshotGeneration SnapshotGeneration { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public CommandPrefixAnchor PrefixAnchor { get; }
        public ProposalRegistryFingerprint ProposalRegistryFingerprint { get; }
        public SyncRegistryFingerprint ExecutionRegistryFingerprint { get; }
        public ImmutableDigest ManifestDigest { get; }

        public P13SnapshotManifestIdentity(
            string snapshotId,
            string gameBuildId,
            SnapshotGeneration snapshotGeneration,
            CanonicalEpochGeneration canonicalGeneration,
            CommandPrefixAnchor prefixAnchor,
            ProposalRegistryFingerprint proposalRegistryFingerprint,
            SyncRegistryFingerprint executionRegistryFingerprint,
            ImmutableDigest manifestDigest)
        {
            SnapshotId = P13SessionControlValues.RequireIdentity(snapshotId, nameof(snapshotId));
            GameBuildId = P13SessionControlValues.RequireIdentity(gameBuildId, nameof(gameBuildId));
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            PrefixAnchor = prefixAnchor ?? throw new ArgumentNullException(nameof(prefixAnchor));
            if (PrefixAnchor.CanonicalGeneration != canonicalGeneration)
                throw new ArgumentException(
                    "Snapshot manifest anchor must retain the exact canonical generation.",
                    nameof(prefixAnchor));
            ProposalRegistryFingerprint = proposalRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(proposalRegistryFingerprint));
            ExecutionRegistryFingerprint = executionRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(executionRegistryFingerprint));
            ManifestDigest = manifestDigest ?? throw new ArgumentNullException(nameof(manifestDigest));
            SnapshotGeneration = snapshotGeneration;
            CanonicalGeneration = canonicalGeneration;
        }
    }

    public sealed class P13SnapshotTransferIdentity
    {
        public string TransferId { get; }
        public P13SnapshotManifestIdentity Manifest { get; }
        public ImmutableDigest TransferDigest { get; }

        public P13SnapshotTransferIdentity(
            string transferId,
            P13SnapshotManifestIdentity manifest,
            ImmutableDigest transferDigest)
        {
            TransferId = P13SessionControlValues.RequireIdentity(transferId, nameof(transferId));
            Manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
            TransferDigest = transferDigest ?? throw new ArgumentNullException(nameof(transferDigest));
        }
    }

    public sealed class P13SessionCapacities
    {
        public int MaximumAuthorityFrameBytes { get; }
        public int MaximumCommandBytes { get; }
        public int MaximumProposalBytes { get; }
        public int MaximumReadyHandoffBytes { get; }

        public P13SessionCapacities(
            int maximumAuthorityFrameBytes,
            int maximumCommandBytes,
            int maximumProposalBytes,
            int maximumReadyHandoffBytes)
        {
            MaximumAuthorityFrameBytes = P13SessionControlValues.RequireCapacity(
                maximumAuthorityFrameBytes, nameof(maximumAuthorityFrameBytes));
            MaximumCommandBytes = P13SessionControlValues.RequireCapacity(
                maximumCommandBytes, nameof(maximumCommandBytes));
            MaximumProposalBytes = P13SessionControlValues.RequireCapacity(
                maximumProposalBytes, nameof(maximumProposalBytes));
            MaximumReadyHandoffBytes = P13SessionControlValues.RequireCapacity(
                maximumReadyHandoffBytes, nameof(maximumReadyHandoffBytes));
        }
    }

    public sealed class P13ClientAdmission : IP13SessionControlMessage
    {
        public P13AdmissionMode Mode { get; }
        public P13ClientRestoreDescriptor RestoreDescriptor { get; }
        public LogicalPeerId Peer { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public P13LeaseBinding LeaseBinding { get; }
        public ReadyHandoffBinding ReadyBinding { get; }
        public string WorldFenceId { get; }
        public P13SnapshotTransferIdentity SnapshotTransfer { get; }
        public AppliedSimulationReceipt InitialReceipt { get; }
        public JournalPrefixCommitment InitialPrefix { get; }
        public JournalPrefixCommitment TailReplayTarget { get; }
        public P13SessionCapacities Capacities { get; }
        public ReadyCommitToken ReadyToken { get; }
        public P13SessionControlDiscriminant Discriminant
            => P13SessionControlDiscriminant.Admission;

        public P13ClientAdmission(
            P13AdmissionMode mode,
            P13ClientRestoreDescriptor restoreDescriptor,
            LogicalPeerId peer,
            CanonicalEpochGeneration canonicalGeneration,
            PeerLeaseRevision leaseRevision,
            P13LeaseBinding leaseBinding,
            ReadyHandoffBinding readyBinding,
            string worldFenceId,
            P13SnapshotTransferIdentity snapshotTransfer,
            AppliedSimulationReceipt initialReceipt,
            JournalPrefixCommitment initialPrefix,
            JournalPrefixCommitment tailReplayTarget,
            P13SessionCapacities capacities,
            ReadyCommitToken readyToken)
        {
            if (!Enum.IsDefined(typeof(P13AdmissionMode), mode))
                throw new ArgumentOutOfRangeException(nameof(mode));
            RestoreDescriptor = restoreDescriptor
                ?? throw new ArgumentNullException(nameof(restoreDescriptor));
            if (RestoreDescriptor.Mode != mode)
                throw new ArgumentException(
                    "Admission mode must equal the restore descriptor mode.",
                    nameof(restoreDescriptor));
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (leaseRevision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            LeaseBinding = leaseBinding ?? throw new ArgumentNullException(nameof(leaseBinding));
            ReadyBinding = readyBinding
                ?? throw new ArgumentNullException(nameof(readyBinding));
            WorldFenceId = P13SessionControlValues.RequireIdentity(
                worldFenceId,
                nameof(worldFenceId));
            SnapshotTransfer = snapshotTransfer
                ?? throw new ArgumentNullException(nameof(snapshotTransfer));
            InitialReceipt = initialReceipt ?? throw new ArgumentNullException(nameof(initialReceipt));
            InitialPrefix = initialPrefix ?? throw new ArgumentNullException(nameof(initialPrefix));
            TailReplayTarget = tailReplayTarget
                ?? throw new ArgumentNullException(nameof(tailReplayTarget));
            Capacities = capacities ?? throw new ArgumentNullException(nameof(capacities));
            ReadyToken = readyToken ?? throw new ArgumentNullException(nameof(readyToken));
            if (!Peer.Equals(InitialReceipt.Peer)
                || InitialReceipt.CanonicalGeneration != canonicalGeneration
                || InitialPrefix.CanonicalGeneration != canonicalGeneration
                || SnapshotTransfer.Manifest.CanonicalGeneration != canonicalGeneration
                || !ReadyBinding.LeaseBinding.Equals(LeaseBinding)
                || ReadyBinding.LeaseRevision != leaseRevision
                || !InitialPrefix.Equals(InitialReceipt.RequiredJournalCommitment))
                throw new ArgumentException(
                    "Admission must retain one exact peer, epoch, manifest, receipt, and prefix lineage.");
            ValidateTailReplayTarget(InitialPrefix, TailReplayTarget);
            CanonicalGeneration = canonicalGeneration;
            LeaseRevision = leaseRevision;
            Mode = mode;
            ValidateRestoreDescriptor();
        }

        private void ValidateRestoreDescriptor()
        {
            ClientAppliedCheckpointIdentity identity =
                RestoreDescriptor.ExpectedCheckpointIdentity;
            P13SnapshotManifestIdentity manifest = SnapshotTransfer.Manifest;
            if (!identity.Peer.Equals(Peer)
                || identity.CanonicalGeneration != CanonicalGeneration
                || !string.Equals(identity.SnapshotId, manifest.SnapshotId,
                    StringComparison.Ordinal)
                || !identity.ProposalRegistryFingerprint.Equals(
                    manifest.ProposalRegistryFingerprint)
                || !identity.RegistryFingerprint.Equals(
                    manifest.ExecutionRegistryFingerprint)
                || !identity.SnapshotCommitment.Equals(manifest.PrefixAnchor.PrefixCommitment)
                || !RestoreDescriptor.TailReplayTarget.Equals(TailReplayTarget))
                throw new ArgumentException(
                    "Admission restore descriptor diverges from the admission identity.",
                    nameof(RestoreDescriptor));
            bool coldSnapshot = RestoreDescriptor.SourceKind
                    == ClientRestoreSourceKind.AdmissionSnapshot
                && RestoreDescriptor.ExecutionKind
                    == ClientRestoreExecutionKind.ColdNativeSnapshot;
            if (coldSnapshot
                && (InitialReceipt.CompletedTick != manifest.PrefixAnchor.CutTick
                    || InitialReceipt.LastExecutedSequence
                        != manifest.PrefixAnchor.CutSequence
                    || !InitialReceipt.RequiredJournalCommitment.Equals(
                        manifest.PrefixAnchor.PrefixCommitment)
                    || !InitialPrefix.Equals(manifest.PrefixAnchor.PrefixCommitment)))
                throw new ArgumentException(
                    "Fresh admission must identify the exact snapshot cut.",
                    nameof(InitialReceipt));
            if (Mode == P13AdmissionMode.Reconnect
                && RestoreDescriptor.ReconnectCredentialLineage.LeaseRevision
                    != LeaseRevision)
                throw new ArgumentException(
                    "Reconnect restore lineage must identify the admitted lease revision.",
                    nameof(RestoreDescriptor));
        }

        private static void ValidateTailReplayTarget(
            JournalPrefixCommitment initialPrefix,
            JournalPrefixCommitment tailReplayTarget)
        {
            if (tailReplayTarget.CanonicalGeneration != initialPrefix.CanonicalGeneration
                || tailReplayTarget.FrameOrdinal < initialPrefix.FrameOrdinal
                || tailReplayTarget.LastPublishedCommandSequence
                    < initialPrefix.LastPublishedCommandSequence)
                throw new ArgumentException(
                    "Tail replay target must not precede the exact initial prefix.",
                    nameof(tailReplayTarget));
            if (tailReplayTarget.FrameOrdinal == initialPrefix.FrameOrdinal
                && !tailReplayTarget.Equals(initialPrefix))
                throw new ArgumentException(
                    "A same-ordinal tail replay target must equal the exact initial prefix.",
                    nameof(tailReplayTarget));
        }
    }

    public sealed class P13ClientReconnect : IP13SessionControlMessage
    {
        public LogicalPeerId Peer { get; }
        public P13LeaseBinding PreviousLeaseBinding { get; }
        public ReconnectCredentialProof CredentialProof { get; }
        public ReconnectCredentialLineage CredentialLineage { get; }
        public P13SessionControlDiscriminant Discriminant
            => P13SessionControlDiscriminant.Reconnect;

        public P13ClientReconnect(
            LogicalPeerId peer,
            P13LeaseBinding previousLeaseBinding,
            ReconnectCredentialProof credentialProof,
            ReconnectCredentialLineage credentialLineage)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            PreviousLeaseBinding = previousLeaseBinding
                ?? throw new ArgumentNullException(nameof(previousLeaseBinding));
            CredentialProof = credentialProof
                ?? throw new ArgumentNullException(nameof(credentialProof));
            CredentialLineage = credentialLineage
                ?? throw new ArgumentNullException(nameof(credentialLineage));
        }
    }

    internal static class P13SessionControlValues
    {
        internal const int MaximumIdentityBytes = 1024;
        internal const int MaximumControlBytes = 262144;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        internal static string RequireIdentity(string value, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(value) || Utf8.GetByteCount(value) > MaximumIdentityBytes)
                throw new ArgumentException("A bounded P13 session identity is required.", parameterName);
            foreach (char character in value)
                if (char.IsControl(character))
                    throw new ArgumentException("A P13 session identity cannot contain controls.", parameterName);
            return value;
        }

        internal static int RequireCapacity(int value, string parameterName)
        {
            if (value <= 0 || value > MaximumControlBytes)
                throw new ArgumentOutOfRangeException(parameterName);
            return value;
        }
    }
}
