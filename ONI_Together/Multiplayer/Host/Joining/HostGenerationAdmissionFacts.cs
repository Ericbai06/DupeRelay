using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public interface IHostGenerationAdmissionFactsSource
    {
        bool TryRead(
            CanonicalEpochGeneration canonicalGeneration,
            out HostGenerationAdmissionFacts facts);

        /// <summary>
        /// Re-points the bound facts at a snapshot captured later in the same
        /// generation.
        /// </summary>
        void RebindRefreshedSnapshot(
            CanonicalEpochGeneration canonicalGeneration,
            ImmutableDigest snapshotCutStateHash,
            SnapshotTransferIdentity snapshotTransfer,
            SealedCanonicalArtifact publishedArtifact);
    }

    public sealed class SealedHostGenerationEntropy
    {
        public const int Bytes = ImmutableDigest.Sha256Length;

        private readonly ImmutablePayload _sealedBytes;

        public SealedHostGenerationEntropy(ImmutablePayload sealedBytes)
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

    public sealed class HostGenerationAdmissionFacts
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public SealedHostGenerationEntropy Entropy { get; }
        public ImmutableDigest SnapshotCutStateHash { get; }
        public SnapshotTransferIdentity SnapshotTransfer { get; }
        public SealedCanonicalArtifact PublishedArtifact { get; }
        public string WorldFenceId { get; }

        public HostGenerationAdmissionFacts(
            CanonicalEpochGeneration canonicalGeneration,
            FreshHostGenerationMaterial material,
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
            WorldFenceId = SessionControlValues.RequireIdentity(
                worldFenceId,
                nameof(worldFenceId));
        }

        internal HostGenerationAdmissionFacts(
            CanonicalEpochGeneration canonicalGeneration,
            SealedHostGenerationEntropy entropy,
            ImmutableDigest snapshotCutStateHash,
            SnapshotTransferIdentity snapshotTransfer,
            SealedCanonicalArtifact publishedArtifact,
            string worldFenceId)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            CanonicalGeneration = canonicalGeneration;
            Entropy = entropy ?? throw new ArgumentNullException(nameof(entropy));
            SnapshotCutStateHash = snapshotCutStateHash
                ?? throw new ArgumentNullException(nameof(snapshotCutStateHash));
            SnapshotTransfer = snapshotTransfer
                ?? throw new ArgumentNullException(nameof(snapshotTransfer));
            PublishedArtifact = publishedArtifact
                ?? throw new ArgumentNullException(nameof(publishedArtifact));
            if (SnapshotTransfer.Manifest.CanonicalGeneration != canonicalGeneration)
            {
                throw new ArgumentException(
                    "Snapshot transfer must retain the host generation.",
                    nameof(snapshotTransfer));
            }
            WorldFenceId = SessionControlValues.RequireIdentity(
                worldFenceId,
                nameof(worldFenceId));
        }
    }

    public sealed class FreshHostArtifactMaterial
    {
        public SealedCanonicalArtifact PublishedArtifact { get; }
        public SnapshotTransferIdentity SnapshotTransfer { get; }
        public ISnapshotTransferVerifier SnapshotTransfers { get; }

        public FreshHostArtifactMaterial(
            SealedCanonicalArtifact publishedArtifact,
            SnapshotTransferIdentity snapshotTransfer,
            ISnapshotTransferVerifier snapshotTransfers)
        {
            PublishedArtifact = publishedArtifact
                ?? throw new ArgumentNullException(nameof(publishedArtifact));
            SnapshotTransfer = snapshotTransfer
                ?? throw new ArgumentNullException(nameof(snapshotTransfer));
            SnapshotTransfers = snapshotTransfers
                ?? throw new ArgumentNullException(nameof(snapshotTransfers));
        }
    }

    public sealed class FreshHostGenerationMaterial
    {
        public SealedHostGenerationEntropy Entropy { get; }
        public ImmutableDigest SnapshotCutStateHash { get; }
        public FreshHostArtifactMaterial Artifact { get; }

        public FreshHostGenerationMaterial(
            SealedHostGenerationEntropy entropy,
            ImmutableDigest snapshotCutStateHash,
            FreshHostArtifactMaterial artifact)
        {
            Entropy = entropy ?? throw new ArgumentNullException(nameof(entropy));
            SnapshotCutStateHash = snapshotCutStateHash
                ?? throw new ArgumentNullException(nameof(snapshotCutStateHash));
            Artifact = artifact ?? throw new ArgumentNullException(nameof(artifact));
        }
    }

    public sealed class HostGenerationAdmissionFactsSlot
        : IHostGenerationAdmissionFactsSource
    {
        private readonly object _gate = new object();
        private HostGenerationAdmissionFacts _facts;

        public void BindFreshGenesis(
            HostAuthoritySeed seed,
            HostAuthorityLifecycleBinding lifecycle,
            FreshHostGenerationMaterial material)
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
                        "host-generation admission facts are already bound.");
                }
                _facts = new HostGenerationAdmissionFacts(
                    seed.Position.CanonicalGeneration,
                    material,
                    lifecycle.LifecycleBindingId);
            }
        }

        /// <summary>
        /// Re-points the bound facts at a snapshot captured later in the same
        /// generation, keeping the sealed entropy and world fence.
        /// </summary>
        /// <remarks>
        /// The facts were bound once, at genesis, because the snapshot was.
        /// Serving a joiner the state the host is actually in means re-cutting
        /// that snapshot, and the transfer identity and cut state hash move
        /// with it. The entropy must not: it seals every token and identifier
        /// this generation has already issued.
        /// </remarks>
        public void RebindRefreshedSnapshot(
            CanonicalEpochGeneration canonicalGeneration,
            ImmutableDigest snapshotCutStateHash,
            SnapshotTransferIdentity snapshotTransfer,
            SealedCanonicalArtifact publishedArtifact)
        {
            if (snapshotCutStateHash == null)
                throw new ArgumentNullException(nameof(snapshotCutStateHash));
            if (snapshotTransfer == null)
                throw new ArgumentNullException(nameof(snapshotTransfer));
            if (publishedArtifact == null)
                throw new ArgumentNullException(nameof(publishedArtifact));
            lock (_gate)
            {
                if (_facts == null
                    || _facts.CanonicalGeneration != canonicalGeneration)
                    throw new InvalidOperationException(
                        "host-generation admission facts are not bound to this"
                        + " canonical generation.");
                _facts = new HostGenerationAdmissionFacts(
                    canonicalGeneration,
                    _facts.Entropy,
                    snapshotCutStateHash,
                    snapshotTransfer,
                    publishedArtifact,
                    _facts.WorldFenceId);
            }
        }

        public bool TryRead(
            CanonicalEpochGeneration canonicalGeneration,
            out HostGenerationAdmissionFacts facts)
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
                        "Only the active  host-generation facts may be cleared.");
                }
                _facts = null;
            }
        }

        private static void ValidateFreshGenesis(
            HostAuthoritySeed seed,
            HostAuthorityLifecycleBinding lifecycle,
            FreshHostGenerationMaterial material)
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
            FreshHostGenerationMaterial material)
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
            FreshHostGenerationMaterial material)
        {
            FreshHostArtifactMaterial artifact = material.Artifact;
            SealedCanonicalArtifact publishedArtifact =
                artifact.PublishedArtifact;
            SnapshotTransferIdentity snapshotTransfer =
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
                    "admission facts must bind the exact fresh-genesis snapshot cut.");
        }
    }
}
