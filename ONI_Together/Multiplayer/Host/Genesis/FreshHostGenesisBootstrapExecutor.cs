using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Host.Simulation;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Host.Genesis
{
    public interface IFreshHostGenesisArtifactPort
    {
        P13SealedCanonicalArtifact CaptureAndPublish(
            CanonicalSnapshotCaptureRequest request,
            SnapshotGeneration snapshotGeneration);
    }

    public sealed class FreshHostGenesisExecutionPorts
    {
        public CanonicalControlExecutionSlot ControlSlot { get; }
        public IFreshHostGenesisArtifactPort Artifacts { get; }
        public IP13SnapshotTransferIdentitySource SnapshotTransfers { get; }
        public IFreshHostGenerationEntropySource Entropy { get; }

        public FreshHostGenesisExecutionPorts(
            CanonicalControlExecutionSlot controlSlot,
            FreshHostGenesisArtifactPorts artifactPorts)
        {
            ControlSlot = controlSlot
                ?? throw new ArgumentNullException(nameof(controlSlot));
            if (artifactPorts == null)
                throw new ArgumentNullException(nameof(artifactPorts));
            Artifacts = artifactPorts.Artifacts;
            SnapshotTransfers = artifactPorts.SnapshotTransfers;
            Entropy = artifactPorts.Entropy;
        }
    }

    public sealed class FreshHostGenesisArtifactPorts
    {
        public IFreshHostGenesisArtifactPort Artifacts { get; }
        public IP13SnapshotTransferIdentitySource SnapshotTransfers { get; }
        public IFreshHostGenerationEntropySource Entropy { get; }

        public FreshHostGenesisArtifactPorts(
            IFreshHostGenesisArtifactPort artifacts,
            IP13SnapshotTransferIdentitySource snapshotTransfers,
            IFreshHostGenerationEntropySource entropy)
        {
            Artifacts = artifacts ?? throw new ArgumentNullException(nameof(artifacts));
            SnapshotTransfers = snapshotTransfers
                ?? throw new ArgumentNullException(nameof(snapshotTransfers));
            Entropy = entropy ?? throw new ArgumentNullException(nameof(entropy));
        }
    }

    public sealed class FreshHostGenesisExecutionPreparation
    {
        internal GenerationSimulationAggregateOwner Owner { get; }
        internal FreshHostGenesisPreparation Genesis { get; }
        internal CanonicalNativeStepPlan NativeStepPlan { get; }

        internal FreshHostGenesisExecutionPreparation(
            GenerationSimulationAggregateOwner owner)
        {
            Owner = owner ?? throw new ArgumentNullException(nameof(owner));
            GenesisSimulationAggregate aggregate = owner.RequireFreshGenesis();
            Genesis = new FreshHostGenesisPreparation(
                aggregate.Origin);
            NativeStepPlan = aggregate.GenesisPlan;
        }
    }

    public sealed class FreshHostGenesisBootstrapExecutor
    {
        private readonly FreshHostGenesisExecutionPorts _ports;

        public FreshHostGenesisBootstrapExecutor(
            FreshHostGenesisExecutionPorts ports)
            => _ports = ports ?? throw new ArgumentNullException(nameof(ports));

        public FreshHostGenesisExecutionPreparation Prepare(
            GenerationSimulationAggregateOwner owner)
            => new FreshHostGenesisExecutionPreparation(owner);

        public FreshHostGenesisResult Execute(
            FreshHostGenesisExecutionPreparation preparation)
        {
            if (preparation == null)
                throw new ArgumentNullException(nameof(preparation));
            FreshHostGenesisOrigin origin = preparation.Genesis.Origin;
            FreshGenesisTickResult tick = ExecuteTick(preparation);
            ValidateTick(origin, preparation.NativeStepPlan, tick);
            return Publish(origin, tick);
        }

        private FreshGenesisTickResult ExecuteTick(
            FreshHostGenesisExecutionPreparation preparation)
        {
            FreshHostGenesisPreparation genesis = preparation.Genesis;
            FreshHostGenesisOrigin origin = genesis.Origin;
            FreshGenesisTickResult tick;
            FreshHostGenesisControlExecutionSink execution =
                genesis.ControlExecution;
            using (_ports.ControlSlot.BindTemporary(execution))
            {
                tick = preparation.Owner.FreshGenesisTickTransaction.Execute(
                    new FreshGenesisTickRequest(
                        origin.SnapshotId,
                        origin.GameBuildId,
                        origin.CanonicalGeneration,
                        origin.CutTick,
                        origin.InitialJournalCommitment,
                        preparation.NativeStepPlan));
            }
            FreshHostGenesisControlExecutionReceipt receipt =
                execution.CaptureReceipt();
            if (receipt?.Result.Succeeded != true)
                throw new InvalidOperationException(
                    "Fresh genesis registered ControlCut did not succeed.");
            RequireExecutionIdentity(receipt, tick);
            return tick;
        }

        private static void RequireExecutionIdentity(
            FreshHostGenesisControlExecutionReceipt receipt,
            FreshGenesisTickResult tick)
        {
            CanonicalControlExecutionIdentity execution = receipt.ExecutionIdentity;
            if (!receipt.CutIdentity.Equals(tick.CutIdentity)
                || execution == null
                || execution.CanonicalGeneration
                    != tick.CutIdentity.CanonicalGeneration
                || execution.Tick != tick.CutIdentity.CutTick
                || execution.Sequence != tick.CutIdentity.CutSequence
                || execution.Kind != CommandKind.ControlCut)
            {
                throw new InvalidOperationException(
                    "Fresh genesis ControlCut transition identity was not retained exactly.");
            }
        }

        private FreshHostGenesisResult Publish(
            FreshHostGenesisOrigin origin,
            FreshGenesisTickResult tick)
        {
            P13SealedCanonicalArtifact artifact = _ports.Artifacts.CaptureAndPublish(
                new CanonicalSnapshotCaptureRequest(
                    origin.SnapshotId,
                    origin.GameBuildId,
                    tick.CutAnchor,
                    origin.ProposalFingerprint,
                    origin.ExecutionFingerprint),
                origin.SnapshotGeneration);
            CanonicalSnapshot snapshot = artifact.Snapshot;
            ValidateSnapshot(snapshot, tick);
            var seed = new HostAuthoritySeed(
                snapshot,
                tick.Position,
                tick.CompletionHead,
                tick.CreateReplaySeed());
            P13SnapshotTransferIdentity transfer = _ports.SnapshotTransfers
                .CreateExactTransfer(artifact);
            var material = new P13FreshHostGenerationMaterial(
                _ports.Entropy.Create(),
                tick.TickCompletion.StateHash,
                new P13FreshHostArtifactMaterial(
                    artifact,
                    transfer,
                    _ports.SnapshotTransfers));
            return new FreshHostGenesisResult(
                seed,
                material,
                tick,
                origin.PreCutStateHash);
        }

        private static void ValidateTick(
            FreshHostGenesisOrigin origin,
            CanonicalNativeStepPlan nativeStepPlan,
            FreshGenesisTickResult tick)
        {
            Require(tick != null, "Fresh genesis transaction returned no result.");
            AuthorityFrame j1 = tick.TickStartEnvelope;
            AuthorityFrame j2 = tick.TickCompletionEnvelope;
            Require(j1 != null && j2 != null, "Fresh genesis J1/J2 frames are absent.");
            Require(ReferenceEquals(tick.TickStart.NativeStepPlan, nativeStepPlan),
                "Fresh genesis J1 must retain the exact canonical native plan.");
            ValidateCutIdentity(origin, tick);
            ValidateCompletion(origin, tick);
            ValidateRetainedTail(tick);
        }

        private static void ValidateCutIdentity(
            FreshHostGenesisOrigin origin,
            FreshGenesisTickResult tick)
        {
            AuthorityFrame j1 = tick.TickStartEnvelope;
            Require(tick.CutIdentity.CanonicalGeneration == origin.CanonicalGeneration,
                "Fresh genesis CUT generation diverges from its origin.");
            Require(tick.CutIdentity.CutTick == origin.CutTick,
                "Fresh genesis CUT tick diverges from its origin.");
            Require(ReferenceEquals(tick.CutCommandEnvelope, j1),
                "ControlCut must be embedded in J1 TickStart.");
            Require(j1.Kind == AuthorityFrameKind.TickStart,
                "Fresh genesis J1 must be TickStart.");
            Require(j1.FrameOrdinal
                    == checked(origin.InitialJournalCommitment.FrameOrdinal + 1),
                "Fresh genesis J1 must immediately follow J0.");
            Require(j1.Envelope.PriorJournalCommitment.Equals(
                    origin.InitialJournalCommitment),
                "Fresh genesis J1 must commit to exact J0.");
            Require(tick.CutIdentity.MarkerFrameOrdinal == j1.FrameOrdinal,
                "Fresh genesis CUT marker must identify J1.");
            Require(tick.CutAnchor.PrefixCommitment.Equals(j1.Commitment)
                    && tick.CutAnchor.MarkerOrdinal == j1.FrameOrdinal,
                "Fresh genesis snapshot anchor must equal J1.");
        }

        private static void ValidateCompletion(
            FreshHostGenesisOrigin origin,
            FreshGenesisTickResult tick)
        {
            AuthorityFrame j1 = tick.TickStartEnvelope;
            AuthorityFrame j2 = tick.TickCompletionEnvelope;
            Require(j2.Kind == AuthorityFrameKind.TickCompletion,
                "Fresh genesis J2 must be TickCompletion.");
            Require(j2.FrameOrdinal == checked(j1.FrameOrdinal + 1),
                "Fresh genesis J2 must immediately follow J1.");
            Require(j2.Envelope.PriorJournalCommitment.Equals(j1.Commitment),
                "Fresh genesis J2 must commit to exact J1.");
            Require(tick.TickCompletion.RequiredJournalCommitment.Equals(j1.Commitment),
                "Fresh genesis completion must require J1.");
            AppliedSimulationReceipt receipt = tick.HostAppliedReceipt;
            Require(receipt != null
                    && receipt.RequiredJournalCommitment.Equals(j1.Commitment),
                "Fresh genesis receipt must require J1.");
            Require(ReferenceEquals(tick.Position.HostAppliedReceipt, receipt),
                "Fresh genesis position must retain the exact receipt.");
            Require(tick.CompletionHead.Equals(j2.Commitment),
                "Fresh genesis journal head must equal J2.");
            Require(tick.TickCompletion.StateHash != null,
                "Fresh genesis J2 must retain the post-native state hash.");
        }

        private static void ValidateRetainedTail(
            FreshGenesisTickResult tick)
        {
            AuthorityFrame j2 = tick.TickCompletionEnvelope;
            Require(tick.RetainedTail.ExactEnvelopeBytes.Count == 1,
                "Fresh genesis marker-excluded tail must contain exactly J2.");
            Require(tick.RetainedTail.ExactEnvelopeBytes[0].Equals(j2.CanonicalBytes),
                "Fresh genesis retained J2 bytes differ from TickCompletion.");
        }

        private static void Require(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }

        private static void ValidateSnapshot(
            CanonicalSnapshot snapshot,
            FreshGenesisTickResult tick)
        {
            if (snapshot == null
                || !ReferenceEquals(snapshot.Manifest.PrefixAnchor, tick.CutAnchor)
                || !snapshot.Manifest.PrefixAnchor.Equals(tick.CutAnchor))
            {
                throw new InvalidOperationException(
                    "Fresh genesis capture did not publish the exact transaction anchor.");
            }
        }
    }
}
