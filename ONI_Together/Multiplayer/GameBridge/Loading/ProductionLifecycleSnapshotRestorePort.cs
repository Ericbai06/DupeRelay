using System;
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
        private CanonicalDeterministicSnapshotState _pendingState;
        private LifecycleRegistrySnapshot _previousLifecycle;

        public ProductionLifecycleSnapshotRestorePort(
            LifecycleRegistry lifecycles,
            ICanonicalPostNativeDeterministicRestorePort postNative)
        {
            _lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            _postNative = postNative
                ?? throw new ArgumentNullException(nameof(postNative));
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
                _previousLifecycle = previous;
                _pendingState = state;
            }
        }

        public void RestoreAfterNativeLoad(CanonicalDeterministicSnapshotState state)
        {
            lock (_gate)
            {
                RequirePending(state);
                _postNative.RestoreWithoutLifecycleAfterNativeLoad(state);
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
