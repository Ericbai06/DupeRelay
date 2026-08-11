using System;
using System.Threading;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.GameBridge.Simulation
{
    public sealed class PreGenerationNativeTickFacts
    {
        public const int SchemaVersion = 1;

        public NativeWorldLoadCompletion WorldCompletion { get; }
        public WorldLoadOperationGeneration WorldLoadGeneration
            => WorldCompletion.OperationGeneration;
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long CutTick { get; }
        public long NativeInvocationOrdinal { get; }
        public float DeltaTime { get; }
        public string NativeTimingAbiFingerprint { get; }
        public ImmutableDigest SourceFingerprint { get; }

        internal PreGenerationNativeTickFacts(
            NativeWorldLoadCompletion worldCompletion,
            CanonicalEpochGeneration canonicalGeneration,
            long cutTick,
            long nativeInvocationOrdinal,
            float deltaTime,
            string nativeTimingAbiFingerprint,
            ImmutableDigest sourceFingerprint)
        {
            WorldCompletion = worldCompletion
                ?? throw new ArgumentNullException(nameof(worldCompletion));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (cutTick < 0)
                throw new ArgumentOutOfRangeException(nameof(cutTick));
            if (nativeInvocationOrdinal <= 0)
                throw new ArgumentOutOfRangeException(nameof(nativeInvocationOrdinal));
            if (!IsPositiveFinite(deltaTime))
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            if (string.IsNullOrWhiteSpace(nativeTimingAbiFingerprint))
                throw new ArgumentException(
                    "Native timing ABI fingerprint is required.",
                    nameof(nativeTimingAbiFingerprint));
            CanonicalGeneration = canonicalGeneration;
            CutTick = cutTick;
            NativeInvocationOrdinal = nativeInvocationOrdinal;
            DeltaTime = deltaTime;
            NativeTimingAbiFingerprint = nativeTimingAbiFingerprint;
            SourceFingerprint = sourceFingerprint
                ?? throw new ArgumentNullException(nameof(sourceFingerprint));
        }

        private static bool IsPositiveFinite(float value)
            => value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
    }

    public interface IPreGenerationNativeTickFactsSource
    {
        PreGenerationNativeTickFactsClaimLease Claim(
            NativeWorldLoadCompletion worldCompletion,
            CanonicalEpochGeneration canonicalGeneration,
            long cutTick);
    }

    public enum PreGenerationNativeTickFactsClaimState
    {
        Pending = 1,
        Published = 2,
        Released = 3,
        Terminal = 4
    }

    internal interface IPreGenerationNativeTickFactsClaimOwner
    {
        void CommitPublished(PreGenerationNativeTickFactsClaimLease claim);
        void ReleaseUnpublished(PreGenerationNativeTickFactsClaimLease claim);
        void ReleasePublished(
            PreGenerationNativeTickFactsClaimLease claim,
            CanonicalEpochGeneration canonicalGeneration);
    }

    public sealed class PreGenerationNativeTickFactsClaimLease
    {
        private readonly IPreGenerationNativeTickFactsClaimOwner _owner;
        private int _state = (int)PreGenerationNativeTickFactsClaimState.Pending;

        public PreGenerationNativeTickFacts Facts { get; }
        public CanonicalEpochGeneration CanonicalGeneration
            => Facts.CanonicalGeneration;
        public PreGenerationNativeTickFactsClaimState State
            => (PreGenerationNativeTickFactsClaimState)Volatile.Read(ref _state);

        internal PreGenerationNativeTickFactsClaimLease(
            IPreGenerationNativeTickFactsClaimOwner owner,
            PreGenerationNativeTickFacts facts)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            Facts = facts ?? throw new ArgumentNullException(nameof(facts));
        }

        public void CommitPublished() => _owner.CommitPublished(this);

        public void ReleaseUnpublished() => _owner.ReleaseUnpublished(this);

        public void ReleasePublished(CanonicalEpochGeneration canonicalGeneration)
            => _owner.ReleasePublished(this, canonicalGeneration);

        internal void MarkPublished()
            => Transition(
                PreGenerationNativeTickFactsClaimState.Pending,
                PreGenerationNativeTickFactsClaimState.Published);

        internal void MarkReleased(PreGenerationNativeTickFactsClaimState expected)
            => Transition(expected, PreGenerationNativeTickFactsClaimState.Released);

        internal void MarkTerminal()
            => Volatile.Write(
                ref _state,
                (int)PreGenerationNativeTickFactsClaimState.Terminal);

        private void Transition(
            PreGenerationNativeTickFactsClaimState expected,
            PreGenerationNativeTickFactsClaimState next)
        {
            int observed = Interlocked.CompareExchange(
                ref _state, (int)next, (int)expected);
            if (observed != (int)expected)
                throw new InvalidOperationException(
                    "The pre-generation native tick facts claim transition is stale.");
        }
    }

    public interface IPreGenerationNativeTickActivationPump
    {
        /// <summary>
        /// Runs the activation that claims the sealed facts. Returns false when
        /// there was nothing waiting to claim them yet.
        /// </summary>
        /// <remarks>
        /// The distinction decides whether sealed facts are a failure or simply
        /// early. A host that loads its world from the agent CLI seals on the
        /// first tick after the spawn, which can be before the host request has
        /// registered its activation -- and treating that as "nobody claimed"
        /// terminalized the runtime before the session could start.
        /// </remarks>
        bool PumpAfterNativeTickCapture();
    }
}
