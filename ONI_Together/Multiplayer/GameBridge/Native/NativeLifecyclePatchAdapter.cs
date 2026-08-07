using System;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeLifecyclePatchAdapter
    {
        public sealed class NativeCleanupLease
        {
            internal EntityLifecycleIdentity Identity { get; }

            internal NativeCleanupLease(EntityLifecycleIdentity identity)
                => Identity = identity
                    ?? throw new ArgumentNullException(nameof(identity));
        }

        private static NativeLifecyclePatchAdapter _installed;

        private readonly LifecycleRegistry _lifecycles;
        private readonly NativeTargetHandlePort _nativeTargets;
        private readonly INativeLifecycleObservationSink _observations;

        public NativeLifecyclePatchAdapter(
            LifecycleRegistry lifecycles,
            NativeTargetHandlePort nativeTargets,
            INativeLifecycleObservationSink observations)
        {
            _lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            _nativeTargets = nativeTargets
                ?? throw new ArgumentNullException(nameof(nativeTargets));
            _observations = observations
                ?? throw new ArgumentNullException(nameof(observations));
        }

        public void Install()
        {
            if (_installed != null && !ReferenceEquals(_installed, this))
                throw new InvalidOperationException(
                    "A different Native lifecycle patch adapter is already installed.");
            _installed = this;
        }

        internal void Uninstall()
        {
            if (_installed == null)
                return;
            if (!ReferenceEquals(_installed, this))
                throw new InvalidOperationException(
                    "Native lifecycle patch adapter does not own the installed callback state.");
            _installed = null;
        }

        public static void OnSpawnPostfix(KMonoBehaviour __instance)
        {
            if (__instance == null)
                return;
            NativeLifecyclePatchAdapter adapter = Installed();
            if (!__instance.gameObject.TryGetComponent(
                    out NativeIdentity nativeIdentity)
                || nativeIdentity.NetId <= 0
                || nativeIdentity.LifecycleRevision <= 0)
            {
                if (!adapter._nativeTargets.TryCaptureIncubationSpawn(
                        __instance.gameObject,
                        out EntityLifecycleIdentity plannedIdentity))
                    return;
                nativeIdentity = __instance.gameObject
                    .GetComponent<NativeIdentity>();
                if (nativeIdentity == null
                    || nativeIdentity.NetId != plannedIdentity.NetId
                    || nativeIdentity.LifecycleRevision
                        != plannedIdentity.Revision)
                    throw new InvalidOperationException(
                        "Native incubation spawn did not retain its exact identity view.");
            }
            adapter.Observe(
                __instance,
                nativeIdentity,
                NativeLifecycleObservationKind.Spawned);
        }

        public static void OnCleanUpPrefix(
            KMonoBehaviour __instance,
            out NativeCleanupLease __state)
        {
            __state = null;
            if (__instance is Game)
            {
                MultiplayerRuntimeBootstrap.ResetSession();
                return;
            }
            if (__instance == null
                || !__instance.gameObject.TryGetComponent(out NativeIdentity nativeIdentity)
                || nativeIdentity.NetId <= 0 || nativeIdentity.LifecycleRevision <= 0)
                return;
            NativeLifecyclePatchAdapter adapter = Installed();
            EntityLifecycleIdentity identity = adapter.ObserveCleanupStart(
                __instance,
                nativeIdentity,
                NativeLifecycleObservationKind.CleanedUp);
            __state = new NativeCleanupLease(identity);
        }

        public static void OnCleanUpPostfix(
            ref NativeCleanupLease __state)
        {
            if (__state == null)
                return;
            Installed().CompleteCleanup(__state);
            __state = null;
        }

        public static Exception OnCleanUpFinalizer(
            Exception __exception,
            NativeCleanupLease __state)
        {
            if (__state != null)
                Installed().CompleteCleanup(__state);
            return __exception;
        }

        private EntityLifecycleIdentity ObserveCleanupStart(
            KMonoBehaviour instance,
            NativeIdentity nativeIdentity,
            NativeLifecycleObservationKind kind)
        {
            EntityLifecycleIdentity identity = Observe(
                instance, nativeIdentity, kind);
            _lifecycles.BeginNativeCleanup(identity);
            _nativeTargets.Forget(identity);
            return identity;
        }

        private void CompleteCleanup(NativeCleanupLease lease)
            => _lifecycles.CompleteNativeCleanup(
                lease?.Identity
                    ?? throw new ArgumentNullException(nameof(lease)));

        private EntityLifecycleIdentity Observe(
            KMonoBehaviour instance,
            NativeIdentity nativeIdentity,
            NativeLifecycleObservationKind kind)
        {
            int worldId = instance.gameObject.GetMyWorldId();
            int prefabHash = instance.gameObject.PrefabID().GetHashCode();
            long revision = nativeIdentity.LifecycleRevision;
            var observation = new NativeLifecycleObservation(
                kind, nativeIdentity.NetId, revision, worldId, prefabHash);
            if (kind == NativeLifecycleObservationKind.CleanedUp)
            {
                if (!TryGetExactIdentity(
                        nativeIdentity.NetId,
                        revision,
                        worldId,
                        prefabHash,
                        out EntityLifecycleIdentity cleanupIdentity,
                        out _,
                        out _))
                    throw new InvalidOperationException(
                        "Native cleanup has no exact lifecycle identity.");
                _observations.Record(observation);
                return cleanupIdentity;
            }
            _observations.Record(observation);
            if (!TryGetExactIdentity(
                    nativeIdentity.NetId,
                    revision,
                    worldId,
                    prefabHash,
                    out EntityLifecycleIdentity identity,
                    out _,
                    out bool requiresRestore))
                throw new InvalidOperationException(
                    "Native spawn callback has no exact admitted lifecycle identity.");
            var observed = new ExpectedBindingDescriptor(identity);
            _nativeTargets.Bind(identity, instance.gameObject);
            if (requiresRestore)
                _lifecycles.BindAfterNativeRestore(identity, observed);
            return identity;
        }

        private bool TryGetExactIdentity(
            long netId,
            long revision,
            int worldId,
            int prefabHash,
            out EntityLifecycleIdentity identity,
            out ExpectedBindingDescriptor expected,
            out bool requiresRestore)
        {
            if (!_lifecycles.TryGetBindingExpectation(
                    netId,
                    out identity,
                    out expected,
                    out requiresRestore))
                return false;
            var observed = new ExpectedBindingDescriptor(identity);
            if (!expected.Equals(observed)
                || expected.Revision != revision
                || expected.WorldId != worldId
                || expected.PrefabHash != prefabHash)
                throw new InvalidOperationException(
                    "Native lifecycle callback conflicts with the admitted binding descriptor.");
            return true;
        }

        private static NativeLifecyclePatchAdapter Installed()
            => _installed ?? throw new InvalidOperationException(
                "Native lifecycle patch adapter is not installed.");
    }
}
