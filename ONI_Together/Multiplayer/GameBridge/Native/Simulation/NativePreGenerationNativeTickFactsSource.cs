using System;
using System.Globalization;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    public enum NativePreGenerationNativeTickFactsState
    {
        Unarmed = 1,
        AwaitingFirstStep = 2,
        Capturing = 3,
        Sealed = 4,
        Claimed = 5,
        Terminal = 6
    }

    internal sealed class NativePreGenerationNativeTickCapture
    {
        internal NativePreGenerationNativeTickFactsSource Owner { get; }
        internal NativeWorldLoadCompletion Completion { get; }
        internal long InvocationOrdinal { get; }
        internal float DeltaTime { get; }

        internal NativePreGenerationNativeTickCapture(
            NativePreGenerationNativeTickFactsSource owner,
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

    public sealed class NativeSimEveryTickPatchState
    {
        internal SimulationTickLease SimulationLease { get; }
        internal NativePreGenerationNativeTickCapture PreGenerationCapture { get; }

        internal NativeSimEveryTickPatchState(
            SimulationTickLease simulationLease,
            NativePreGenerationNativeTickCapture preGenerationCapture)
        {
            if ((simulationLease == null) == (preGenerationCapture == null))
                throw new ArgumentException(
                    "A SimEveryTick patch state requires exactly one callback lease.");
            SimulationLease = simulationLease;
            PreGenerationCapture = preGenerationCapture;
        }
    }

    public sealed class NativePreGenerationNativeTickFactsSource
        : IPreGenerationNativeTickFactsSource,
          IPreGenerationNativeTickFactsClaimOwner
    {
        private readonly object _gate = new();
        private NativePreGenerationNativeTickFactsState _state =
            NativePreGenerationNativeTickFactsState.Unarmed;
        private NativeWorldLoadCompletion _completion;
        private NativePreGenerationNativeTickCapture _capture;
        private PreGenerationNativeTickFactsClaimLease _activeClaim;
        private IPreGenerationNativeTickActivationPump _activationPump;
        private string _nativeTimingAbiFingerprint;
        private ImmutableDigest _sourceFingerprint;
        private long _ordinaryInvocationOrdinal;
        private long? _sealedInvocationOrdinal;
        private float? _sealedDeltaTime;
        private bool _activationPumpIssued;
        private Action<CanonicalNativeStepPlan> _completedPlanSink;

        public NativePreGenerationNativeTickFactsState State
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
                RequireState(NativePreGenerationNativeTickFactsState.Unarmed);
                if (_nativeTimingAbiFingerprint != null)
                    throw new InvalidOperationException(
                        "native timing ABI is already bound.");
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

        internal void BindCompletedPlanSink(
            Action<CanonicalNativeStepPlan> completedPlanSink)
        {
            if (completedPlanSink == null)
                throw new ArgumentNullException(nameof(completedPlanSink));
            lock (_gate)
            {
                RequireState(NativePreGenerationNativeTickFactsState.Unarmed);
                if (_completedPlanSink != null)
                    throw new InvalidOperationException(
                        "The pre-generation completed-plan sink is already bound.");
                _completedPlanSink = completedPlanSink;
            }
        }

        internal void Arm(NativeWorldLoadCompletion completion)
        {
            ValidateFreshHostCompletion(completion);
            lock (_gate)
            {
                RequireAbiBound();
                RequireState(NativePreGenerationNativeTickFactsState.Unarmed);
                _completion = completion;
                _state = NativePreGenerationNativeTickFactsState.AwaitingFirstStep;
                Diagnostics.ProductionLog.Log(
                    "[pre-generation] armed after world spawn at tick "
                    + _ordinaryInvocationOrdinal + ".");
            }
        }

        internal void AbandonUnclaimedRecoveryWorld(NativeWorldLoadCompletion completion)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_completion, completion)
                    || _activeClaim != null || _capture != null
                    || _state != NativePreGenerationNativeTickFactsState.AwaitingFirstStep)
                    throw new InvalidOperationException(
                        "Only the exact recovery world that has not begun its first step may release timing facts.");
                RearmAfterExactRelease();
            }
        }

        internal NativePreGenerationNativeTickCapture BeginOrdinaryInvocation(
            float deltaTime)
        {
            lock (_gate)
            {
                if (_state == NativePreGenerationNativeTickFactsState.Terminal)
                    throw new InvalidOperationException(
                        "Native pre-generation native tick facts are terminal.");
                _ordinaryInvocationOrdinal = checked(_ordinaryInvocationOrdinal + 1);
                if (_state != NativePreGenerationNativeTickFactsState.AwaitingFirstStep)
                {
                    // This path is the whole reason a host can sit in
                    // HostLoading forever, so say which of the two silences it
                    // is: not armed yet, or armed and being fed zero deltas.
                    if (_ordinaryInvocationOrdinal % 200 == 1)
                        Diagnostics.ProductionLog.Debug(
                            "[pre-generation] tick " + _ordinaryInvocationOrdinal
                            + " ignored in state " + _state + " (dt=" + deltaTime
                            + ").");
                    return null;
                }
                // Vanilla Game.OnSpawn ends every world spawn with
                // SpeedControlScreen.Pause and Time.timeScale = 0f, so the
                // frames between the spawn and the player's first unpause carry
                // a zero delta by the base game's own design. Those frames step
                // no simulation and there is nothing to capture from them: stay
                // armed and seal the first frame that actually advances the sim.
                if (deltaTime == 0f)
                {
                    if (_ordinaryInvocationOrdinal % 200 == 1)
                        Diagnostics.ProductionLog.Log(
                            "[pre-generation] armed, still paused at tick "
                            + _ordinaryInvocationOrdinal
                            + "; awaiting the first frame that advances the sim.");
                    return null;
                }
                if (!IsPositiveFinite(deltaTime))
                {
                    _state = NativePreGenerationNativeTickFactsState.Terminal;
                    throw new InvalidOperationException(
                        "The first post-world ordinary SimEveryTick invocation must carry a real positive finite delta time.");
                }
                Diagnostics.ProductionLog.Log(
                    "[pre-generation] sealing genesis on tick "
                    + _ordinaryInvocationOrdinal + " dt=" + deltaTime
                    + " clamped=" + ClampToNativeStep(deltaTime) + ".");
                _capture = new NativePreGenerationNativeTickCapture(
                    this,
                    _completion,
                    _ordinaryInvocationOrdinal,
                    ClampToNativeStep(deltaTime));
                _state = NativePreGenerationNativeTickFactsState.Capturing;
                return _capture;
            }
        }

        internal void Commit(NativePreGenerationNativeTickCapture capture)
        {
            Action<CanonicalNativeStepPlan> completedPlanSink;
            CanonicalNativeStepPlan completedPlan = null;
            lock (_gate)
            {
                RequireCapture(capture);
                _sealedInvocationOrdinal = capture.InvocationOrdinal;
                _sealedDeltaTime = capture.DeltaTime;
                _capture = null;
                _state = NativePreGenerationNativeTickFactsState.Sealed;
                completedPlanSink = _completedPlanSink;
                if (completedPlanSink != null)
                    completedPlan = new CanonicalNativeStepPlan(
                        PreGenerationNativeTickFacts.SchemaVersion,
                        capture.DeltaTime);
            }
            if (completedPlanSink == null)
                return;
            try
            {
                completedPlanSink(completedPlan);
            }
            catch
            {
                lock (_gate)
                {
                    _state = NativePreGenerationNativeTickFactsState.Terminal;
                }
                throw;
            }
        }

        internal void Abort(
            NativePreGenerationNativeTickCapture capture,
            Exception error)
        {
            if (error == null) throw new ArgumentNullException(nameof(error));
            lock (_gate)
            {
                RequireCapture(capture);
                _capture = null;
                _state = NativePreGenerationNativeTickFactsState.Terminal;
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
                RequireState(NativePreGenerationNativeTickFactsState.Sealed);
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
                _state = NativePreGenerationNativeTickFactsState.Claimed;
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
                if (_state == NativePreGenerationNativeTickFactsState.Terminal)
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
                if (_activationPump == null
                    || (_state != NativePreGenerationNativeTickFactsState.Sealed
                        && _state != NativePreGenerationNativeTickFactsState.Claimed)
                    || (_state == NativePreGenerationNativeTickFactsState.Sealed
                        && _activationPumpIssued))
                {
                    return;
                }
                if (_state == NativePreGenerationNativeTickFactsState.Sealed)
                    _activationPumpIssued = true;
                pump = _activationPump;
            }
            bool attempted;
            try
            {
                attempted = pump.PumpAfterNativeTickCapture();
            }
            catch
            {
                lock (_gate)
                {
                    if (_state != NativePreGenerationNativeTickFactsState.Unarmed)
                    {
                        _activeClaim?.MarkTerminal();
                        _activeClaim = null;
                        _state = NativePreGenerationNativeTickFactsState.Terminal;
                    }
                }
                throw;
            }
            lock (_gate)
            {
                if (!attempted
                    && _state == NativePreGenerationNativeTickFactsState.Sealed)
                {
                    // Sealed early, not failed. A host that loads its world
                    // through the agent CLI seals on the first tick after the
                    // spawn, which can precede the host request registering its
                    // activation; burning the one-shot offer there terminalized
                    // the runtime before the session could start. The facts stay
                    // sealed and are offered again next frame.
                    _activationPumpIssued = false;
                    return;
                }
                if (_state != NativePreGenerationNativeTickFactsState.Claimed
                    || _activeClaim == null
                    || (_activeClaim.State
                            != PreGenerationNativeTickFactsClaimState.Pending
                        && _activeClaim.State
                            != PreGenerationNativeTickFactsClaimState.Published))
                {
                    _state = NativePreGenerationNativeTickFactsState.Terminal;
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
                _state = NativePreGenerationNativeTickFactsState.Terminal;
            }
        }

        private void RequireAbiBound()
        {
            if (_nativeTimingAbiFingerprint == null || _sourceFingerprint == null)
                throw new InvalidOperationException(
                    "native timing ABI is not bound.");
        }

        private void RequireCapture(NativePreGenerationNativeTickCapture capture)
        {
            if (capture == null)
                throw new ArgumentNullException(nameof(capture));
            if (_state != NativePreGenerationNativeTickFactsState.Capturing
                || !ReferenceEquals(_capture, capture)
                || !ReferenceEquals(capture.Owner, this)
                || !ReferenceEquals(capture.Completion, _completion))
            {
                throw new InvalidOperationException(
                    "Only the exact active native tick capture may finish.");
            }
        }

        private void RequireActiveClaim(
            PreGenerationNativeTickFactsClaimLease claim,
            PreGenerationNativeTickFactsClaimState expectedState)
        {
            if (claim == null) throw new ArgumentNullException(nameof(claim));
            if (_state != NativePreGenerationNativeTickFactsState.Claimed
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
            _state = NativePreGenerationNativeTickFactsState.Unarmed;
        }

        private void RequireState(NativePreGenerationNativeTickFactsState state)
        {
            if (_state != state)
                throw new InvalidOperationException(
                    "The Native pre-generation native tick facts transition is invalid.");
        }

        private static void ValidateFreshHostCompletion(
            NativeWorldLoadCompletion completion)
        {
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));
            try
            {
                HostGenesisOriginRoles.RequireConsistentNativeShape(
                    completion.Capability.Role,
                    completion.Request.Kind,
                    completion.Capability.SnapshotGeneration.HasValue);
            }
            catch (ArgumentException)
            {
                throw new ArgumentException(
                    "Only an exact completed host genesis operation may arm native timing capture.",
                    nameof(completion));
            }
        }

        private static bool IsPositiveFinite(float value)
            => value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);

        /// <summary>
        /// Applies the base game's own step clamp. The SimEveryTick prefix runs
        /// before vanilla's opening dt = Mathf.Min(dt, 0.2f), so it sees the raw
        /// frame delta -- and the frame that resumes a paused world routinely
        /// exceeds 0.2. Recording the raw value would publish a step the sim
        /// never takes, so the captured delta is the clamped one the base game
        /// actually advances by.
        /// </summary>
        private static float ClampToNativeStep(float deltaTime)
            => deltaTime > CanonicalNativeStepPlan.MaximumDeltaTime
                ? CanonicalNativeStepPlan.MaximumDeltaTime
                : deltaTime;
    }
}
