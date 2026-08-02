using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.U59
{
    [SerializationConfig(MemberSerialization.OptIn)]
    internal sealed class U59NativeIdentity : KMonoBehaviour
    {
        [Serialize]
        private long _netId;

        [Serialize]
        private long _lifecycleRevision;

        internal long NetId => _netId;
        internal long LifecycleRevision => _lifecycleRevision;

        internal void ObserveBinding(EntityLifecycleIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            if ((_netId != 0 || _lifecycleRevision != 0)
                && (_netId != identity.NetId
                    || _lifecycleRevision != identity.Revision))
                throw new InvalidOperationException(
                    "Native identity view conflicts with the admitted lifecycle binding.");
            _netId = identity.NetId;
            _lifecycleRevision = identity.Revision;
        }

        internal void ClearBinding(EntityLifecycleIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            if (_netId != identity.NetId
                || _lifecycleRevision != identity.Revision)
                throw new InvalidOperationException(
                    "Native identity view cannot clear a different lifecycle binding.");
            _netId = 0;
            _lifecycleRevision = 0;
        }
    }

    public sealed class U59NativeTargetHandlePort : INativeTargetHandlePort
    {
        internal sealed class IncubationCreationScope : IDisposable
        {
            private U59NativeTargetHandlePort _owner;
            internal EntityLifecycleIdentity Identity { get; }
            internal GameObject Captured { get; private set; }

            internal IncubationCreationScope(
                U59NativeTargetHandlePort owner,
                EntityLifecycleIdentity identity)
            {
                _owner = owner;
                Identity = identity;
            }

            internal void Capture(GameObject gameObject)
            {
                if (Captured != null && !ReferenceEquals(Captured, gameObject))
                    throw new InvalidOperationException(
                        "Native incubation produced multiple matching objects.");
                Captured = gameObject;
            }

            internal ExpectedBindingDescriptor BindCaptured()
            {
                U59NativeTargetHandlePort owner = _owner
                    ?? throw new InvalidOperationException(
                        "Native incubation creation is no longer active.");
                if (Captured == null || Captured.IsNullOrDestroyed())
                    throw new InvalidOperationException(
                        "Native incubation produced no exact matching object.");
                try
                {
                    return owner.BindCapturedIncubationCreation(this);
                }
                finally
                {
                    _owner = null;
                }
            }

            public void Dispose()
            {
                if (_owner == null)
                    return;
                _owner.AbortIncubationCreation(this);
                _owner = null;
            }
        }

        private sealed class NativeTargetHandle
        {
            public ExpectedBindingDescriptor Binding { get; }
            public GameObject GameObject { get; }

            public NativeTargetHandle(
                ExpectedBindingDescriptor binding,
                GameObject gameObject)
            {
                Binding = binding;
                GameObject = gameObject;
            }
        }

        private readonly Dictionary<long, NativeTargetHandle> _handles = new();
        private IncubationCreationScope _incubationCreation;

        internal void ResetForWorldLoad()
        {
            if (_incubationCreation != null)
                throw new InvalidOperationException(
                    "Native world load cannot cross a planned entity creation.");
            _handles.Clear();
        }

        internal IncubationCreationScope BeginIncubationCreation(
            EntityLifecycleIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            if (_incubationCreation != null)
                throw new InvalidOperationException(
                    "Only one native incubation creation may be active.");
            _incubationCreation = new IncubationCreationScope(this, identity);
            return _incubationCreation;
        }

        internal bool TryCaptureIncubationSpawn(
            GameObject gameObject,
            out EntityLifecycleIdentity identity)
        {
            IncubationCreationScope scope = _incubationCreation;
            if (scope == null || gameObject == null || gameObject.IsNullOrDestroyed())
            {
                identity = null;
                return false;
            }
            var expected = new ExpectedBindingDescriptor(scope.Identity);
            if (gameObject.GetMyWorldId() != expected.WorldId
                || gameObject.PrefabID().GetHashCode() != expected.PrefabHash)
            {
                identity = null;
                return false;
            }
            scope.Capture(gameObject);
            identity = scope.Identity;
            return true;
        }

        internal ExpectedBindingDescriptor Bind(
            EntityLifecycleIdentity identity,
            GameObject gameObject)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            if (gameObject == null || gameObject.IsNullOrDestroyed())
                throw new ArgumentNullException(nameof(gameObject));
            var observed = new ExpectedBindingDescriptor(identity);
            if (gameObject.PrefabID().GetHashCode() != observed.PrefabHash
                || gameObject.GetMyWorldId() != observed.WorldId)
                throw new InvalidOperationException(
                    "Native object does not match the expected world and prefab binding.");
            if (_handles.TryGetValue(identity.NetId, out NativeTargetHandle existing))
            {
                if (!existing.Binding.Equals(observed)
                    || !ReferenceEquals(existing.GameObject, gameObject))
                    throw new InvalidOperationException(
                        "Native target handle conflicts with an existing binding.");
                gameObject.AddOrGet<U59NativeIdentity>().ObserveBinding(identity);
                return observed;
            }
            _handles.Add(identity.NetId, new NativeTargetHandle(observed, gameObject));
            gameObject.AddOrGet<U59NativeIdentity>().ObserveBinding(identity);
            return observed;
        }

        internal GameObject Require(IResolvedSyncTarget target)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (!_handles.TryGetValue(target.TargetId.NetId, out NativeTargetHandle handle)
                || handle.GameObject == null || handle.GameObject.IsNullOrDestroyed()
                || handle.Binding.WorldId != target.TargetId.WorldId
                || handle.Binding.Revision != target.TargetId.LifecycleRevision
                || handle.Binding.PrefabHash != target.TargetId.PrefabHash)
                throw new InvalidOperationException(
                    "Resolved target has no exact live U59 native handle.");
            return handle.GameObject;
        }

        internal GameObject Require(ONI_Together.Multiplayer.Common.Protocol.SyncTargetId target)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (!_handles.TryGetValue(target.NetId, out NativeTargetHandle handle)
                || handle.GameObject == null || handle.GameObject.IsNullOrDestroyed()
                || handle.Binding.WorldId != target.WorldId
                || handle.Binding.Revision != target.LifecycleRevision
                || handle.Binding.PrefabHash != target.PrefabHash)
                throw new InvalidOperationException(
                    "Target id has no exact live U59 native handle.");
            return handle.GameObject;
        }

        internal bool TryCapture(
            GameObject gameObject,
            ONI_Together.Multiplayer.Common.Protocol.CommandScope scope,
            out ONI_Together.Multiplayer.Common.Protocol.SyncTargetId target)
        {
            if (gameObject == null || gameObject.IsNullOrDestroyed())
            {
                target = null;
                return false;
            }
            if (scope != ONI_Together.Multiplayer.Common.Protocol.CommandScope.Entity
                && scope != ONI_Together.Multiplayer.Common.Protocol.CommandScope.Building)
                throw new ArgumentOutOfRangeException(nameof(scope));
            foreach (NativeTargetHandle handle in _handles.Values)
            {
                if (!ReferenceEquals(handle.GameObject, gameObject))
                    continue;
                target = ToTarget(handle.Binding, scope);
                return true;
            }
            target = null;
            return false;
        }

        internal bool TryCapture(
            long netId,
            ONI_Together.Multiplayer.Common.Protocol.CommandScope scope,
            out ONI_Together.Multiplayer.Common.Protocol.SyncTargetId target)
        {
            if (netId <= 0)
            {
                target = null;
                return false;
            }
            if (scope != ONI_Together.Multiplayer.Common.Protocol.CommandScope.Entity
                && scope != ONI_Together.Multiplayer.Common.Protocol.CommandScope.Building)
                throw new ArgumentOutOfRangeException(nameof(scope));
            if (!_handles.TryGetValue(netId, out NativeTargetHandle handle)
                || handle.GameObject == null
                || handle.GameObject.IsNullOrDestroyed())
            {
                target = null;
                return false;
            }
            target = ToTarget(handle.Binding, scope);
            return true;
        }

        public TargetResolutionFailure ValidateBoundTarget(IResolvedSyncTarget target)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (!_handles.TryGetValue(target.TargetId.NetId, out NativeTargetHandle handle)
                || handle.GameObject == null || handle.GameObject.IsNullOrDestroyed())
                return TargetResolutionFailure.Missing;
            if (handle.Binding.Revision != target.TargetId.LifecycleRevision
                || handle.Binding.WorldId != target.TargetId.WorldId
                || handle.Binding.PrefabHash != target.TargetId.PrefabHash)
                return TargetResolutionFailure.RevisionMismatch;
            return TargetResolutionFailure.None;
        }

        public void Forget(EntityLifecycleIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            if (!_handles.TryGetValue(identity.NetId, out NativeTargetHandle handle)
                || !handle.Binding.Equals(new ExpectedBindingDescriptor(identity)))
                throw new InvalidOperationException(
                    "Cannot forget a native handle with a different lifecycle binding.");
            handle.GameObject.GetComponent<U59NativeIdentity>()?.ClearBinding(identity);
            _handles.Remove(identity.NetId);
        }

        private ExpectedBindingDescriptor BindCapturedIncubationCreation(
            IncubationCreationScope scope)
        {
            RequireActiveIncubationCreation(scope);
            try
            {
                return Bind(scope.Identity, scope.Captured);
            }
            catch
            {
                AbortIncubationCreation(scope);
                throw;
            }
            finally
            {
                _incubationCreation = null;
            }
        }

        private void AbortIncubationCreation(IncubationCreationScope scope)
        {
            RequireActiveIncubationCreation(scope);
            if (scope.Captured != null
                && _handles.TryGetValue(
                    scope.Identity.NetId,
                    out NativeTargetHandle handle)
                && ReferenceEquals(handle.GameObject, scope.Captured))
            {
                scope.Captured.GetComponent<U59NativeIdentity>()
                    ?.ClearBinding(scope.Identity);
                _handles.Remove(scope.Identity.NetId);
            }
            _incubationCreation = null;
        }

        private void RequireActiveIncubationCreation(
            IncubationCreationScope scope)
        {
            if (!ReferenceEquals(_incubationCreation, scope))
                throw new InvalidOperationException(
                    "Native incubation creation scope is not active.");
        }

        private static ONI_Together.Multiplayer.Common.Protocol.SyncTargetId ToTarget(
            ExpectedBindingDescriptor binding,
            ONI_Together.Multiplayer.Common.Protocol.CommandScope scope)
            => scope == ONI_Together.Multiplayer.Common.Protocol.CommandScope.Building
                ? ONI_Together.Multiplayer.Common.Protocol.SyncTargetId.Building(
                    binding.WorldId,
                    binding.NetId,
                    binding.Revision,
                    binding.PrefabHash)
                : ONI_Together.Multiplayer.Common.Protocol.SyncTargetId.Entity(
                    binding.WorldId,
                    binding.NetId,
                    binding.Revision,
                    binding.PrefabHash);
    }
}
