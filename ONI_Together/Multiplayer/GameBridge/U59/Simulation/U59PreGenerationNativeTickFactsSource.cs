using System;
using System.Globalization;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.U59.Simulation
{
    public enum U59PreGenerationNativeTickFactsState
    {
        Unarmed = 1,
        AwaitingFirstStep = 2,
        Capturing = 3,
        Sealed = 4,
        Claimed = 5,
        Terminal = 6
    }

    internal sealed class U59PreGenerationNativeTickCapture
    {
        internal U59PreGenerationNativeTickFactsSource Owner { get; }
        internal NativeWorldLoadCompletion Completion { get; }
        internal long InvocationOrdinal { get; }
        internal float DeltaTime { get; }

        internal U59PreGenerationNativeTickCapture(
            U59PreGenerationNativeTickFactsSource owner,
            NativeWorldLoadCompletion completion,
            long invocationOrdinal,
            float deltaTime)
        {
            Owner = owner ?? throw new ArgumentNullException(nameof(owner));
            Completion = completion
                ?? throw new ArgumentNullException(nameof(completion));
            InvocationOrdinal = invocationOrdinal;
            DeltaTime = deltaTime;
        }
    }

    public sealed class U59SimEveryTickPatchState
    {
        internal SimulationTickLease SimulationLease { get; }
        internal U59PreGenerationNativeTickCapture PreGenerationCapture { get; }

        internal U59SimEveryTickPatchState(
            SimulationTickLease simulationLease,
            U59PreGenerationNativeTickCapture preGenerationCapture)
        {
            if ((simulationLease == null) == (preGenerationCapture == null))
                throw new ArgumentException(
                    "A SimEveryTick patch state requires exactly one callback lease.");
            SimulationLease = simulationLease;
            PreGenerationCapture = preGenerationCapture;
        }
    }

    public sealed class U59PreGenerationNativeTickFactsSource
        : IPreGenerationNativeTickFactsSource,
          IPreGenerationNativeTickFactsClaimOwner
    {
        private readonly object _gate = new();
        private U59PreGenerationNativeTickFactsState _state =
            U59PreGenerationNativeTickFactsState.Unarmed;
        private NativeWorldLoadCompletion _completion;
        private U59PreGenerationNativeTickCapture _capture;
        private PreGenerationNativeTickFactsClaimLease _activeClaim;
        private IPreGenerationNativeTickActivationPump _activationPump;
        private string _nativeTimingAbiFingerprint;
        private ImmutableDigest _sourceFingerprint;
        private long _ordinaryInvocationOrdinal;
        private long? _sealedInvocationOrdinal;
        private float? _sealedDeltaTime;
        private bool _activationPumpIssued;

        public U59PreGenerationNativeTickFactsState State
        {
            get { lock (_gate) return _state; }
        }

        internal void BindNativeTimingAbi(
            string simEveryTickFingerprint,
            string gameUpdateFingerprint)
        {
            if (string.IsNullOrWhiteSpace(simEveryTickFingerprint))
                throw new ArgumentException(
                    "SimEveryTick fingerprint is required.",
                    nameof(simEveryTickFingerprint));
            if (string.IsNullOrWhiteSpace(gameUpdateFingerprint))
                throw new ArgumentException(
                    "Game.Update fingerprint is required.",
                    nameof(gameUpdateFingerprint));
            lock (_gate)
            {
                RequireState(U59PreGenerationNativeTickFactsState.Unarmed);
                if (_nativeTimingAbiFingerprint != null)
                    throw new InvalidOperationException(
                        "U59 native timing ABI is already bound.");
                _nativeTimingAbiFingerprint = string.Concat(
                    simEveryTickFingerprint, "|", gameUpdateFingerprint);
                _sourceFingerprint = StableDigest.Sha256(Encoding.UTF8.GetBytes(
                    string.Concat(
                        "pre-generation-native-tick-facts:v",
                        PreGenerationNativeTickFacts.SchemaVersion.ToString(
                            CultureInfo.InvariantCulture),
                        "|", _nativeTimingAbiFingerprint)));
            }
        }

        internal void Arm(NativeWorldLoadCompletion completion)
        {
            ValidateFreshHostCompletion(completion);
            lock (_gate)
            {
                RequireAbiBound();
                RequireState(U59PreGenerationNativeTickFactsState.Unarmed);
                _completion = completion;
                _state = U59PreGenerationNativeTickFactsState.AwaitingFirstStep;
            }
        }

        internal U59PreGenerationNativeTickCapture BeginOrdinaryInvocation(
            float deltaTime)
        {
            lock (_gate)
            {
                if (_state == U59PreGenerationNativeTickFactsState.Terminal)
                    throw new InvalidOperationException(
                        "U59 pre-generation native tick facts are terminal.");
                _ordinaryInvocationOrdinal = checked(_ordinaryInvocationOrdinal + 1);
                if (_state != U59PreGenerationNativeTickFactsState.AwaitingFirstStep)
                    return null;
                if (!IsPositiveFinite(deltaTime))
                {
                    _state = U59PreGenerationNativeTickFactsState.Terminal;
                    throw new InvalidOperationException(
                        "The first post-world ordinary SimEveryTick invocation must carry a real positive finite delta time.");
                }
                _capture = new U59PreGenerationNativeTickCapture(
                    this,
                    _completion,
                    _ordinaryInvocationOrdinal,
                    deltaTime);
                _state = U59PreGenerationNativeTickFactsState.Capturing;
                return _capture;
            }
        }

        internal void Commit(U59PreGenerationNativeTickCapture capture)
        {
            lock (_gate)
            {
                RequireCapture(capture);
                _sealedInvocationOrdinal = capture.InvocationOrdinal;
                _sealedDeltaTime = capture.DeltaTime;
                _capture = null;
                _state = U59PreGenerationNativeTickFactsState.Sealed;
            }
        }

        internal void Abort(
            U59PreGenerationNativeTickCapture capture,
            Exception error)
        {
            if (error == null) throw new ArgumentNullException(nameof(error));
            lock (_gate)
            {
                RequireCapture(capture);
                _capture = null;
                _state = U59PreGenerationNativeTickFactsState.Terminal;
            }
        }

        public PreGenerationNativeTickFactsClaimLease Claim(
            NativeWorldLoadCompletion worldCompletion,
            CanonicalEpochGeneration canonicalGeneration,
            long cutTick)
        {
            if (worldCompletion == null)
                throw new ArgumentNullException(nameof(worldCompletion));
            lock (_gate)
            {
                RequireState(U59PreGenerationNativeTickFactsState.Sealed);
                if (!ReferenceEquals(_completion, worldCompletion))
                    throw new InvalidOperationException(
                        "Pre-generation tick facts reject a different world completion.");
                var facts = new PreGenerationNativeTickFacts(
                    _completion,
                    canonicalGeneration,
                    cutTick,
                    _sealedInvocationOrdinal.Value,
                    _sealedDeltaTime.Value,
                    _nativeTimingAbiFingerprint,
                    _sourceFingerprint);
                _activeClaim = new PreGenerationNativeTickFactsClaimLease(
                    this, facts);
                _state = U59PreGenerationNativeTickFactsState.Claimed;
                return _activeClaim;
            }
        }

        void IPreGenerationNativeTickFactsClaimOwner.CommitPublished(
            PreGenerationNativeTickFactsClaimLease claim)
        {
            lock (_gate)
            {
                RequireActiveClaim(
                    claim, PreGenerationNativeTickFactsClaimState.Pending);
                claim.MarkPublished();
            }
        }

        void IPreGenerationNativeTickFactsClaimOwner.ReleaseUnpublished(
            PreGenerationNativeTickFactsClaimLease claim)
        {
            lock (_gate)
            {
                RequireActiveClaim(
                    claim, PreGenerationNativeTickFactsClaimState.Pending);
                claim.MarkReleased(
                    PreGenerationNativeTickFactsClaimState.Pending);
                RearmAfterExactRelease();
            }
        }

        void IPreGenerationNativeTickFactsClaimOwner.ReleasePublished(
            PreGenerationNativeTickFactsClaimLease claim,
            CanonicalEpochGeneration canonicalGeneration)
        {
            lock (_gate)
            {
                RequireActiveClaim(
                    claim, PreGenerationNativeTickFactsClaimState.Published);
                if (canonicalGeneration != claim.CanonicalGeneration)
                    throw new InvalidOperationException(
                        "Published timing facts reject a different generation release.");
                claim.MarkReleased(
                    PreGenerationNativeTickFactsClaimState.Published);
                RearmAfterExactRelease();
            }
        }

        public void BindActivationPump(
            IPreGenerationNativeTickActivationPump activationPump)
        {
            if (activationPump == null)
                throw new ArgumentNullException(nameof(activationPump));
            lock (_gate)
            {
                if (_state == U59PreGenerationNativeTickFactsState.Terminal)
                    throw new InvalidOperationException(
                        "A terminal timing-facts source cannot bind activation.");
                if (_activationPump != null)
                    throw new InvalidOperationException(
                        "The pre-generation activation pump is already bound.");
                _activationPump = activationPump;
            }
        }

        internal void PumpActivationAfterGameUpdate()
        {
            IPreGenerationNativeTickActivationPump pump;
            lock (_gate)
            {
                if (_state != U59PreGenerationNativeTickFactsState.Sealed
                    || _activationPump == null
                    || _activationPumpIssued)
                {
                    return;
                }
                _activationPumpIssued = true;
                pump = _activationPump;
            }
            try
            {
                pump.PumpAfterNativeTickCapture();
            }
            catch
            {
                lock (_gate)
                {
                    if (_state != U59PreGenerationNativeTickFactsState.Unarmed)
                    {
                        _activeClaim?.MarkTerminal();
                        _activeClaim = null;
                        _state = U59PreGenerationNativeTickFactsState.Terminal;
                    }
                }
                throw;
            }
            lock (_gate)
            {
                if (_state != U59PreGenerationNativeTickFactsState.Claimed
                    || _activeClaim == null
                    || _activeClaim.State
                        != PreGenerationNativeTickFactsClaimState.Pending)
                {
                    _state = U59PreGenerationNativeTickFactsState.Terminal;
                    throw new InvalidOperationException(
                        "The post-native-tick activation pump returned without claiming the exact sealed facts.");
                }
            }
        }

        internal void Terminate()
        {
            lock (_gate)
            {
                _activeClaim?.MarkTerminal();
                _activeClaim = null;
                _capture = null;
                _completion = null;
                _activationPump = null;
                _state = U59PreGenerationNativeTickFactsState.Terminal;
            }
        }

        private void RequireAbiBound()
        {
            if (_nativeTimingAbiFingerprint == null || _sourceFingerprint == null)
                throw new InvalidOperationException(
                    "U59 native timing ABI is not bound.");
        }

        private void RequireCapture(U59PreGenerationNativeTickCapture capture)
        {
            if (capture == null)
                throw new ArgumentNullException(nameof(capture));
            if (_state != U59PreGenerationNativeTickFactsState.Capturing
                || !ReferenceEquals(_capture, capture)
                || !ReferenceEquals(capture.Owner, this)
                || !ReferenceEquals(capture.Completion, _completion))
            {
                throw new InvalidOperationException(
                    "Only the exact active U59 native tick capture may finish.");
            }
        }

        private void RequireActiveClaim(
            PreGenerationNativeTickFactsClaimLease claim,
            PreGenerationNativeTickFactsClaimState expectedState)
        {
            if (claim == null) throw new ArgumentNullException(nameof(claim));
            if (_state != U59PreGenerationNativeTickFactsState.Claimed
                || !ReferenceEquals(_activeClaim, claim)
                || claim.State != expectedState)
            {
                throw new InvalidOperationException(
                    "Only the exact active generation-bound timing-facts claim may transition.");
            }
        }

        private void RearmAfterExactRelease()
        {
            _activeClaim = null;
            _completion = null;
            _capture = null;
            _sealedInvocationOrdinal = null;
            _sealedDeltaTime = null;
            _activationPumpIssued = false;
            _state = U59PreGenerationNativeTickFactsState.Unarmed;
        }

        private void RequireState(U59PreGenerationNativeTickFactsState state)
        {
            if (_state != state)
                throw new InvalidOperationException(
                    "The U59 pre-generation native tick facts transition is invalid.");
        }

        private static void ValidateFreshHostCompletion(
            NativeWorldLoadCompletion completion)
        {
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));
            if (completion.Request.Kind != NativeWorldLoadKind.GeneratedWorld
                || completion.Capability.Role != WorldLoadLifecycleRole.HostBootstrap
                || completion.Capability.SnapshotGeneration.HasValue)
            {
                throw new ArgumentException(
                    "Only an exact completed fresh-host generated-world operation may arm native timing capture.",
                    nameof(completion));
            }
        }

        private static bool IsPositiveFinite(float value)
            => value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
