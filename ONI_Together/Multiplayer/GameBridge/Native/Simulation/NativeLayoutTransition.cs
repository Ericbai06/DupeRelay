using System;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    public sealed class NativeLayoutTransition
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long PriorLayoutEpoch { get; }
        public long SuccessorLayoutEpoch { get; }
        public long GlobalCutSequence { get; }
        public ImmutableDigest PriorManifestDigest { get; }

        public NativeLayoutTransition(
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

    public sealed class NativeLayoutTransitionScope : IDisposable
    {
        internal NativeLayoutTransitionScope(NativeLayoutTransition transition)
        {
            Transition = transition ?? throw new ArgumentNullException(nameof(transition));
        }

        public NativeLayoutTransition Transition { get; }
        internal bool Consumed { get; set; }

        public void Dispose() => Consumed = true;
    }

    internal interface ICanonicalNativeLayoutPort
    {
        NativeLayoutManifest SealFresh(CanonicalEpochGeneration generation);
        NativeLayoutManifest RequireClientLayout(
            CanonicalEpochGeneration generation,
            NativeSimulationState snapshotState);
        NativeLayoutTransitionScope BeginSuccessor(
            NativeLayoutTransition transition);
        NativeLayoutManifest SealSuccessor(
            NativeLayoutTransitionScope scope);
        void ResetSessionLayout();
    }

    public interface INativeLayoutStateAccessor
    {
        NativeLayoutManifest CurrentManifest { get; }
        NativeLayoutManifest RequireCurrentManifest();
        NativeLayoutCursorState ValidateCursorShape(
            NativeLayoutManifest manifest,
            NativeLayoutCursorState cursors);
    }

    public sealed class NativeLayoutPort
        : ICanonicalNativeLayoutPort, INativeLayoutStateAccessor
    {
        private readonly object _gate = new object();
        private readonly string _assemblyFingerprint;
        private NativeLayoutManifest _current;
        private Func<CanonicalEpochGeneration, long, NativeLayoutManifest>
            _liveManifestProvider;
        private NativeLayoutTransitionScope _transitionScope;

        public NativeLayoutPort()
            : this(NativeCanonicalSimulationStatePort.FirstpassAssemblySha256)
        {
        }

        public NativeLayoutPort(string assemblyFingerprint)
        {
            if (string.IsNullOrWhiteSpace(assemblyFingerprint))
                throw new ArgumentException(
                    "native layout assembly fingerprint is required.",
                    nameof(assemblyFingerprint));
            _assemblyFingerprint = assemblyFingerprint;
        }

        public NativeLayoutManifest CurrentManifest
        {
            get
            {
                lock (_gate)
                    return ReadCurrentManifestLocked();
            }
        }

        internal void BindLiveManifestProvider(
            Func<CanonicalEpochGeneration, long, NativeLayoutManifest> provider)
        {
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            lock (_gate)
            {
                if (_liveManifestProvider != null)
                    throw new InvalidOperationException(
                        "Native live bucket graph provider is already bound.");
                _liveManifestProvider = provider;
            }
        }

        public NativeLayoutManifest RequireCurrentManifest()
        {
            lock (_gate)
            {
                return ReadCurrentManifestLocked()
                    ?? throw new InvalidOperationException(
                        "No canonical Native live bucket graph manifest is available.");
            }
        }

        public NativeLayoutCursorState ValidateCursorShape(
            NativeLayoutManifest manifest,
            NativeLayoutCursorState cursors)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            if (cursors == null) throw new ArgumentNullException(nameof(cursors));
            lock (_gate)
            {
                NativeLayoutManifest current = ReadCurrentManifestLocked();
                if (current == null || !current.Equals(manifest))
                    throw new InvalidOperationException("native layout manifest identity is not current.");
                if (!current.CursorState.HasSameShape(cursors))
                    throw new InvalidOperationException("Native live cursor shape is not covered by the sealed layout.");
                return cursors;
            }
        }

        public NativeLayoutManifest SealFresh(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (_current != null)
                {
                    if (_current.CanonicalGeneration != generation
                        || _current.LayoutEpoch != 1)
                        throw new InvalidOperationException(
                            "A fresh Native layout can only be reused for the exact sealed generation.");
                    return _current;
                }
                _current = RequireLiveManifestProviderLocked()(generation, 1);
                return _current;
            }
        }

        public NativeLayoutManifest RequireClientLayout(
            CanonicalEpochGeneration generation,
            NativeSimulationState snapshotState)
        {
            if (snapshotState == null) throw new ArgumentNullException(nameof(snapshotState));
            if (snapshotState.SchemaVersion != 5)
                throw new System.IO.InvalidDataException("Canonical native simulation snapshot schema is unsupported.");
            NativeLayoutManifest snapshotManifest;
            NativeLayoutCursorState ignored;
            NativeLayoutSnapshotCodec.DecodeNativeStateLayout(
                snapshotState.Payload, out snapshotManifest, out ignored);
            if (snapshotManifest.CanonicalGeneration != generation
                || snapshotManifest.AssemblyFingerprint != _assemblyFingerprint)
                throw new InvalidOperationException("Client native layout identity is not exact.");
            lock (_gate)
            {
                // A joiner adopts the host's layout; it does not prove its own
                // here. This used to build a live manifest off the client's own
                // bucket graph and require byte-equality with the snapshot,
                // which a cold join cannot satisfy by construction: the world
                // the layout describes arrives inside the snapshot and is not
                // loaded until after assembly, so the live graph still belongs
                // to the main menu. That premise only held back when both sides
                // opened the same save off disk before joining.
                //
                // The equality is still enforced, on the path that matters --
                // NativeCanonicalSimulationStatePort.Restore rebuilds the live
                // manifest and calls RequireSameIdentity against this same
                // snapshot manifest once the world has spawned and before any
                // tick executes.
                if (_current != null)
                    _current.RequireSameIdentity(snapshotManifest);
                _current = snapshotManifest;
                return snapshotManifest;
            }
        }

        public NativeLayoutTransitionScope BeginSuccessor(
            NativeLayoutTransition transition)
        {
            if (transition == null) throw new ArgumentNullException(nameof(transition));
            lock (_gate)
            {
                NativeLayoutManifest current = ReadCurrentManifestLocked()
                    ?? throw new InvalidOperationException("A successor requires a sealed prior layout.");
                if (current.CanonicalGeneration != transition.CanonicalGeneration
                    || current.LayoutEpoch != transition.PriorLayoutEpoch
                    || !current.Digest.Equals(transition.PriorManifestDigest)
                    || _transitionScope != null)
                    throw new InvalidOperationException("Native layout transition does not match the sealed prior epoch.");
                _transitionScope = new NativeLayoutTransitionScope(transition);
                return _transitionScope;
            }
        }

        public NativeLayoutManifest SealSuccessor(
            NativeLayoutTransitionScope scope)
        {
            if (scope == null) throw new ArgumentNullException(nameof(scope));
            lock (_gate)
            {
                RequireActiveScope(scope);
                _current = RequireLiveManifestProviderLocked()(
                    scope.Transition.CanonicalGeneration,
                    scope.Transition.SuccessorLayoutEpoch);
                _transitionScope = null;
                scope.Consumed = true;
                return _current;
            }
        }

        /// <summary>
        /// Drops the sealed layout so the next session can seal its own
        /// generation. Only a session teardown may call this.
        /// </summary>
        /// <remarks>
        /// <c>_current</c> anchors exactly one canonical generation, and it had
        /// no reset at all: the first session's seal outlived the session, and
        /// the second host's <see cref="SealFresh"/> found a manifest from the
        /// previous generation and refused it. That was one multiplayer session
        /// per game launch, whatever the player did in between.
        /// </remarks>
        public void ResetSessionLayout()
        {
            lock (_gate)
            {
                _current = null;
                _transitionScope = null;
            }
        }

        private void RequireActiveScope(NativeLayoutTransitionScope scope)
        {
            if (!ReferenceEquals(_transitionScope, scope)
                || scope.Consumed)
                throw new InvalidOperationException("Native layout transition scope is stale or already consumed.");
        }

        // Returns the sealed manifest, not a fresh reading of the live graph.
        // This used to rebuild from the live provider on every read, which made
        // _current a (generation, epoch) placeholder and the seal a no-op: the
        // host sealed 5975 registrations off its just-loaded world and the very
        // next read, one unpause later, produced 5983. A layout that is
        // re-derived on every read cannot anchor anything, least of all a
        // joiner comparing against it. ValidateLiveBucketLayout is what checks
        // the live graph against this manifest, and it still does.
        private NativeLayoutManifest ReadCurrentManifestLocked() => _current;

        private Func<CanonicalEpochGeneration, long, NativeLayoutManifest>
            RequireLiveManifestProviderLocked()
            => _liveManifestProvider
                ?? throw new InvalidOperationException(
                    "Native canonical live bucket graph provider is not bound.");
    }
}
