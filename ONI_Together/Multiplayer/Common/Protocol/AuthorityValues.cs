using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Protocol
{
    public sealed class TickStartFrame
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long Tick { get; }
        public long ExecutableThroughSequence { get; }
        public int SchedulerVersion { get; }
        public int RandomAlgorithmVersion { get; }
        public CanonicalNativeStepPlan NativeStepPlan { get; }

        public TickStartFrame(
            CanonicalEpochGeneration canonicalGeneration,
            long tick,
            long executableThroughSequence,
            int schedulerVersion,
            int randomAlgorithmVersion,
            CanonicalNativeStepPlan nativeStepPlan)
        {
            ValidateTickFrame(canonicalGeneration, tick, executableThroughSequence,
                schedulerVersion, randomAlgorithmVersion);
            CanonicalGeneration = canonicalGeneration;
            Tick = tick;
            ExecutableThroughSequence = executableThroughSequence;
            SchedulerVersion = schedulerVersion;
            RandomAlgorithmVersion = randomAlgorithmVersion;
            NativeStepPlan = nativeStepPlan
                ?? throw new ArgumentNullException(nameof(nativeStepPlan));
        }

        internal static void ValidateTickFrame(
            CanonicalEpochGeneration generation,
            long tick,
            long sequence,
            int schedulerVersion,
            int randomVersion)
        {
            if (generation.Value <= 0) throw new ArgumentOutOfRangeException(nameof(generation));
            if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
            if (sequence < 0) throw new ArgumentOutOfRangeException(nameof(sequence));
            if (schedulerVersion <= 0) throw new ArgumentOutOfRangeException(nameof(schedulerVersion));
            if (randomVersion <= 0) throw new ArgumentOutOfRangeException(nameof(randomVersion));
        }
    }

    public sealed class CanonicalNativeStepPlan : IEquatable<CanonicalNativeStepPlan>
    {
        /// <summary>
        /// The largest delta a canonical native step can carry. Vanilla
        /// Game.SimEveryTick opens with dt = Mathf.Min(dt, 0.2f), so no real
        /// step ever advances the sim by more than this no matter how long the
        /// frame took. A plan is a promise about the step the base game takes,
        /// so it is bounded by the base game's own clamp.
        /// </summary>
        public const float MaximumDeltaTime = 0.2f;

        public int SchemaVersion { get; }
        public float DeltaTime { get; }

        public CanonicalNativeStepPlan(int schemaVersion, float deltaTime)
        {
            if (schemaVersion <= 0)
                throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime)
                || deltaTime <= 0f || deltaTime > MaximumDeltaTime)
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            SchemaVersion = schemaVersion;
            DeltaTime = deltaTime;
        }

        public bool Equals(CanonicalNativeStepPlan other)
            => other != null
                && SchemaVersion == other.SchemaVersion
                && FloatBits(DeltaTime) == FloatBits(other.DeltaTime);

        public override bool Equals(object obj)
            => Equals(obj as CanonicalNativeStepPlan);

        public override int GetHashCode()
        {
            unchecked
            {
                return SchemaVersion * 397
                    ^ FloatBits(DeltaTime);
            }
        }

        private static int FloatBits(float value)
            => BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
    }

    public sealed class TickCompletionFrame
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long Tick { get; }
        public long LastExecutedSequence { get; }
        public ImmutableDigest StateHash { get; }
        public JournalPrefixCommitment RequiredJournalCommitment { get; }
        public int SchedulerVersion { get; }
        public int RandomAlgorithmVersion { get; }
        public StateHashSeal CorrectionSeal { get; }

        public TickCompletionFrame(
            CanonicalEpochGeneration canonicalGeneration,
            long tick,
            long lastExecutedSequence,
            ImmutableDigest stateHash,
            JournalPrefixCommitment requiredJournalCommitment,
            int schedulerVersion,
            int randomAlgorithmVersion,
            StateHashSeal correctionSeal = null)
        {
            TickStartFrame.ValidateTickFrame(canonicalGeneration, tick, lastExecutedSequence,
                schedulerVersion, randomAlgorithmVersion);
            RequiredJournalCommitment = requiredJournalCommitment
                ?? throw new ArgumentNullException(nameof(requiredJournalCommitment));
            if (requiredJournalCommitment.CanonicalGeneration != canonicalGeneration
                || requiredJournalCommitment.LastPublishedCommandSequence < lastExecutedSequence)
                throw new ArgumentException(
                    "Tick completion must bind a covering journal commitment.",
                    nameof(requiredJournalCommitment));
            CanonicalGeneration = canonicalGeneration;
            Tick = tick;
            LastExecutedSequence = lastExecutedSequence;
            StateHash = stateHash ?? throw new ArgumentNullException(nameof(stateHash));
            if (correctionSeal != null && (correctionSeal.CanonicalGeneration != canonicalGeneration
                || correctionSeal.Tick != tick || correctionSeal.LastExecutedSequence != lastExecutedSequence
                || correctionSeal.Phase != StateHashSealPhase.PostExecution
                || !correctionSeal.CombinedDigest.Equals(stateHash)))
                throw new ArgumentException("Correction seal must identify the exact completion.", nameof(correctionSeal));
            CorrectionSeal = correctionSeal;
            SchedulerVersion = schedulerVersion;
            RandomAlgorithmVersion = randomAlgorithmVersion;
        }
    }

    public sealed class JournalPrefixCommitment : IEquatable<JournalPrefixCommitment>
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long FrameOrdinal { get; }
        public long LastPublishedCommandSequence { get; }
        public ImmutableDigest PrefixDigest { get; }

        public JournalPrefixCommitment(
            CanonicalEpochGeneration canonicalGeneration,
            long frameOrdinal,
            long lastPublishedCommandSequence,
            ImmutableDigest prefixDigest)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (frameOrdinal < 0) throw new ArgumentOutOfRangeException(nameof(frameOrdinal));
            if (lastPublishedCommandSequence < 0)
                throw new ArgumentOutOfRangeException(nameof(lastPublishedCommandSequence));
            CanonicalGeneration = canonicalGeneration;
            FrameOrdinal = frameOrdinal;
            LastPublishedCommandSequence = lastPublishedCommandSequence;
            PrefixDigest = prefixDigest ?? throw new ArgumentNullException(nameof(prefixDigest));
        }

        internal JournalPrefixCommitment AdvanceFromCanonicalEnvelope(
            long frameOrdinal,
            long lastPublishedCommandSequence,
            byte[] canonicalFrame)
        {
            if (frameOrdinal != FrameOrdinal + 1)
                throw new InvalidOperationException("A journal commitment advances by one frame.");
            if (lastPublishedCommandSequence < LastPublishedCommandSequence)
                throw new InvalidOperationException("Published command sequence cannot move backwards.");
            if (canonicalFrame == null || canonicalFrame.Length == 0)
                throw new ArgumentException("A canonical frame is required.", nameof(canonicalFrame));
            return new JournalPrefixCommitment(CanonicalGeneration, frameOrdinal,
                lastPublishedCommandSequence, StableDigest.Extend(PrefixDigest, canonicalFrame));
        }

        public void RequireExactIdentity(JournalPrefixCommitment expected)
        {
            if (expected == null || !Equals(expected))
                throw new InvalidOperationException("Journal prefix commitment identity does not match.");
        }

        public bool Equals(JournalPrefixCommitment other)
            => other != null
                && CanonicalGeneration == other.CanonicalGeneration
                && FrameOrdinal == other.FrameOrdinal
                && LastPublishedCommandSequence == other.LastPublishedCommandSequence
                && PrefixDigest.Equals(other.PrefixDigest);

        public override bool Equals(object obj) => Equals(obj as JournalPrefixCommitment);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = CanonicalGeneration.GetHashCode();
                hash = hash * 397 ^ FrameOrdinal.GetHashCode();
                hash = hash * 397 ^ LastPublishedCommandSequence.GetHashCode();
                return hash * 397 ^ PrefixDigest.GetHashCode();
            }
        }
    }

    public sealed class TailAcceptedCursor
    {
        public LogicalPeerId Peer { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public JournalPrefixCommitment Commitment { get; }

        public TailAcceptedCursor(
            LogicalPeerId peer,
            PeerLeaseRevision leaseRevision,
            JournalPrefixCommitment commitment)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            if (leaseRevision.Value <= 0) throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            Commitment = commitment ?? throw new ArgumentNullException(nameof(commitment));
            LeaseRevision = leaseRevision;
        }
    }

    public sealed class AppliedSimulationReceipt
    {
        public LogicalPeerId Peer { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long CompletedTick { get; }
        public long LastExecutedSequence { get; }
        public ImmutableDigest StateHash { get; }
        public JournalPrefixCommitment RequiredJournalCommitment { get; }

        public AppliedSimulationReceipt(
            LogicalPeerId peer,
            CanonicalEpochGeneration canonicalGeneration,
            long completedTick,
            long lastExecutedSequence,
            ImmutableDigest stateHash,
            JournalPrefixCommitment requiredJournalCommitment)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (completedTick < 0) throw new ArgumentOutOfRangeException(nameof(completedTick));
            if (lastExecutedSequence < 0)
                throw new ArgumentOutOfRangeException(nameof(lastExecutedSequence));
            RequiredJournalCommitment = requiredJournalCommitment
                ?? throw new ArgumentNullException(nameof(requiredJournalCommitment));
            if (requiredJournalCommitment.CanonicalGeneration != canonicalGeneration
                || requiredJournalCommitment.LastPublishedCommandSequence < lastExecutedSequence)
                throw new ArgumentException(
                    "Applied receipt must bind a covering journal commitment.",
                    nameof(requiredJournalCommitment));
            CanonicalGeneration = canonicalGeneration;
            CompletedTick = completedTick;
            LastExecutedSequence = lastExecutedSequence;
            StateHash = stateHash ?? throw new ArgumentNullException(nameof(stateHash));
        }

        internal static bool Matches(AppliedSimulationReceipt left, AppliedSimulationReceipt right)
            => left != null && right != null
                && left.Peer.Equals(right.Peer)
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.CompletedTick == right.CompletedTick
                && left.LastExecutedSequence == right.LastExecutedSequence
                && left.StateHash.Equals(right.StateHash)
                && left.RequiredJournalCommitment.Equals(right.RequiredJournalCommitment);
    }

    public sealed class AuthorityFrame
    {
        public CanonicalAuthorityEnvelope Envelope { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long FrameOrdinal { get; }
        public AuthorityFrameKind Kind { get; }
        public ImmutablePayload CanonicalBytes { get; }
        public ImmutableDigest FrameDigest => CanonicalBytes.Digest;
        public JournalPrefixCommitment Commitment { get; }

        public AuthorityFrame(
            CanonicalAuthorityEnvelope envelope,
            ImmutablePayload canonicalEnvelopeBytes,
            JournalPrefixCommitment commitment)
        {
            Envelope = envelope ?? throw new ArgumentNullException(nameof(envelope));
            if (canonicalEnvelopeBytes == null || canonicalEnvelopeBytes.Length == 0)
                throw new ArgumentException(
                    "Exact canonical envelope bytes are required.",
                    nameof(canonicalEnvelopeBytes));
            if (commitment == null)
                throw new ArgumentNullException(nameof(commitment));

            ImmutablePayload expectedBytes = envelope.GetCanonicalBytes();
            if (!expectedBytes.Equals(canonicalEnvelopeBytes))
                throw new ArgumentException(
                    "Authority frame bytes do not exactly encode the supplied envelope.",
                    nameof(canonicalEnvelopeBytes));

            JournalPrefixCommitment expectedCommitment = JournalCommitmentCodec.Append(envelope);
            if (!expectedCommitment.Equals(commitment))
                throw new ArgumentException(
                    "Authority frame commitment does not exactly append the supplied envelope.",
                    nameof(commitment));

            CanonicalGeneration = envelope.CanonicalGeneration;
            FrameOrdinal = envelope.FrameOrdinal;
            Kind = envelope.Kind;
            // Retain the validated canonical cache, avoiding a second retained
            // buffer when network/restore bytes were independently allocated.
            CanonicalBytes = expectedBytes;
            Commitment = expectedCommitment;
        }
    }
}
