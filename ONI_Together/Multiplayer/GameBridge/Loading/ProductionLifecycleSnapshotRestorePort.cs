using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.Loading
{
    public interface ICanonicalSnapshotPreloadRestorePort
    {
        void PrepareBeforeNativeLoad(CanonicalDeterministicSnapshotState state);
        void RestoreAfterNativeLoad(CanonicalDeterministicSnapshotState state);
        void AbortBeforeNativeLoad(CanonicalDeterministicSnapshotState state);
        void ReleaseAfterNativeLoad(CanonicalDeterministicSnapshotState state);
    }

    /// <summary>
    /// Makes the entity ids the host wrote into its save readable again on the
    /// machine that loads it.
    /// </summary>
    /// <remarks>
    /// The identity the host attaches to an object at bind time is serialised
    /// with that object but cannot be deserialised back onto it, because the
    /// base game only fills components the freshly instantiated prefab already
    /// has. Given the prefabs a restore expects to re-bind, this puts the
    /// component where the loader can find it.
    /// </remarks>
    public interface INativeRestoreIdentityPrefabPort
    {
        void CarryIdentitiesThroughNativeLoad(
            IReadOnlyCollection<int> prefabHashes);

        /// <summary>
        /// For a load with no snapshot to name the prefabs in advance.
        /// </summary>
        /// <remarks>
        /// A joiner knows exactly which prefabs it has to be able to re-bind,
        /// because the snapshot lists them. A host opening a colony knows
        /// nothing until the world is already loaded -- and by then the ids
        /// have been skipped and are gone. It arms every prefab instead, which
        /// costs one inert component per saved object and is what lets an
        /// entity keep its identity across a re-host.
        /// </remarks>
        void CarryEveryIdentityThroughNativeLoad();
    }

    /// <summary>
    /// Puts the entity lifecycle registry back to "this process knows nothing"
    /// before a host opens a colony.
    /// </summary>
    /// <remarks>
    /// A host derives its registry from the world it loads: every saved id the
    /// world hands back is taken into an empty registry by adoption, and that
    /// is what makes the registry a description of that world rather than of
    /// some earlier one. Carrying the previous session's entries across a
    /// re-host breaks exactly that. The entries survive the reload untouched --
    /// the re-bind path only acts on entries that are awaiting a restore-bind,
    /// and an inherited entry is already Bound -- so an entity whose identity
    /// the reload did not hand back stays Bound in a registry no object backs.
    /// The host cannot notice: nothing it does afterwards consults that entry.
    /// The first joiner does, because reproducing entity.lifecycle/v1 from the
    /// same world is precisely what its restore checks, and it cannot: the
    /// entry comes back Allocated and waits forever for a re-bind that no
    /// object can supply. That is what made every session after the first one
    /// in a launch unjoinable.
    /// </remarks>
    public interface IHostLifecycleRegistryOriginPort
    {
        void ResetBeforeHostWorldLoad();

        /// <summary>
        /// The same release, mid-session, keeping the entity-id frontier.
        /// </summary>
        /// <remarks>
        /// <see cref="ResetBeforeHostWorldLoad"/> drops the frontier to 1 and
        /// re-derives it by adoption, which is right when the registry is about
        /// to be filled by the only world this session will have. A join point
        /// reloads inside a session that is already running: the journal refers
        /// to ids the allocator has already handed out, and a frontier back at
        /// 1 would hand the next new entity a number the journal already means
        /// something else by.
        /// </remarks>
        void ResetBeforeHostJoinPointReload();
    }

    public interface ICanonicalPostNativeDeterministicRestorePort
    {
        void RestoreWithoutLifecycleAfterNativeLoad(
            CanonicalDeterministicSnapshotState state);
    }

    public sealed class ProductionLifecycleSnapshotRestorePort
        : ICanonicalSnapshotPreloadRestorePort
    {
        private readonly object _gate = new object();
        private readonly LifecycleRegistry _lifecycles;
        private readonly ICanonicalPostNativeDeterministicRestorePort _postNative;
        private readonly INativeRestoreIdentityPrefabPort _restoreIdentities;
        private CanonicalDeterministicSnapshotState _pendingState;
        private LifecycleRegistrySnapshot _previousLifecycle;

        public ProductionLifecycleSnapshotRestorePort(
            LifecycleRegistry lifecycles,
            ICanonicalPostNativeDeterministicRestorePort postNative,
            INativeRestoreIdentityPrefabPort restoreIdentities)
        {
            _lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            _postNative = postNative
                ?? throw new ArgumentNullException(nameof(postNative));
            _restoreIdentities = restoreIdentities
                ?? throw new ArgumentNullException(nameof(restoreIdentities));
        }

        public void PrepareBeforeNativeLoad(CanonicalDeterministicSnapshotState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            lock (_gate)
            {
                if (_pendingState != null)
                    throw new InvalidOperationException(
                        "A lifecycle preload restore is already active.");
                LifecycleRegistrySnapshot previous = _lifecycles.CaptureSnapshot();
                LifecycleRegistrySnapshot restored = DecodeLifecycle(state);
                RestoreOrRevert(restored, previous);
                // Before the load, because the load is what has to read those
                // ids back: every entry the snapshot left Bound comes back
                // awaiting a native re-bind, and the only thing that can supply
                // one is a spawn callback that finds the host's netId on the
                // object it just loaded.
                _restoreIdentities.CarryIdentitiesThroughNativeLoad(
                    ReadRestoreBindingPrefabHashes(restored));
                // For the span of this load the snapshot is the whole list of
                // ids that exist. An id the loaded world carries that is not in
                // it belongs to some earlier generation and must not be taken
                // back -- doing that on a joiner would put an entry in the
                // registry the host does not have, and the seal would say so.
                _lifecycles.BeginSnapshotAuthority();
                _previousLifecycle = previous;
                _pendingState = state;
            }
        }

        /// <summary>
        /// The prefabs whose instances must arrive carrying a readable identity.
        /// </summary>
        /// <remarks>
        /// Only the entries the snapshot left Bound: those are exactly the ones
        /// <see cref="LifecycleRegistry.RestoreSnapshot"/> turns into
        /// Allocated + RequiresNativeRestoreBinding, and so exactly the ones the
        /// world load has to hand back.
        /// </remarks>
        private static IReadOnlyCollection<int> ReadRestoreBindingPrefabHashes(
            LifecycleRegistrySnapshot restored)
        {
            var hashes = new HashSet<int>();
            foreach (LifecycleSnapshotEntry entry in restored.Entries)
                if (entry.State == LifecycleState.Bound)
                    hashes.Add(entry.ExpectedBinding.PrefabHash);
            return hashes;
        }

        public void RestoreAfterNativeLoad(CanonicalDeterministicSnapshotState state)
        {
            lock (_gate)
            {
                RequirePending(state);
                try
                {
                    _postNative.RestoreWithoutLifecycleAfterNativeLoad(state);
                }
                catch (Exception failure)
                {
                    // The seal check downstream can only say that
                    // entity.lifecycle/v1 moved. This is the one place that
                    // holds both sides of that comparison as decoded registries,
                    // so it is the only place that can say which entry moved --
                    // and that is the entire question when a joiner's restore
                    // fails to reproduce the host's lifecycle.
                    throw new InvalidOperationException(
                        failure.Message + " Lifecycle registry difference: "
                        + DescribeLifecycleDifference(state),
                        failure);
                }
            }
        }

        private string DescribeLifecycleDifference(
            CanonicalDeterministicSnapshotState state)
        {
            try
            {
                return LifecycleRegistryDifference.Describe(
                    DecodeLifecycle(state), _lifecycles.CaptureSnapshot());
            }
            catch (Exception describeFailure)
            {
                return "could not be described: " + describeFailure.Message;
            }
        }

        public void AbortBeforeNativeLoad(CanonicalDeterministicSnapshotState state)
        {
            lock (_gate)
            {
                RequirePending(state);
                LifecycleRegistrySnapshot previous = _previousLifecycle;
                Clear();
                _lifecycles.RestoreSnapshot(previous);
            }
        }

        public void ReleaseAfterNativeLoad(CanonicalDeterministicSnapshotState state)
        {
            lock (_gate)
            {
                RequirePending(state);
                Clear();
            }
        }

        private static LifecycleRegistrySnapshot DecodeLifecycle(
            CanonicalDeterministicSnapshotState state)
        {
            EntityIdAllocatorSnapshot allocator = EntitySnapshotCodec.DecodeAllocator(
                state.EntityAllocatorState);
            return EntitySnapshotCodec.DecodeLifecycle(
                state.LifecycleState, allocator);
        }

        private void RestoreOrRevert(
            LifecycleRegistrySnapshot restored,
            LifecycleRegistrySnapshot previous)
        {
            try
            {
                _lifecycles.RestoreSnapshot(restored);
            }
            catch (Exception restoreFailure)
            {
                try
                {
                    _lifecycles.RestoreSnapshot(previous);
                }
                catch (Exception rollbackFailure)
                {
                    throw new AggregateException(
                        "Lifecycle preload restore and rollback both failed.",
                        restoreFailure,
                        rollbackFailure);
                }
                throw;
            }
        }

        private void RequirePending(CanonicalDeterministicSnapshotState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (!ReferenceEquals(_pendingState, state))
                throw new InvalidOperationException(
                    "Lifecycle preload restore does not match the active snapshot state.");
        }

        private void Clear()
        {
            _pendingState = null;
            _previousLifecycle = null;
            _lifecycles.EndSnapshotAuthority();
        }
    }

    internal sealed class MissingCanonicalSnapshotPreloadRestorePort
        : ICanonicalSnapshotPreloadRestorePort
    {
        private const string Failure =
            "Canonical snapshot restore requires an explicit lifecycle preload restore port.";

        private MissingCanonicalSnapshotPreloadRestorePort()
        {
        }

        internal static ICanonicalSnapshotPreloadRestorePort Create(
            ICanonicalDeterministicStatePort deterministicState)
        {
            if (deterministicState == null)
                throw new ArgumentNullException(nameof(deterministicState));
            return new MissingCanonicalSnapshotPreloadRestorePort();
        }

        public void PrepareBeforeNativeLoad(
            CanonicalDeterministicSnapshotState state)
            => throw new InvalidOperationException(Failure);

        public void RestoreAfterNativeLoad(CanonicalDeterministicSnapshotState state)
            => throw new InvalidOperationException(Failure);

        public void AbortBeforeNativeLoad(CanonicalDeterministicSnapshotState state)
            => throw new InvalidOperationException(Failure);

        public void ReleaseAfterNativeLoad(CanonicalDeterministicSnapshotState state)
            => throw new InvalidOperationException(Failure);
    }
}
