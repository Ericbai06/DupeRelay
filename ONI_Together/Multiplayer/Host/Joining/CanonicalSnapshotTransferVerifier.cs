using System;
using System.Globalization;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public sealed class CanonicalSnapshotTransferVerifier
        : ISnapshotTransferIdentitySource
    {
        public SnapshotTransferIdentity CreateExactTransfer(
            SealedCanonicalArtifact artifact)
        {
            if (artifact == null) throw new ArgumentNullException(nameof(artifact));
            if (!artifact.IsCurrent())
                throw new InvalidOperationException(
                    "Snapshot transfer requires the exact current sealed artifact.");
            CanonicalSnapshot snapshot = artifact.Snapshot;
            CanonicalSnapshotManifest manifest = snapshot.Manifest;
            ImmutableDigest manifestDigest = CreateManifestDigest(
                manifest,
                artifact.SnapshotGeneration);
            Diagnostics.ProductionLog.Log(
                "[snapshot-transfer] minting: manifestDigest="
                + manifestDigest.ToHex()
                + " gen=" + artifact.SnapshotGeneration.Value
                + " protocolVersion=" + manifest.ProtocolVersion
                + " nativeSave=" + manifest.NativeSaveDigest.ToHex()
                + " scheduler=" + manifest.SchedulerStateDigest.ToHex()
                + " random=" + manifest.RandomStateDigest.ToHex()
                + " entities=" + manifest.EntityAllocatorStateDigest.ToHex()
                + " lifecycle=" + manifest.LifecycleStateDigest.ToHex()
                + " seals=" + manifest.SemanticSealsDigest.ToHex()
                + " pending=" + manifest.PendingCommandsDigest.ToHex() + ".");
            var identity = new SnapshotManifestIdentity(
                manifest.SnapshotId,
                manifest.GameBuildId,
                artifact.SnapshotGeneration,
                manifest.PrefixAnchor.CanonicalGeneration,
                manifest.PrefixAnchor,
                manifest.ProposalRegistryFingerprint,
                manifest.RegistryFingerprint,
                manifestDigest);
            string transferId = string.Concat(
                "p13-transfer:",
                manifest.PrefixAnchor.CanonicalGeneration.Value.ToString(
                    CultureInfo.InvariantCulture),
                ":",
                manifestDigest.ToHex());
            ImmutableDigest transferDigest = CreateTransferDigest(
                manifest,
                artifact.SnapshotGeneration);
            return new SnapshotTransferIdentity(
                transferId,
                identity,
                transferDigest);
        }

        public bool IsExactTransfer(
            CanonicalSnapshot snapshot,
            SnapshotTransferIdentity transfer)
        {
            if (snapshot == null || transfer == null)
                return false;
            CanonicalSnapshotManifest manifest = snapshot.Manifest;
            SnapshotManifestIdentity identity = transfer.Manifest;
            ImmutableDigest manifestDigest = CreateManifestDigest(
                manifest,
                identity.SnapshotGeneration);
            string transferId = string.Concat(
                "p13-transfer:",
                manifest.PrefixAnchor.CanonicalGeneration.Value.ToString(
                    CultureInfo.InvariantCulture),
                ":",
                manifestDigest.ToHex());
            ImmutableDigest transferDigest = CreateTransferDigest(
                manifest,
                identity.SnapshotGeneration);
            return string.Equals(
                    identity.SnapshotId,
                    manifest.SnapshotId,
                    StringComparison.Ordinal)
                && string.Equals(
                    identity.GameBuildId,
                    manifest.GameBuildId,
                    StringComparison.Ordinal)
                && identity.CanonicalGeneration == manifest.PrefixAnchor.CanonicalGeneration
                && identity.PrefixAnchor.Equals(manifest.PrefixAnchor)
                && identity.ProposalRegistryFingerprint.Equals(manifest.ProposalRegistryFingerprint)
                && identity.ExecutionRegistryFingerprint.Equals(manifest.RegistryFingerprint)
                && identity.ManifestDigest.Equals(manifestDigest)
                && string.Equals(
                    transfer.TransferId,
                    transferId,
                    StringComparison.Ordinal)
                && transfer.TransferDigest.Equals(transferDigest);
        }

        private static ImmutableDigest CreateTransferDigest(
            CanonicalSnapshotManifest manifest,
            SnapshotGeneration snapshotGeneration)
        {
            ImmutableDigest manifestDigest = CreateManifestDigest(
                manifest,
                snapshotGeneration);
            string transferId = string.Concat(
                "p13-transfer:",
                manifest.PrefixAnchor.CanonicalGeneration.Value.ToString(
                    CultureInfo.InvariantCulture),
                ":",
                manifestDigest.ToHex());
            return StableFingerprint.FromOrderedValues(new[]
            {
                "p13.snapshot-transfer.v1",
                transferId,
                manifestDigest.ToHex(),
                manifest.NativeSaveDigest.ToHex(),
                snapshotGeneration.Value.ToString(CultureInfo.InvariantCulture),
                manifest.PrefixAnchor.PrefixCommitment.PrefixDigest.ToHex(),
                manifest.SchedulerStateDigest.ToHex(),
                manifest.RandomStateDigest.ToHex(),
                manifest.EntityAllocatorStateDigest.ToHex(),
                manifest.LifecycleStateDigest.ToHex(),
                manifest.SemanticSealsDigest.ToHex(),
                manifest.PendingCommandsDigest.ToHex()
            });
        }

        private static ImmutableDigest CreateManifestDigest(
            CanonicalSnapshotManifest manifest,
            SnapshotGeneration snapshotGeneration)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            CommandPrefixAnchor anchor = manifest.PrefixAnchor;
            JournalPrefixCommitment commitment = anchor.PrefixCommitment;
            return StableFingerprint.FromOrderedValues(new[]
            {
                "p13.snapshot-manifest.v1",
                manifest.SnapshotId,
                manifest.ProtocolVersion.ToString(CultureInfo.InvariantCulture),
                manifest.GameBuildId,
                snapshotGeneration.Value.ToString(CultureInfo.InvariantCulture),
                manifest.NativeSaveDigest.ToHex(),
                anchor.CanonicalGeneration.Value.ToString(CultureInfo.InvariantCulture),
                anchor.CutTick.ToString(CultureInfo.InvariantCulture),
                anchor.CutSequence.ToString(CultureInfo.InvariantCulture),
                anchor.MarkerOrdinal.ToString(CultureInfo.InvariantCulture),
                commitment.CanonicalGeneration.Value.ToString(
                    CultureInfo.InvariantCulture),
                commitment.FrameOrdinal.ToString(CultureInfo.InvariantCulture),
                commitment.LastPublishedCommandSequence.ToString(
                    CultureInfo.InvariantCulture),
                commitment.PrefixDigest.ToHex(),
                manifest.ProposalRegistryFingerprint.Hex,
                manifest.RegistryFingerprint.Hex,
                manifest.SchedulerStateDigest.ToHex(),
                manifest.RandomStateDigest.ToHex(),
                manifest.EntityAllocatorStateDigest.ToHex(),
                manifest.LifecycleStateDigest.ToHex(),
                manifest.SemanticSealsDigest.ToHex(),
                manifest.PendingCommandsDigest.ToHex()
            });
        }
    }
}
