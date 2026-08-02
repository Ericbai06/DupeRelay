using System;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.GameBridge.U59.Simulation
{
    public sealed class U59NativeLayoutTransition
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long PriorLayoutEpoch { get; }
        public long SuccessorLayoutEpoch { get; }
        public long GlobalCutSequence { get; }
        public ImmutableDigest PriorManifestDigest { get; }

        public U59NativeLayoutTransition(
            CanonicalEpochGeneration canonicalGeneration,
            long priorLayoutEpoch,
            long successorLayoutEpoch,
            long globalCutSequence,
            ImmutableDigest priorManifestDigest)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (priorLayoutEpoch <= 0)
                throw new ArgumentOutOfRangeException(nameof(priorLayoutEpoch));
            if (successorLayoutEpoch != priorLayoutEpoch + 1)
                throw new ArgumentException(
                    "A successor layout epoch must advance exactly once.",
                    nameof(successorLayoutEpoch));
            if (globalCutSequence <= 0)
                throw new ArgumentOutOfRangeException(nameof(globalCutSequence));
            CanonicalGeneration = canonicalGeneration;
            PriorLayoutEpoch = priorLayoutEpoch;
            SuccessorLayoutEpoch = successorLayoutEpoch;
            GlobalCutSequence = globalCutSequence;
            PriorManifestDigest = priorManifestDigest
                ?? throw new ArgumentNullException(nameof(priorManifestDigest));
        }
    }

    public sealed class U59NativeLayoutTransitionScope : IDisposable
    {
        internal U59NativeLayoutTransitionScope(U59NativeLayoutTransition transition)
        {
            Transition = transition ?? throw new ArgumentNullException(nameof(transition));
        }

        public U59NativeLayoutTransition Transition { get; }
        internal bool Consumed { get; set; }

        public void Dispose() => Consumed = true;
    }

    internal interface ICanonicalNativeLayoutPort
    {
        U59NativeLayoutManifest SealFresh(CanonicalEpochGeneration generation);
        U59NativeLayoutManifest RequireClientLayout(
            CanonicalEpochGeneration generation,
            NativeSimulationState snapshotState);
        U59NativeLayoutTransitionScope BeginSuccessor(
            U59NativeLayoutTransition transition);
        U59NativeLayoutManifest SealSuccessor(
            U59NativeLayoutTransitionScope scope);
    }

    public interface IU59NativeLayoutStateAccessor
    {
        U59NativeLayoutManifest CurrentManifest { get; }
        U59NativeLayoutManifest RequireCurrentManifest();
        U59NativeLayoutCursorState ValidateCursorShape(
            U59NativeLayoutManifest manifest,
            U59NativeLayoutCursorState cursors);
    }

    public sealed class U59NativeLayoutPort
        : ICanonicalNativeLayoutPort, IU59NativeLayoutStateAccessor
    {
        private readonly object _gate = new object();
        private readonly string _assemblyFingerprint;
        private U59NativeLayoutManifest _current;
        private U59NativeLayoutProducerTransaction _transaction;
        private Func<U59NativeLayoutCursorState> _cursorProvider;
        private U59NativeLayoutTransitionScope _transitionScope;
        private U59NativeLayoutProducerTransaction _successorTransaction;
        private Func<U59NativeLayoutCursorState> _successorCursorProvider;

        public U59NativeLayoutPort()
            : this(U59CanonicalSimulationStatePort.U59FirstpassAssemblySha256)
        {
        }

        public U59NativeLayoutPort(string assemblyFingerprint)
        {
            if (string.IsNullOrWhiteSpace(assemblyFingerprint))
                throw new ArgumentException(
                    "U59 native layout assembly fingerprint is required.",
                    nameof(assemblyFingerprint));
            _assemblyFingerprint = assemblyFingerprint;
        }

        public U59NativeLayoutManifest CurrentManifest
        {
            get
            {
                lock (_gate)
                    return _current;
            }
        }

        public void BindFreshTransaction(
            U59NativeLayoutProducerTransaction transaction,
            Func<U59NativeLayoutCursorState> cursorProvider)
        {
            if (transaction == null) throw new ArgumentNullException(nameof(transaction));
            if (cursorProvider == null) throw new ArgumentNullException(nameof(cursorProvider));
            lock (_gate)
            {
                if (_current != null || _transaction != null)
                    throw new InvalidOperationException(
                        "U59 native layout transaction is already bound or sealed.");
                _transaction = transaction;
                _cursorProvider = cursorProvider;
            }
        }

        public void BindSuccessorTransaction(
            U59NativeLayoutTransitionScope scope,
            U59NativeLayoutProducerTransaction transaction,
            Func<U59NativeLayoutCursorState> cursorProvider)
        {
            if (scope == null) throw new ArgumentNullException(nameof(scope));
            if (transaction == null) throw new ArgumentNullException(nameof(transaction));
            if (cursorProvider == null) throw new ArgumentNullException(nameof(cursorProvider));
            lock (_gate)
            {
                RequireActiveScope(scope);
                if (_successorTransaction != null)
                    throw new InvalidOperationException("A successor U59 layout transaction is already bound.");
                _successorTransaction = transaction;
                _successorCursorProvider = cursorProvider;
            }
        }

        public U59NativeLayoutManifest RequireCurrentManifest()
        {
            lock (_gate)
            {
                return _current
                    ?? throw new InvalidOperationException(
                        "No sealed producer-owned U59 native layout manifest is available.");
            }
        }

        public U59NativeLayoutCursorState ValidateCursorShape(
            U59NativeLayoutManifest manifest,
            U59NativeLayoutCursorState cursors)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            if (cursors == null) throw new ArgumentNullException(nameof(cursors));
            lock (_gate)
            {
                if (_current == null || !_current.Equals(manifest))
                    throw new InvalidOperationException("U59 native layout manifest identity is not current.");
                if (!manifest.CursorState.HasSameShape(cursors))
                    throw new InvalidOperationException("U59 live cursor shape is not covered by the sealed layout.");
                return cursors;
            }
        }

        public U59NativeLayoutManifest SealFresh(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (_current != null)
                    throw new InvalidOperationException("A fresh U59 layout can seal only once.");
                U59NativeLayoutProducerTransaction transaction = _transaction
                    ?? throw new InvalidOperationException("No producer-owned U59 layout transaction is bound.");
                U59NativeLayoutCursorState cursors = _cursorProvider?.Invoke()
                    ?? throw new InvalidOperationException("U59 producer cursor proof is unavailable.");
                _current = transaction.Seal(
                    generation, 1, _assemblyFingerprint, cursors);
                return _current;
            }
        }

        public U59NativeLayoutManifest RequireClientLayout(
            CanonicalEpochGeneration generation,
            NativeSimulationState snapshotState)
        {
            if (snapshotState == null) throw new ArgumentNullException(nameof(snapshotState));
            U59NativeLayoutManifest snapshotManifest;
            U59NativeLayoutCursorState ignored;
            U59NativeLayoutSnapshotCodec.DecodeNativeStateLayout(
                snapshotState.Payload, out snapshotManifest, out ignored);
            if (snapshotManifest.CanonicalGeneration != generation
                || snapshotManifest.AssemblyFingerprint != _assemblyFingerprint)
                throw new InvalidOperationException("Client U59 native layout identity is not exact.");
            lock (_gate)
            {
                if (_current != null)
                    _current.RequireSameIdentity(snapshotManifest);
                else
                    _current = snapshotManifest;
                return _current;
            }
        }

        public U59NativeLayoutTransitionScope BeginSuccessor(
            U59NativeLayoutTransition transition)
        {
            if (transition == null) throw new ArgumentNullException(nameof(transition));
            lock (_gate)
            {
                U59NativeLayoutManifest current = _current
                    ?? throw new InvalidOperationException("A successor requires a sealed prior layout.");
                if (current.CanonicalGeneration != transition.CanonicalGeneration
                    || current.LayoutEpoch != transition.PriorLayoutEpoch
                    || !current.Digest.Equals(transition.PriorManifestDigest)
                    || _transitionScope != null)
                    throw new InvalidOperationException("U59 layout transition does not match the sealed prior epoch.");
                _transitionScope = new U59NativeLayoutTransitionScope(transition);
                return _transitionScope;
            }
        }

        public U59NativeLayoutManifest SealSuccessor(
            U59NativeLayoutTransitionScope scope)
        {
            if (scope == null) throw new ArgumentNullException(nameof(scope));
            lock (_gate)
            {
                RequireActiveScope(scope);
                U59NativeLayoutProducerTransaction transaction = _successorTransaction
                    ?? throw new InvalidOperationException("Successor producer registration is not bound.");
                U59NativeLayoutCursorState cursors = _successorCursorProvider?.Invoke()
                    ?? throw new InvalidOperationException("Successor U59 producer cursor proof is unavailable.");
                _current = transaction.Seal(
                    scope.Transition.CanonicalGeneration,
                    scope.Transition.SuccessorLayoutEpoch,
                    _assemblyFingerprint,
                    cursors);
                _transitionScope = null;
                _successorTransaction = null;
                _successorCursorProvider = null;
                scope.Consumed = true;
                return _current;
            }
        }

        private void RequireActiveScope(U59NativeLayoutTransitionScope scope)
        {
            if (!ReferenceEquals(_transitionScope, scope)
                || scope.Consumed)
                throw new InvalidOperationException("U59 layout transition scope is stale or already consumed.");
        }
    }
}
