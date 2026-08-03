using System;
using System.Collections.Generic;
using System.Reflection;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.GameBridge.U59.Simulation
{
    public enum U59NativeLayoutProductionSessionState
    {
        Detached = 1,
        FreshCollecting = 2,
        FreshSealed = 3,
        SuccessorCollecting = 4,
        Terminating = 5,
        Terminal = 6
    }

    public sealed class U59NativeLayoutProductionSession
    {
        private readonly object _gate = new object();
        private readonly U59NativeLayoutProducerTargetCatalog _targets;
        private readonly U59NativeLayoutSinkGuards _guards;
        private readonly U59NativeLayoutPort _layout;
        private readonly string _assemblyFingerprint;
        private U59NativeLayoutProducerTransaction _transaction;
        private U59NativeLayoutTransitionScope _transitionScope;
        private U59NativeLayoutManifest _manifest;
        private CanonicalEpochGeneration? _generation;
        private Exception _terminalFailure;
        private U59NativeLayoutProductionSessionState _state =
            U59NativeLayoutProductionSessionState.Detached;

        public U59NativeLayoutProductionSession(
            U59NativeLayoutProducerTargetCatalog targets,
            U59NativeLayoutSinkGuards guards,
            U59NativeLayoutPort layout,
            string assemblyFingerprint)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _guards = guards ?? throw new ArgumentNullException(nameof(guards));
            _layout = layout ?? throw new ArgumentNullException(nameof(layout));
            if (string.IsNullOrWhiteSpace(assemblyFingerprint))
                throw new ArgumentException(
                    "U59 native layout assembly fingerprint is required.",
                    nameof(assemblyFingerprint));
            _assemblyFingerprint = assemblyFingerprint;
        }

        public U59NativeLayoutProducerTargetCatalog Targets => _targets;
        public U59NativeLayoutSinkGuards Guards => _guards;
        public U59NativeLayoutPort Layout => _layout;
        public string AssemblyFingerprint => _assemblyFingerprint;
        public U59NativeLayoutProductionSessionState State
        {
            get
            {
                lock (_gate)
                    return _state;
            }
        }

        public CanonicalEpochGeneration? Generation
        {
            get
            {
                lock (_gate)
                    return _generation;
            }
        }

        public U59NativeLayoutManifest CurrentManifest
        {
            get
            {
                lock (_gate)
                    return _manifest;
            }
        }

        public Exception TerminalFailure
        {
            get
            {
                lock (_gate)
                    return _terminalFailure;
            }
        }

        public void BeginFreshCollection(
            Func<U59NativeLayoutCursorState> cursorProvider)
        {
            if (cursorProvider == null)
                throw new ArgumentNullException(nameof(cursorProvider));
            lock (_gate)
            {
                RequireState(U59NativeLayoutProductionSessionState.Detached);
                RequireProducerTargets();
                try
                {
                    U59NativeLayoutProducerTransaction transaction =
                        new U59NativeLayoutProducerTransaction(_guards);
                    _layout.BindFreshTransaction(transaction, cursorProvider);
                    _transaction = transaction;
                    _state = U59NativeLayoutProductionSessionState.FreshCollecting;
                }
                catch (Exception error)
                {
                    TerminalizeLocked(error);
                    throw;
                }
            }
        }

        public U59NativeLayoutManifest SealFresh(
            CanonicalEpochGeneration generation)
        {
            RequirePositiveGeneration(generation);
            lock (_gate)
            {
                RequireState(U59NativeLayoutProductionSessionState.FreshCollecting);
                if (_generation.HasValue)
                    throw new InvalidOperationException(
                        "U59 native layout collection is already generation-bound.");
                try
                {
                    U59NativeLayoutManifest manifest = _layout.SealFresh(generation);
                    RequireManifestIdentity(
                        manifest, generation, 1, _assemblyFingerprint);
                    _manifest = manifest;
                    _generation = generation;
                    _state = U59NativeLayoutProductionSessionState.FreshSealed;
                    _transaction = null;
                    return manifest;
                }
                catch (Exception error)
                {
                    TerminalizeLocked(error);
                    throw;
                }
            }
        }

        public U59NativeLayoutTransitionScope BeginSuccessor(
            U59NativeLayoutTransition transition,
            Func<U59NativeLayoutCursorState> cursorProvider)
        {
            if (transition == null)
                throw new ArgumentNullException(nameof(transition));
            if (cursorProvider == null)
                throw new ArgumentNullException(nameof(cursorProvider));
            lock (_gate)
            {
                RequireState(U59NativeLayoutProductionSessionState.FreshSealed);
                RequireActiveGeneration(transition.CanonicalGeneration);
                RequirePriorManifest(transition);
                U59NativeLayoutTransitionScope scope = null;
                try
                {
                    scope = _layout.BeginSuccessor(transition);
                    U59NativeLayoutProducerTransaction transaction =
                        new U59NativeLayoutProducerTransaction(
                            _guards, _manifest.Registrations);
                    _layout.BindSuccessorTransaction(
                        scope, transaction, cursorProvider);
                    _transitionScope = scope;
                    _transaction = transaction;
                    _state = U59NativeLayoutProductionSessionState.SuccessorCollecting;
                    return scope;
                }
                catch (Exception error)
                {
                    scope?.Dispose();
                    TerminalizeLocked(error);
                    throw;
                }
            }
        }

        public U59NativeLayoutManifest SealSuccessor(
            U59NativeLayoutTransitionScope scope)
        {
            if (scope == null)
                throw new ArgumentNullException(nameof(scope));
            lock (_gate)
            {
                RequireState(U59NativeLayoutProductionSessionState.SuccessorCollecting);
                if (!ReferenceEquals(scope, _transitionScope)
                    || scope.Consumed)
                    throw new InvalidOperationException(
                        "U59 native layout transition scope is stale or consumed.");
                RequireActiveGeneration(scope.Transition.CanonicalGeneration);
                try
                {
                    U59NativeLayoutManifest manifest = _layout.SealSuccessor(scope);
                    RequireManifestIdentity(
                        manifest,
                        scope.Transition.CanonicalGeneration,
                        scope.Transition.SuccessorLayoutEpoch,
                        _assemblyFingerprint);
                    _manifest = manifest;
                    _transaction = null;
                    _transitionScope = null;
                    _state = U59NativeLayoutProductionSessionState.FreshSealed;
                    return manifest;
                }
                catch (Exception error)
                {
                    TerminalizeLocked(error);
                    throw;
                }
            }
        }

        public void Terminate(CanonicalEpochGeneration generation)
        {
            RequirePositiveGeneration(generation);
            lock (_gate)
            {
                RequireActiveGeneration(generation);
                if (_state == U59NativeLayoutProductionSessionState.Terminal)
                    throw new InvalidOperationException(
                        "U59 native layout production session is terminal.");
                _state = U59NativeLayoutProductionSessionState.Terminating;
                try
                {
                    if (_transitionScope != null && !_transitionScope.Consumed)
                        throw new InvalidOperationException(
                            "U59 native layout transition scope is still active.");
                    if (_transaction != null || _layout.CurrentManifest != null)
                        throw new InvalidOperationException(
                            "U59 native layout owner has no exact clear seam.");
                    _transaction = null;
                    _transitionScope = null;
                    _manifest = null;
                    _generation = null;
                    _state = U59NativeLayoutProductionSessionState.Detached;
                }
                catch (Exception error)
                {
                    TerminalizeLocked(error);
                    throw;
                }
            }
        }

        /// <summary>
        /// Whether the session is inside a collection window.
        ///
        /// ONI creates state machines lazily: the first Telepad ever built runs
        /// StateMachineManager.CreateStateMachine, which reaches AddBucket long after
        /// the layout was sealed. Those registrations are ordinary, unbounded
        /// gameplay events, so a caller outside the window must skip rather than
        /// fault. The sealed body stays the collected one; the live bucket graph
        /// remains the source of layout truth at canonical points.
        /// </summary>
        internal bool IsCollecting
        {
            get
            {
                lock (_gate)
                    return _state
                            == U59NativeLayoutProductionSessionState.FreshCollecting
                        || _state
                            == U59NativeLayoutProductionSessionState.SuccessorCollecting;
            }
        }

        internal void RequireActiveGeneration()
        {
            lock (_gate)
            {
                if (_state != U59NativeLayoutProductionSessionState.FreshCollecting
                    && _state != U59NativeLayoutProductionSessionState.SuccessorCollecting)
                    throw new InvalidOperationException(
                        "U59 native layout producer session has no active collecting generation.");
            }
        }

        internal U59NativeLayoutTargetBinding RequireRegisteredTarget(
            MethodInfo target,
            U59NativeLayoutObservationKind observationKind)
        {
            RequireActiveGeneration();
            return _targets.RequireRegisteredTarget(target, observationKind);
        }

        internal void RecordBucketRegistration(
            U59NativeLayoutProducerContext context,
            int groupIndex,
            int frame,
            int frameLocalSlot)
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            lock (_gate)
            {
                RequireCollectingState();
                U59NativeLayoutProducerTransaction transaction = _transaction
                    ?? throw new InvalidOperationException(
                        "U59 native layout transaction is unavailable.");
                transaction.Record(
                    context, groupIndex, frame, frameLocalSlot);
            }
        }

        internal void MarkRecoveryRequired(Exception failure)
        {
            if (failure == null)
                throw new ArgumentNullException(nameof(failure));
            lock (_gate)
                TerminalizeLocked(failure);
        }

        private void RequireCollectingState()
        {
            if (_state != U59NativeLayoutProductionSessionState.FreshCollecting
                && _state != U59NativeLayoutProductionSessionState.SuccessorCollecting)
                throw new InvalidOperationException(
                    "U59 native layout producer ingress is not collecting.");
        }

        private void RequireState(U59NativeLayoutProductionSessionState expected)
        {
            if (_state == U59NativeLayoutProductionSessionState.Terminal)
                throw new InvalidOperationException(
                    "U59 native layout production session is terminal.");
            if (_state != expected)
                throw new InvalidOperationException(
                    $"U59 native layout session state is {_state}, expected {expected}.");
        }

        private void RequireActiveGeneration(CanonicalEpochGeneration generation)
        {
            if (!_generation.HasValue || _generation.Value != generation)
                throw new InvalidOperationException(
                    "U59 native layout producer generation identity is stale.");
        }

        private void RequirePriorManifest(U59NativeLayoutTransition transition)
        {
            if (_manifest == null
                || _manifest.CanonicalGeneration != transition.CanonicalGeneration
                || _manifest.LayoutEpoch != transition.PriorLayoutEpoch
                || !_manifest.Digest.Equals(transition.PriorManifestDigest))
                throw new InvalidOperationException(
                    "U59 native layout transition does not match the sealed prior epoch.");
        }

        private void RequireProducerTargets()
        {
            if (_targets.Targets.Count == 0)
                throw new InvalidOperationException(
                    "U59 native layout producer target catalog is empty.");
        }

        private static void RequirePositiveGeneration(CanonicalEpochGeneration generation)
        {
            if (generation.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(generation));
        }

        private static void RequireManifestIdentity(
            U59NativeLayoutManifest manifest,
            CanonicalEpochGeneration generation,
            long layoutEpoch,
            string assemblyFingerprint)
        {
            if (manifest == null)
                throw new InvalidOperationException(
                    "U59 native layout provider returned no manifest.");
            if (manifest.CanonicalGeneration != generation
                || manifest.LayoutEpoch != layoutEpoch
                || !string.Equals(
                    manifest.AssemblyFingerprint,
                    assemblyFingerprint,
                    StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "U59 native layout manifest identity is not exact.");
        }

        private void TerminalizeLocked(Exception failure)
        {
            _terminalFailure ??= failure;
            _state = U59NativeLayoutProductionSessionState.Terminal;
        }
    }

    public sealed class U59NativeLayoutProductionBinding
    {
        private readonly U59NativeLayoutProductionSession _session;
        private readonly U59CanonicalSimulationStatePort _simulation;
        private readonly Func<U59NativeLayoutCursorState> _cursorProvider;
        private bool _freshBound;
        private readonly HashSet<long> _successorEpochs = new HashSet<long>();

        public U59NativeLayoutProductionBinding(
            U59NativeLayoutProductionSession session,
            U59CanonicalSimulationStatePort simulation,
            Func<U59NativeLayoutCursorState> cursorProvider)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _simulation = simulation ?? throw new ArgumentNullException(nameof(simulation));
            _cursorProvider = cursorProvider
                ?? throw new ArgumentNullException(nameof(cursorProvider));
            if (!ReferenceEquals(_simulation.LayoutState, _session.Layout))
                throw new InvalidOperationException(
                    "U59 canonical simulation and native layout session do not share the exact layout owner.");
        }

        public U59NativeLayoutProductionSession Session => _session;
        public U59CanonicalSimulationStatePort Simulation => _simulation;

        public void BindFreshCollection()
        {
            if (_freshBound)
                throw new InvalidOperationException(
                    "U59 native layout fresh binding is already consumed.");
            _session.BeginFreshCollection(_cursorProvider);
            _freshBound = true;
        }

        public U59NativeLayoutManifest SealFresh(CanonicalEpochGeneration generation)
            => _session.SealFresh(generation);

        public U59NativeLayoutTransitionScope BindSuccessor(
            U59NativeLayoutTransition transition)
        {
            if (transition == null)
                throw new ArgumentNullException(nameof(transition));
            if (!_successorEpochs.Add(transition.SuccessorLayoutEpoch))
                throw new InvalidOperationException(
                    "U59 native layout successor binding is already consumed.");
            return _session.BeginSuccessor(transition, _cursorProvider);
        }

        public U59NativeLayoutManifest SealSuccessor(
            U59NativeLayoutTransitionScope scope)
            => _session.SealSuccessor(scope);

        public void Terminate(CanonicalEpochGeneration generation)
            => _session.Terminate(generation);
    }
}
