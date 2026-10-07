using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KSerialization;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    internal sealed class NativeCraftedPickupKey : IComparable<NativeCraftedPickupKey>, IEquatable<NativeCraftedPickupKey>
    {
        internal readonly int World, ProductOrdinal, PrefabHash;
        internal readonly long Producer, Revision, Order;
        internal NativeCraftedPickupKey(int world, long producer, long revision, long order, int productOrdinal, int prefabHash)
        {
            if (world < 0 || producer <= 0 || revision <= 0 || order <= 0 || productOrdinal < 0 || prefabHash == 0)
                throw new InvalidOperationException("Crafted pickup has an invalid canonical birth identity.");
            World = world; Producer = producer; Revision = revision; Order = order; ProductOrdinal = productOrdinal; PrefabHash = prefabHash;
        }
        public int CompareTo(NativeCraftedPickupKey other)
        {
            if (other == null) return 1;
            int order = World.CompareTo(other.World);
            if (order == 0) order = Producer.CompareTo(other.Producer);
            if (order == 0) order = Revision.CompareTo(other.Revision);
            if (order == 0) order = Order.CompareTo(other.Order);
            if (order == 0) order = ProductOrdinal.CompareTo(other.ProductOrdinal);
            if (order == 0) order = PrefabHash.CompareTo(other.PrefabHash);
            return order;
        }
        public bool Equals(NativeCraftedPickupKey other) => other != null && CompareTo(other) == 0;
        public override bool Equals(object other) => other is NativeCraftedPickupKey key && Equals(key);
        public override int GetHashCode()
        { unchecked { int hash = World; hash = hash * 397 ^ Producer.GetHashCode(); hash = hash * 397 ^ Revision.GetHashCode(); hash = hash * 397 ^ Order.GetHashCode(); hash = hash * 397 ^ ProductOrdinal; return hash * 397 ^ PrefabHash; } }
    }

    [SerializationConfig(MemberSerialization.OptIn)]
    internal sealed class NativeIdentity : KMonoBehaviour
    {
        [Serialize]
        private long _netId;

        [Serialize]
        private long _lifecycleRevision;

        /// <summary>
        /// The one part of the identity an object cannot be re-measured for.
        /// </summary>
        /// <remarks>
        /// World and prefab are readable off the object itself; the family is a
        /// classification the mod made when it created the entity, and nothing
        /// on a loaded GameObject says which materializer raised it. A host
        /// opening a colony it played before has only the save to go on, so the
        /// family travels with the id or the entity cannot be taken back.
        ///
        /// A save written before this field existed simply has no entry for it
        /// and deserialises as zero, which is not a defined family -- those ids
        /// are treated as unreadable and dropped, exactly as they were when the
        /// whole component was being dropped.
        /// </remarks>
        [Serialize]
        private int _family;

        // Native save fields, not allocator ids. Zero is the backward-compatible absence.
        [Serialize] private long _completedCraftOrders;
        [Serialize] private int _craftWorld;
        [Serialize] private long _craftProducer, _craftRevision, _craftOrder;
        [Serialize] private int _craftProductOrdinal, _craftPrefabHash;

        internal long PreviewNextCraftOrder()
        {
            if (_completedCraftOrders < 0 || _completedCraftOrders == long.MaxValue)
                throw new InvalidOperationException("Canonical craft order counter is invalid or exhausted.");
            return _completedCraftOrders + 1;
        }
        internal void CompleteCraftOrder(long expected)
        {
            if (PreviewNextCraftOrder() != expected)
                throw new InvalidOperationException("Canonical craft completion changed its producer order.");
            _completedCraftOrders = expected;
        }
        internal NativeCraftedPickupKey ReadCraftedPickupKey(int prefabHash)
        {
            if (_craftOrder == 0)
            {
                if (_craftProducer != 0 || _craftRevision != 0 || _craftPrefabHash != 0 || _craftProductOrdinal != 0 || _craftWorld != 0)
                    throw new InvalidOperationException("Crafted pickup carries a partial birth identity.");
                return null;
            }
            if (_craftPrefabHash != prefabHash)
                throw new InvalidOperationException("Crafted pickup birth prefab changed.");
            return new NativeCraftedPickupKey(_craftWorld, _craftProducer, _craftRevision, _craftOrder, _craftProductOrdinal, _craftPrefabHash);
        }
        internal void AssignCraftedPickupKey(NativeCraftedPickupKey key)
        {
            if (key == null || ReadCraftedPickupKey(key.PrefabHash) != null)
                throw new InvalidOperationException("Crafted pickup already carries a birth identity.");
            _craftWorld = key.World; _craftProducer = key.Producer; _craftRevision = key.Revision;
            _craftOrder = key.Order; _craftProductOrdinal = key.ProductOrdinal; _craftPrefabHash = key.PrefabHash;
        }

        private sealed class IdentityReferenceComparer : IEqualityComparer<NativeIdentity>
        {
            public bool Equals(NativeIdentity a, NativeIdentity b) => ReferenceEquals(a, b);
            public int GetHashCode(NativeIdentity value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        }
        private static readonly HashSet<NativeIdentity> CraftViews = new(new IdentityReferenceComparer());
        internal static void ResetCraftViews() => CraftViews.Clear();
        internal static void WriteCanonicalCraftState(BinaryWriter writer)
        {
            var producers = new List<(int World, long Net, long Revision, long Counter)>();
            var products = new List<NativeCraftedPickupKey>();
            foreach (NativeIdentity view in CraftViews)
            {
                if (view._completedCraftOrders == 0 && view._craftOrder == 0 && view._craftProducer == 0 && view._craftRevision == 0
                    && view._craftPrefabHash == 0 && view._craftProductOrdinal == 0 && view._craftWorld == 0) continue;
                if (view == null) continue;
                if (view._completedCraftOrders != 0)
                {
                    if (view._netId <= 0 || view._lifecycleRevision <= 0 || view._completedCraftOrders < 0)
                        throw new InvalidOperationException("Canonical craft producer lost its persistent identity.");
                    producers.Add((view.gameObject.GetMyWorldId(), view._netId, view._lifecycleRevision, view._completedCraftOrders));
                }
                if (view._craftOrder != 0 || view._craftProducer != 0 || view._craftRevision != 0 || view._craftPrefabHash != 0 || view._craftProductOrdinal != 0 || view._craftWorld != 0)
                {
                    Pickupable pickup = view.GetComponent<Pickupable>();
                    NativeCraftedPickupKey key = pickup == null ? null : Harmony.NativeCraftedPickupIdentityPatch.CaptureKey(pickup);
                    if (key == null) throw new InvalidOperationException("Canonical crafted equipment lost its pickup view.");
                    products.Add(key);
                }
            }
            producers.Sort((a, b) => { int order = a.World.CompareTo(b.World); if (order == 0) order = a.Net.CompareTo(b.Net); if (order == 0) order = a.Revision.CompareTo(b.Revision); return order; });
            products.Sort();
            for (int i = 1; i < producers.Count; i++)
                if (producers[i].World == producers[i - 1].World && producers[i].Net == producers[i - 1].Net)
                    throw new InvalidOperationException("Canonical craft producer identity is duplicated.");
            for (int i = 1; i < products.Count; i++)
                if (products[i].Equals(products[i - 1])) throw new InvalidOperationException("Canonical crafted birth identity is duplicated.");
            writer.Write(1); writer.Write(producers.Count);
            foreach (var producer in producers) { writer.Write(producer.World); writer.Write(producer.Net); writer.Write(producer.Revision); writer.Write(producer.Counter); }
            writer.Write(products.Count);
            foreach (var key in products) { writer.Write(key.World); writer.Write(key.Producer); writer.Write(key.Revision); writer.Write(key.Order); writer.Write(key.ProductOrdinal); writer.Write(key.PrefabHash); }
        }

        internal long NetId => _netId;
        internal long LifecycleRevision => _lifecycleRevision;
        internal int Family => _family;

        public override void OnPrefabInit()
        {
            base.OnPrefabInit();
            Subscribe((int)GameHashes.NewConstruction, OnConstructionCompleted);
            CraftViews.Add(this);
        }

        public override void OnCleanUp()
        {
            CraftViews.Remove(this);
            base.OnCleanUp();
        }

        private void OnConstructionCompleted(object data)
        {
            if (data is Constructable blueprint)
                NativeLifecyclePatchAdapter.OnConstructionCompleted(gameObject, blueprint);
        }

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
            _family = (int)identity.Descriptor.Family;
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
            _family = 0;
        }

        /// <summary>
        /// Drops an identity that belongs to a generation this one did not
        /// inherit.
        /// </summary>
        /// <remarks>
        /// A save keeps whatever ids the session that wrote it had handed out.
        /// Load that colony into a session whose registry starts empty -- every
        /// fresh host does -- and those numbers name nothing, while the
        /// allocator hands the same numbers out again. Two objects then claim
        /// one id. The view is only ever authoritative for ids the registry
        /// admits, so an id it does not admit is scrap and is erased here
        /// rather than passed on into the next snapshot.
        /// </remarks>
        internal void ClearUnadmitted()
        {
            _netId = 0;
            _lifecycleRevision = 0;
            _family = 0;
        }
    }

    public sealed class NativeTargetHandlePort : INativeTargetHandlePort
    {
        internal sealed class IncubationCreationScope : IDisposable
        {
            private NativeTargetHandlePort _owner;
            internal EntityLifecycleIdentity Identity { get; }
            internal GameObject Captured { get; private set; }

            internal IncubationCreationScope(
                NativeTargetHandlePort owner,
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
                NativeTargetHandlePort owner = _owner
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

        /// <summary>
        /// True when this id already names a different live object.
        /// </summary>
        internal bool IsBoundToOther(long netId, GameObject candidate)
            => _handles.TryGetValue(netId, out NativeTargetHandle handle)
                && handle.GameObject != null
                && !handle.GameObject.IsNullOrDestroyed()
                && !ReferenceEquals(handle.GameObject, candidate);

        /// <summary>True when this id names a live object right now.</summary>
        internal bool HasLiveHandle(long netId)
            => _handles.TryGetValue(netId, out NativeTargetHandle handle)
                && handle.GameObject != null
                && !handle.GameObject.IsNullOrDestroyed();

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
            // Two independent facts in one sentence, and this throw is terminal
            // once the object exists, so the log has to say which one and with
            // what values -- otherwise the only way to tell a prefab mismatch
            // from a world mismatch is to rebuild the mod with a print in it.
            if (gameObject.PrefabID().GetHashCode() != observed.PrefabHash)
                throw new InvalidOperationException(
                    "Native object prefab does not match the expected binding: "
                    + "object '" + gameObject.PrefabID()
                    + "' hash " + gameObject.PrefabID().GetHashCode()
                    + ", expected hash " + observed.PrefabHash + ".");
            if (gameObject.GetMyWorldId() != observed.WorldId)
                throw new InvalidOperationException(
                    "Native object world does not match the expected binding: "
                    + "object world " + gameObject.GetMyWorldId()
                    + ", expected world " + observed.WorldId + ".");
            PrepareConstructionIdentityPrefab(identity, gameObject);
            if (_handles.TryGetValue(identity.NetId, out NativeTargetHandle existing))
            {
                if (!existing.Binding.Equals(observed)
                    || !ReferenceEquals(existing.GameObject, gameObject))
                    throw new InvalidOperationException(
                        "Native target handle conflicts with an existing binding.");
                gameObject.AddOrGet<NativeIdentity>().ObserveBinding(identity);
                return observed;
            }
            _handles.Add(identity.NetId, new NativeTargetHandle(observed, gameObject));
            gameObject.AddOrGet<NativeIdentity>().ObserveBinding(identity);
            return observed;
        }

        private static void PrepareConstructionIdentityPrefab(
            EntityLifecycleIdentity identity, GameObject gameObject)
        {
            if (identity.Descriptor.Family != EntityFamily.Building
                || gameObject.GetComponent<Constructable>() == null)
                return;
            BuildingDef definition = gameObject.GetComponent<Building>()?.Def;
            if (definition?.BuildingComplete == null
                || definition.BuildingUnderConstruction == null
                || definition.BuildingUnderConstruction.PrefabID().GetHashCode() != identity.Descriptor.PrefabHash
                || definition.BuildingComplete.GetComponent<BuildingComplete>() == null)
                throw new InvalidOperationException("A bound construction requires its exact blueprint and completed prefab.");
            // A joiner carries only prefabs listed in the current snapshot.
            // The future completed prefab need not be among them. Install its
            // completion-event component while binding the blueprint, including
            // native restore binds, before the game instantiates the new object.
            definition.BuildingComplete.AddOrGet<NativeIdentity>();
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
                    "Resolved target has no exact live native handle.");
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
                    "Target id has no exact live native handle.");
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

#if DEBUG
        internal string DescribeCaptureForDiagnostics(GameObject gameObject)
        {
            if (gameObject == null || gameObject.IsNullOrDestroyed())
                return "objectLive=false;binding=unavailable;handleCount=" + _handles.Count;
            NativeIdentity view = gameObject.GetComponent<NativeIdentity>();
            KPrefabID prefab = gameObject.GetComponent<KPrefabID>();
            bool saved = Simulation.LoadedPrefabIdentity.TryGetSavedId(prefab, out int savedId);
            string tag = prefab == null ? "unavailable" : prefab.PrefabTag.ToString();
            if (tag.Length > 128) tag = tag.Substring(0, 128) + "(truncated)";
            string text = "objectLive=true;prefab=" + tag.Replace('\n', ' ').Replace('\r', ' ')
                + ";world=" + gameObject.GetMyWorldId() + ";cell=" + Grid.PosToCell(gameObject)
                + ";niPresent=" + (view != null) + ";niNet=" + (view == null ? "unavailable" : view.NetId.ToString())
                + ";niRevision=" + (view == null ? "unavailable" : view.LifecycleRevision.ToString())
                + ";niFamily=" + (view == null ? "unavailable" : view.Family.ToString())
                + ";savedIdObserved=" + saved + ";savedId=" + (saved ? savedId.ToString() : "unavailable")
                + ";handleCount=" + _handles.Count;
            NativeTargetHandle exact = null;
            long exactKey = 0;
            foreach (var pair in _handles)
                if (ReferenceEquals(pair.Value.GameObject, gameObject)) { exact = pair.Value; exactKey = pair.Key; break; }
            text += ";exactReferenceBound=" + (exact != null) + ";exactHandleNet=" + exactKey;
            if (exact != null) text += DescribeBinding(exact.Binding, "exact");
            bool keyed = view != null && _handles.TryGetValue(view.NetId, out NativeTargetHandle _);
            text += ";niKeyHandlePresent=" + keyed;
            if (keyed)
            {
                NativeTargetHandle byKey = _handles[view.NetId];
                text += ";niKeySameObject=" + ReferenceEquals(byKey.GameObject, gameObject)
                    + ";niKeyObjectLive=" + (byKey.GameObject != null && !byKey.GameObject.IsNullOrDestroyed())
                    + DescribeBinding(byKey.Binding, "niKey");
            }
            try { return text + ";" + NativeLifecyclePatchAdapter.DescribeBindingForDiagnostics(view == null ? 0 : view.NetId); }
            catch (Exception error) { return text + ";lifecycle=unavailable_" + error.GetType().Name; }
        }

        private static string DescribeBinding(ExpectedBindingDescriptor binding, string prefix)
            => ";" + prefix + "World=" + binding.WorldId + ";" + prefix + "Revision=" + binding.Revision
                + ";" + prefix + "PrefabHash=" + binding.PrefabHash;
#endif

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
            handle.GameObject.GetComponent<NativeIdentity>()?.ClearBinding(identity);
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
                scope.Captured.GetComponent<NativeIdentity>()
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
