using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public interface IP13HostGenerationAdmissionFactsSource
    {
        bool TryRead(
            CanonicalEpochGeneration canonicalGeneration,
            out P13HostGenerationAdmissionFacts facts);
    }

    public sealed class P13SealedHostGenerationEntropy
    {
        public const int Bytes = ImmutableDigest.Sha256Length;

        private readonly ImmutablePayload _sealedBytes;

        public P13SealedHostGenerationEntropy(ImmutablePayload sealedBytes)
        {
            if (sealedBytes == null || sealedBytes.Length != Bytes)
                throw new ArgumentException(
                    "Sealed host-generation entropy must be exactly 32 bytes.",
                    nameof(sealedBytes));
            _sealedBytes = new ImmutablePayload(sealedBytes.ToArray());
        }

        internal ImmutablePayload CaptureForIssuer()
            => new ImmutablePayload(_sealedBytes.ToArray());
    }

    public sealed class P13HostGenerationAdmissionFacts
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public P13SealedHostGenerationEntropy Entropy { get; }
        public ImmutableDigest SnapshotCutStateHash { get; }
        public P13SnapshotTransferIdentity SnapshotTransfer { get; }
        public P13SealedCanonicalArtifact PublishedArtifact { get; }
        public string WorldFenceId { get; }

        public P13HostGenerationAdmissionFacts(
            CanonicalEpochGeneration canonicalGeneration,
            P13FreshHostGenerationMaterial material,
            string worldFenceId)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            CanonicalGeneration = canonicalGeneration;
            if (material == null) throw new ArgumentNullException(nameof(material));
            Entropy = material.Entropy;
            SnapshotCutStateHash = material.SnapshotCutStateHash;
            SnapshotTransfer = material.Artifact.SnapshotTransfer;
            PublishedArtifact = material.Artifact.PublishedArtifact;
            if (SnapshotTransfer.Manifest.CanonicalGeneration != canonicalGeneration)
            {
                throw new ArgumentException(
                    "Snapshot transfer must retain the host generation.",
                    nameof(material));
            }
            WorldFenceId = P13SessionControlValues.RequireIdentity(
                worldFenceId,
                nameof(worldFenceId));
        }
    }

    public sealed class P13FreshHostArtifactMaterial
    {
        public P13SealedCanonicalArtifact PublishedArtifact { get; }
        public P13SnapshotTransferIdentity SnapshotTransfer { get; }
        public IP13SnapshotTransferVerifier SnapshotTransfers { get; }

        public P13FreshHostArtifactMaterial(
            P13SealedCanonicalArtifact publishedArtifact,
            P13SnapshotTransferIdentity snapshotTransfer,
            IP13SnapshotTransferVerifier snapshotTransfers)
        {
            PublishedArtifact = publishedArtifact
                ?? throw new ArgumentNullException(nameof(publishedArtifact));
            SnapshotTransfer = snapshotTransfer
                ?? throw new ArgumentNullException(nameof(snapshotTransfer));
            SnapshotTransfers = snapshotTransfers
                ?? throw new ArgumentNullException(nameof(snapshotTransfers));
        }
    }

    public sealed class P13FreshHostGenerationMaterial
    {
        public P13SealedHostGenerationEntropy Entropy { get; }
        public ImmutableDigest SnapshotCutStateHash { get; }
        public P13FreshHostArtifactMaterial Artifact { get; }

        public P13FreshHostGenerationMaterial(
            P13SealedHostGenerationEntropy entropy,
            ImmutableDigest snapshotCutStateHash,
            P13FreshHostArtifactMaterial artifact)
        {
            Entropy = entropy ?? throw new ArgumentNullException(nameof(entropy));
            SnapshotCutStateHash = snapshotCutStateHash
                ?? throw new ArgumentNullException(nameof(snapshotCutStateHash));
            Artifact = artifact ?? throw new ArgumentNullException(nameof(artifact));
        }
    }

    public sealed class P13HostGenerationAdmissionFactsSlot
        : IP13HostGenerationAdmissionFactsSource
    {
        private readonly object _gate = new object();
        private P13HostGenerationAdmissionFacts _facts;

        public void BindFreshGenesis(
            HostAuthoritySeed seed,
            HostAuthorityLifecycleBinding lifecycle,
            P13FreshHostGenerationMaterial material)
        {
            ValidateFreshGenesis(
                seed,
                lifecycle,
                material);
            lock (_gate)
            {
                if (_facts != null)
                {
                    throw new InvalidOperationException(
                        "P13 host-generation admission facts are already bound.");
                }
                _facts = new P13HostGenerationAdmissionFacts(
                    seed.Position.CanonicalGeneration,
                    material,
                    lifecycle.LifecycleBindingId);
            }
        }

        public bool TryRead(
            CanonicalEpochGeneration canonicalGeneration,
            out P13HostGenerationAdmissionFacts facts)
        {
            lock (_gate)
            {
                facts = _facts;
                return facts != null
                    && facts.CanonicalGeneration == canonicalGeneration;
            }
        }

        public void ClearAfterTerminalGeneration(
            HostAuthorityLifecycleBinding lifecycle)
        {
            if (lifecycle == null) throw new ArgumentNullException(nameof(lifecycle));
            lock (_gate)
            {
                if (_facts == null
                    || _facts.CanonicalGeneration != lifecycle.CanonicalGeneration
                    || !string.Equals(
                        _facts.WorldFenceId,
                        lifecycle.LifecycleBindingId,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "Only the active P13 host-generation facts may be cleared.");
                }
                _facts = null;
            }
        }

        private static void ValidateFreshGenesis(
            HostAuthoritySeed seed,
            HostAuthorityLifecycleBinding lifecycle,
            P13FreshHostGenerationMaterial material)
        {
            if (seed == null) throw new ArgumentNullException(nameof(seed));
            if (lifecycle == null) throw new ArgumentNullException(nameof(lifecycle));
            if (material == null) throw new ArgumentNullException(nameof(material));
            ValidateReceipt(seed, lifecycle, material);
            ValidateArtifact(seed, material);
        }

        private static void ValidateReceipt(
            HostAuthoritySeed seed,
            HostAuthorityLifecycleBinding lifecycle,
            P13FreshHostGenerationMaterial material)
        {
            CommandPrefixAnchor anchor = seed.Snapshot.Manifest.PrefixAnchor;
            AppliedSimulationReceipt receipt = seed.Position.HostAppliedReceipt;
            Require(lifecycle.CanonicalGeneration == seed.Position.CanonicalGeneration);
            Require(anchor.CanonicalGeneration == seed.Position.CanonicalGeneration);
            Require(receipt.CanonicalGeneration == seed.Position.CanonicalGeneration);
            Require(receipt.CompletedTick == anchor.CutTick);
            Require(receipt.LastExecutedSequence == anchor.CutSequence);
            Require(receipt.RequiredJournalCommitment.Equals(anchor.PrefixCommitment));
            Require(seed.CausallyCovers(receipt.RequiredJournalCommitment));
            Require(receipt.StateHash.Equals(material.SnapshotCutStateHash));
        }

        private static void ValidateArtifact(
            HostAuthoritySeed seed,
            P13FreshHostGenerationMaterial material)
        {
            P13FreshHostArtifactMaterial artifact = material.Artifact;
            P13SealedCanonicalArtifact publishedArtifact =
                artifact.PublishedArtifact;
            P13SnapshotTransferIdentity snapshotTransfer =
                artifact.SnapshotTransfer;
            Require(ReferenceEquals(publishedArtifact.Snapshot, seed.Snapshot));
            Require(publishedArtifact.IsCurrent());
            Require(publishedArtifact.SnapshotGeneration
                == snapshotTransfer.Manifest.SnapshotGeneration);
            Require(artifact.SnapshotTransfers.IsExactTransfer(
                seed.Snapshot,
                snapshotTransfer));
        }

        private static void Require(bool condition)
        {
            if (!condition)
                throw new ArgumentException(
                    "P13 admission facts must bind the exact fresh-genesis snapshot cut.");
        }
    }
}
