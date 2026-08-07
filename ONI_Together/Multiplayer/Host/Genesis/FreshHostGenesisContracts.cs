using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Host.Simulation;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Host.Genesis
{
    public sealed class FreshHostGenesisOrigin
    {
        internal NativeWorldLoadCompletion NativeCompletion { get; }
        internal IHostWorldLoadCompletion HostCompletion { get; }
        internal CanonicalEpochGeneration CanonicalGeneration { get; }
        internal long CutTick { get; }
        internal SnapshotGeneration SnapshotGeneration { get; }
        internal JournalPrefixCommitment InitialJournalCommitment { get; }
        internal ImmutableDigest RootDigest { get; }
        internal ImmutableDigest PreCutStateHash { get; }
        internal string SnapshotId { get; }
        internal string GameBuildId { get; }
        internal ProposalRegistryFingerprint ProposalFingerprint { get; }
        internal SyncRegistryFingerprint ExecutionFingerprint { get; }

        private FreshHostGenesisOrigin(
            BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim,
            IHostWorldLoadCompletion hostCompletion,
            FreshHostGenesisOriginFacts facts)
        {
            if (claim == null) throw new ArgumentNullException(nameof(claim));
            NativeCompletion = claim.Completion;
            HostCompletion = hostCompletion
                ?? throw new ArgumentNullException(nameof(hostCompletion));
            if (facts == null) throw new ArgumentNullException(nameof(facts));
            CanonicalGeneration = facts.CanonicalGeneration;
            CutTick = facts.CutTick;
            SnapshotGeneration = facts.SnapshotGeneration;
            InitialJournalCommitment = facts.InitialJournalCommitment;
            RootDigest = facts.RootDigest;
            PreCutStateHash = facts.PreCutStateHash;
            SnapshotId = facts.SnapshotId;
            GameBuildId = facts.GameBuildId;
            ProposalFingerprint = facts.ProposalFingerprint;
            ExecutionFingerprint = facts.ExecutionFingerprint;
            ValidateLineage();
        }

        internal static FreshHostGenesisOrigin Create(
            BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim,
            IHostWorldLoadCompletion hostCompletion,
            FreshHostGenesisOriginFacts facts)
            => new FreshHostGenesisOrigin(claim, hostCompletion, facts);

        private void ValidateLineage()
        {
            WorldLoadCapability native = NativeCompletion.Capability;
            bool validShape = HostGenesisOriginRoles.IsHostGenesisOrigin(
                native.Role);
            if (validShape)
            {
                try
                {
                    HostGenesisOriginRoles.RequireConsistentNativeShape(
                        native.Role,
                        NativeCompletion.Request.Kind,
                        native.SnapshotGeneration.HasValue);
                }
                catch (ArgumentException)
                {
                    validShape = false;
                }
            }
            if (!validShape
                || HostCompletion.Role != native.Role
                || HostCompletion.OperationGeneration
                    != NativeCompletion.OperationGeneration
                || !HostCompletion.IsSameOperationAs(native)
                || (HostGenesisOriginRoles.RequiresSnapshotGeneration(
                        native.Role)
                    && native.SnapshotGeneration != SnapshotGeneration)
                || InitialJournalCommitment.CanonicalGeneration
                    != CanonicalGeneration
                || InitialJournalCommitment.FrameOrdinal < 0
                || InitialJournalCommitment.LastPublishedCommandSequence < 0)
            {
                throw new ArgumentException(
                    "Fresh-host genesis origin must retain one exact completed generated-world operation and initial journal frontier.");
            }
        }
    }

    public interface IFreshHostGenesisOriginSource
    {
        FreshHostGenesisOrigin Create(
            BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim,
            IHostWorldLoadCompletion hostCompletion);
    }

    public interface IFreshHostGenesisOriginFactsSource
    {
        FreshHostGenesisOriginFacts Capture(
            BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim,
            IHostWorldLoadCompletion hostCompletion);
    }

    public sealed class FreshHostGenesisOriginFacts
    {
        internal CanonicalEpochGeneration CanonicalGeneration
            => Lineage.CanonicalGeneration;
        internal long CutTick => Lineage.CutTick;
        internal SnapshotGeneration SnapshotGeneration
            => Lineage.SnapshotGeneration;
        internal JournalPrefixCommitment InitialJournalCommitment
            => State.InitialJournalCommitment;
        internal ImmutableDigest RootDigest => State.RootDigest;
        internal ImmutableDigest PreCutStateHash => State.PreCutStateHash;
        internal string SnapshotId => Artifact.SnapshotId;
        internal string GameBuildId => Artifact.GameBuildId;
        internal ProposalRegistryFingerprint ProposalFingerprint
            => Artifact.Catalogs.ProposalFingerprint;
        internal SyncRegistryFingerprint ExecutionFingerprint
            => Artifact.Catalogs.ExecutionFingerprint;

        public FreshHostGenesisLineageFacts Lineage { get; }
        public FreshHostGenesisStateFacts State { get; }
        public FreshHostGenesisArtifactFacts Artifact { get; }

        public FreshHostGenesisOriginFacts(
            FreshHostGenesisLineageFacts lineage,
            FreshHostGenesisStateFacts state,
            FreshHostGenesisArtifactFacts artifact)
        {
            Lineage = lineage ?? throw new ArgumentNullException(nameof(lineage));
            State = state ?? throw new ArgumentNullException(nameof(state));
            Artifact = artifact ?? throw new ArgumentNullException(nameof(artifact));
            if (InitialJournalCommitment.CanonicalGeneration
                    != CanonicalGeneration
                || !RootDigest.Equals(InitialJournalCommitment.PrefixDigest))
            {
                throw new ArgumentException(
                    "Fresh-host genesis facts must bind J0 to the exact root digest.",
                    nameof(state));
            }
        }
    }

    public sealed class FreshHostGenesisLineageFacts
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public SnapshotGeneration SnapshotGeneration { get; }
        public long CutTick { get; }

        public FreshHostGenesisLineageFacts(
            CanonicalEpochGeneration canonicalGeneration,
            SnapshotGeneration snapshotGeneration,
            long cutTick)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            if (cutTick <= 0) throw new ArgumentOutOfRangeException(nameof(cutTick));
            CanonicalGeneration = canonicalGeneration;
            SnapshotGeneration = snapshotGeneration;
            CutTick = cutTick;
        }
    }

    public sealed class FreshHostGenesisStateFacts
    {
        public JournalPrefixCommitment InitialJournalCommitment { get; }
        public ImmutableDigest RootDigest { get; }
        public ImmutableDigest PreCutStateHash { get; }

        public FreshHostGenesisStateFacts(
            JournalPrefixCommitment initialJournalCommitment,
            ImmutableDigest rootDigest,
            ImmutableDigest preCutStateHash)
        {
            InitialJournalCommitment = initialJournalCommitment
                ?? throw new ArgumentNullException(nameof(initialJournalCommitment));
            RootDigest = rootDigest ?? throw new ArgumentNullException(nameof(rootDigest));
            PreCutStateHash = preCutStateHash
                ?? throw new ArgumentNullException(nameof(preCutStateHash));
        }
    }

    public sealed class FreshHostGenesisCatalogFacts
    {
        public ProposalRegistryFingerprint ProposalFingerprint { get; }
        public SyncRegistryFingerprint ExecutionFingerprint { get; }

        public FreshHostGenesisCatalogFacts(
            ProposalRegistryFingerprint proposalFingerprint,
            SyncRegistryFingerprint executionFingerprint)
        {
            ProposalFingerprint = proposalFingerprint
                ?? throw new ArgumentNullException(nameof(proposalFingerprint));
            ExecutionFingerprint = executionFingerprint
                ?? throw new ArgumentNullException(nameof(executionFingerprint));
        }
    }

    public sealed class FreshHostGenesisArtifactFacts
    {
        public string SnapshotId { get; }
        public string GameBuildId { get; }
        public FreshHostGenesisCatalogFacts Catalogs { get; }

        public FreshHostGenesisArtifactFacts(
            string snapshotId,
            string gameBuildId,
            FreshHostGenesisCatalogFacts catalogs)
        {
            SnapshotId = CanonicalSnapshotCaptureRequest.RequireIdentity(
                snapshotId, nameof(snapshotId));
            GameBuildId = CanonicalSnapshotCaptureRequest.RequireIdentity(
                gameBuildId, nameof(gameBuildId));
            Catalogs = catalogs ?? throw new ArgumentNullException(nameof(catalogs));
        }
    }

    public sealed class FreshHostGenesisOriginSource
        : IFreshHostGenesisOriginSource
    {
        private readonly IFreshHostGenesisOriginFactsSource _facts;

        public FreshHostGenesisOriginSource(
            IFreshHostGenesisOriginFactsSource facts)
            => _facts = facts ?? throw new ArgumentNullException(nameof(facts));

        public FreshHostGenesisOrigin Create(
            BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim,
            IHostWorldLoadCompletion hostCompletion)
            => FreshHostGenesisOrigin.Create(
                claim,
                hostCompletion,
                _facts.Capture(claim, hostCompletion));
    }

    public sealed class FreshHostGenesisPreparation
    {
        internal FreshHostGenesisOrigin Origin { get; }
        internal FreshHostGenesisControlExecutionSink ControlExecution { get; }

        internal FreshHostGenesisPreparation(FreshHostGenesisOrigin origin)
        {
            Origin = origin ?? throw new ArgumentNullException(nameof(origin));
            ControlExecution = new FreshHostGenesisControlExecutionSink(origin);
        }
    }

    public sealed class FreshHostGenesisResult
    {
        public HostAuthoritySeed Seed { get; }
        public FreshHostGenerationMaterial GenerationMaterial { get; }
        public SealedHostGenerationEntropy Entropy { get; }
        public ImmutableDigest PreGenesisStateHash { get; }
        public ImmutableDigest SnapshotCutStateHash { get; }
        public SnapshotTransferIdentity SnapshotTransfer { get; }
        public SealedCanonicalArtifact PublishedArtifact { get; }
        public CanonicalTailRestoreState RetainedTail => Seed.PostCutTail;
        public TickStartFrame TickStart { get; }
        public ImmutablePayload TickStartEnvelopeBytes { get; }
        public TickCompletionFrame TickCompletion { get; }
        public ImmutablePayload TickCompletionEnvelopeBytes { get; }

        internal FreshHostGenesisResult(
            HostAuthoritySeed seed,
            FreshHostGenerationMaterial generationMaterial,
            FreshGenesisTickResult tick,
            ImmutableDigest preGenesisStateHash)
        {
            Seed = seed ?? throw new ArgumentNullException(nameof(seed));
            GenerationMaterial = generationMaterial
                ?? throw new ArgumentNullException(nameof(generationMaterial));
            Entropy = generationMaterial.Entropy;
            PreGenesisStateHash = preGenesisStateHash
                ?? throw new ArgumentNullException(nameof(preGenesisStateHash));
            SnapshotCutStateHash = generationMaterial.SnapshotCutStateHash;
            SnapshotTransfer = generationMaterial.Artifact.SnapshotTransfer;
            PublishedArtifact = generationMaterial.Artifact.PublishedArtifact;
            if (tick == null) throw new ArgumentNullException(nameof(tick));
            TickStart = tick.TickStart;
            TickStartEnvelopeBytes = new ImmutablePayload(
                tick.TickStartEnvelope.CanonicalBytes.ToArray());
            TickCompletion = tick.TickCompletion;
            TickCompletionEnvelopeBytes = new ImmutablePayload(
                tick.TickCompletionEnvelope.CanonicalBytes.ToArray());
            ValidateArtifactIdentity();
            ValidateTailIdentity();
        }

        private void ValidateArtifactIdentity()
        {
            Require(ReferenceEquals(
                SnapshotCutStateHash,
                TickCompletion.StateHash));
            Require(SnapshotCutStateHash.Equals(
                Seed.Position.HostAppliedReceipt.StateHash));
            Require(ReferenceEquals(PublishedArtifact.Snapshot, Seed.Snapshot));
            Require(PublishedArtifact.IsCurrent());
            Require(PublishedArtifact.SnapshotGeneration
                == SnapshotTransfer.Manifest.SnapshotGeneration);
            Require(ReferenceEquals(
                SnapshotTransfer.Manifest.PrefixAnchor,
                Seed.Snapshot.Manifest.PrefixAnchor));
            Require(string.Equals(
                SnapshotTransfer.Manifest.SnapshotId,
                Seed.Snapshot.Manifest.SnapshotId,
                StringComparison.Ordinal));
        }

        private void ValidateTailIdentity()
        {
            Require(RetainedTail.ExactEnvelopeBytes.Count == 1);
            Require(TickCompletionEnvelopeBytes.Equals(
                RetainedTail.ExactEnvelopeBytes[0]));
        }

        private static void Require(bool condition)
        {
            if (!condition)
                throw new ArgumentException(
                    "Fresh-host genesis result must retain the exact snapshot, receipt, transfer and marker-excluded J2 tail identity.");
        }
    }

    public interface IFreshHostGenerationEntropySource
    {
        SealedHostGenerationEntropy Create();
    }
}
