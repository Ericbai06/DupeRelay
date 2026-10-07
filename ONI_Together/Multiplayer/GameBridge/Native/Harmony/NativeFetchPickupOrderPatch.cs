using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    /// <summary>Completes the native fetch comparers without changing their preference rules.</summary>
    internal static class NativeFetchPickupOrderPatch
    {
        internal const string IncludingPriorityTarget = "fetch.pickup-compare-including-priority";
        internal const string NoPriorityTarget = "fetch.pickup-compare-no-priority";
        internal const string UpdatePickupsTarget = "fetch.update-pickups";

        internal sealed class PickupBatchState
        {
            internal Exception Failure;
            internal readonly Dictionary<Pickupable, PortablePickupKey> Keys = new(new PickupReferenceComparer());
        }
        internal sealed class PortablePickupKey
        {
            internal string Prefab;
            internal NativeCraftedPickupKey Crafted;
            internal int Element, Cell, DiseaseCount;
            internal byte DiseaseIdx;
            internal float Units, Mass, Temperature, UnreservedAmount;
        }
        private sealed class PickupReferenceComparer : IEqualityComparer<Pickupable>
        {
            public bool Equals(Pickupable left, Pickupable right) => ReferenceEquals(left, right);
            // Object identity indexes this batch's snapshot; it is never an
            // ordering key and never leaves the process.
            public int GetHashCode(Pickupable value) => RuntimeHelpers.GetHashCode(value);
        }
        private static PickupBatchState _batch;

        internal static void Install(HarmonyLib.Harmony harmony, NativeHarmonyTargetCatalog catalog)
        {
            if (harmony == null) throw new ArgumentNullException(nameof(harmony));
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            MethodInfo includingPriority = catalog.Get(IncludingPriorityTarget);
            MethodInfo noPriority = catalog.Get(NoPriorityTarget);
            // Both Sort calls use static Comparison<Pickup> fields. Validate
            // those actual delegate targets before installing either postfix.
            ValidateDelegate(includingPriority);
            ValidateDelegate(noPriority);
            var postfix = new HarmonyMethod(AccessTools.Method(
                typeof(NativeFetchPickupOrderPatch), nameof(ComparePostfix)));
            harmony.Patch(includingPriority, postfix: postfix);
            harmony.Patch(noPriority, postfix: postfix);
            harmony.Patch(catalog.Get(UpdatePickupsTarget),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeFetchPickupOrderPatch), nameof(UpdatePickupsPrefix))),
                finalizer: new HarmonyMethod(AccessTools.Method(typeof(NativeFetchPickupOrderPatch), nameof(UpdatePickupsFinalizer))));
        }

        internal static void UpdatePickupsPrefix(FetchManager __instance, out PickupBatchState __state)
        {
            __state = null;
            if (!CanonicalSessionWindow.IsOpen) return;
            if (NativeCraftedPickupIdentityPatch.IsCompletionActive)
                throw new InvalidOperationException("Canonical fetch snapshot cannot observe a pending craft completion transaction.");
            var batch = new PickupBatchState();
            var births = new HashSet<NativeCraftedPickupKey>();
            // Disease getters and temperature callbacks can touch Unity.
            // Read all candidate state on this caller before jobs start, then
            // share an immutable lookup table with the native Sort workers.
            foreach (FetchManager.FetchablesByPrefabId group in __instance.prefabIdToFetchables.Values)
                foreach (FetchManager.Fetchable candidate in group.fetchables.GetDataList())
                {
                    Pickupable pickup = candidate.pickupable;
                    if (ReferenceEquals(pickup, null) || batch.Keys.ContainsKey(pickup)) continue;
                    if (ReferenceEquals(pickup.KPrefabID, null) || ReferenceEquals(pickup.PrimaryElement, null))
                        throw new InvalidOperationException("Native fetch snapshot has an incomplete pickup identity.");
                    PrimaryElement element = pickup.PrimaryElement;
                    NativeCraftedPickupKey crafted = NativeCraftedPickupIdentityPatch.CaptureKey(pickup);
                    if (crafted != null && !births.Add(crafted))
                        throw new InvalidOperationException("Distinct canonical pickups duplicated one crafted birth identity.");
                    batch.Keys.Add(pickup, new PortablePickupKey {
                        Crafted = crafted, Prefab = pickup.KPrefabID.PrefabTag.ToString(), Element = (int)element.ElementID,
                        Cell = pickup.cachedCell, Units = element.Units, Mass = element.Mass,
                        Temperature = element.Temperature, UnreservedAmount = pickup.UnreservedFetchAmount,
                        DiseaseIdx = element.DiseaseIdx, DiseaseCount = element.DiseaseCount });
                }
            if (Interlocked.CompareExchange(ref _batch, batch, null) != null)
                throw new InvalidOperationException("Canonical fetch pickup batches cannot overlap.");
            __state = batch;
        }

        internal static Exception UpdatePickupsFinalizer(Exception __exception, PickupBatchState __state)
        {
            if (__state == null) return __exception;
            if (!ReferenceEquals(Interlocked.CompareExchange(ref _batch, null, __state), __state))
                return __exception ?? new InvalidOperationException("Canonical fetch pickup batch lost its failure boundary.");
            // GlobalJobManager has joined every worker before UpdatePickups
            // returns. Refuse the resulting candidate cache on this caller's
            // thread, before any FindFetchTarget/Reservation/Take can use it.
            return __exception ?? Volatile.Read(ref __state.Failure);
        }

        private static void ValidateDelegate(MethodInfo target)
        {
            FieldInfo field = target.DeclaringType.GetField("CompareInst",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingFieldException(target.DeclaringType.FullName, "CompareInst");
            if (field.FieldType != typeof(Comparison<FetchManager.Pickup>)
                || field.GetValue(null) is not Comparison<FetchManager.Pickup> compare
                || compare.Method != target || compare.Target != null)
                throw new InvalidOperationException("Native fetch Sort delegate changed: " + target + ".");
        }

        internal static void ComparePostfix(FetchManager.Pickup __0,
            FetchManager.Pickup __1, ref int __result)
        {
            if (__result != 0 || !CanonicalSessionWindow.IsOpen
                || ReferenceEquals(__0.pickupable, __1.pickupable))
                return;
            PickupBatchState batch = Volatile.Read(ref _batch)
                ?? throw new InvalidOperationException("Canonical fetch comparison lacks its job failure boundary.");
            try { __result = ComparePortable(__0, __1, batch); }
            catch (InvalidOperationException failure)
            {
                // Throwing here could reach a background job, whose native
                // catcher only logs the error and does not reject the result.
                // Finish the batch, then propagate it from UpdatePickups.
                Interlocked.CompareExchange(ref batch.Failure, failure, null);
                __result = 0;
            }
        }

        private static int ComparePortable(FetchManager.Pickup left, FetchManager.Pickup right, PickupBatchState batch)
        {
            Pickupable a = left.pickupable;
            Pickupable b = right.pickupable;
            if (ReferenceEquals(a, null) || ReferenceEquals(b, null)
                || !batch.Keys.TryGetValue(a, out PortablePickupKey aKey)
                || !batch.Keys.TryGetValue(b, out PortablePickupKey bKey))
                throw new InvalidOperationException("Native fetch tie has an incomplete pickup identity.");
            int order = StringComparer.Ordinal.Compare(aKey.Prefab, bKey.Prefab);
            if (order == 0) order = aKey.Element.CompareTo(bKey.Element);
            if (order == 0) order = aKey.Cell.CompareTo(bKey.Cell);
            if (order == 0) order = left.tagBitsHash.CompareTo(right.tagBitsHash);
            if (order == 0) order = CompareFloat(aKey.Units, bKey.Units);
            if (order == 0) order = CompareFloat(aKey.Mass, bKey.Mass);
            if (order == 0) order = CompareFloat(aKey.Temperature, bKey.Temperature);
            if (order == 0) order = CompareFloat(aKey.UnreservedAmount, bKey.UnreservedAmount);
            if (order == 0) order = aKey.DiseaseIdx.CompareTo(bKey.DiseaseIdx);
            if (order == 0) order = aKey.DiseaseCount.CompareTo(bKey.DiseaseCount);
            if (order != 0) return order;
            // Birth wins over saved ids: Host-born and Client snapshot-loaded
            // instances of the same output must retain one canonical order.
            if (aKey.Crafted != null && bKey.Crafted != null)
                return aKey.Crafted.CompareTo(bKey.Crafted);
            KPrefabID leftPrefab = a.KPrefabID;
            KPrefabID rightPrefab = b.KPrefabID;
            bool leftLoaded = LoadedPrefabIdentity.TryGetSavedIdForCanonicalFetch(leftPrefab, out int leftSavedId);
            bool rightLoaded = LoadedPrefabIdentity.TryGetSavedIdForCanonicalFetch(rightPrefab, out int rightSavedId);
            if ((aKey.Crafted != null || leftLoaded) && (bKey.Crafted != null || rightLoaded))
            {
                if (aKey.Crafted != null || bKey.Crafted != null)
                    return aKey.Crafted != null ? 1 : -1;
                order = leftSavedId.CompareTo(rightSavedId);
                if (order != 0) return order;
            }
            // Two distinct stacks with identical portable state have no proven
            // cross-peer identity. Returning zero would retain local registry
            // history; dynamic KPrefabID and Unity handles cannot resolve it.
            throw new InvalidOperationException("Ambiguous canonical fetch pickups: prefab="
                + aKey.Prefab + ", element=" + aKey.Element
                + ", cell=" + aKey.Cell + "; no distinct portable ordering key.");
        }

        private static int CompareFloat(float left, float right)
        {
            if (float.IsNaN(left) || float.IsInfinity(left)
                || float.IsNaN(right) || float.IsInfinity(right))
                throw new InvalidOperationException("Native fetch pickup has a non-finite physical value.");
            return unchecked((uint)BitConverter.SingleToInt32Bits(left)).CompareTo(
                unchecked((uint)BitConverter.SingleToInt32Bits(right)));
        }
    }
}
