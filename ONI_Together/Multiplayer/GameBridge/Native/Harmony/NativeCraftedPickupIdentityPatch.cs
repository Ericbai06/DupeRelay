using System;
using System.Collections.Generic;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeCraftedPickupIdentityPatch
    {
        internal const string CompleteTarget = "craft.complete-working-order", SpawnTarget = "craft.spawn-products";
        [ThreadStatic] private static Completion _active;
        internal sealed class Completion
        {
            internal Completion Previous;
            internal ComplexFabricator Producer;
            internal NativeIdentity Identity;
            internal SyncTargetId Target;
            internal ComplexRecipe Recipe;
            internal long Serial;
            internal List<GameObject> Products;
        }
        internal static bool IsCompletionActive => _active != null;
        internal static void Install(HarmonyLib.Harmony harmony, NativeHarmonyTargetCatalog catalog)
        {
            harmony.Patch(catalog.Get(CompleteTarget),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeCraftedPickupIdentityPatch), nameof(CompletePrefix))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(NativeCraftedPickupIdentityPatch), nameof(CompletePostfix))),
                finalizer: new HarmonyMethod(AccessTools.Method(typeof(NativeCraftedPickupIdentityPatch), nameof(CompleteFinalizer))));
            harmony.Patch(catalog.Get(SpawnTarget),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(NativeCraftedPickupIdentityPatch), nameof(SpawnPostfix))));
        }
        internal static void CompletePrefix(ComplexFabricator __instance, out Completion __state)
        {
            __state = null;
            if (!CanonicalSessionWindow.IsOpen || !NativeHarmonyBootstrap.IsExecutingCanonicalTick
                || __instance == null || __instance.GetComponent<EntityPreview>() != null) return;
            ComplexRecipe recipe = __instance.CurrentWorkingOrder;
            if (recipe == null || !ProducesEquipment(recipe)) return;
            if (_active != null && ReferenceEquals(_active.Producer, __instance))
                throw new InvalidOperationException("Canonical craft completion cannot reenter its producer.");
            if (!NativeWorldProposalTargetCapture.TryCapture(__instance.gameObject, CommandScope.Building, out SyncTargetId target))
                throw new InvalidOperationException("Canonical equipment producer has no exact admitted identity.");
            NativeIdentity identity = __instance.GetComponent<NativeIdentity>();
            if (identity == null || identity.NetId != target.NetId || identity.LifecycleRevision != target.LifecycleRevision)
                throw new InvalidOperationException("Canonical equipment producer lost its exact identity view.");
            var state = new Completion { Previous = _active, Producer = __instance, Identity = identity,
                Target = target, Recipe = recipe, Serial = identity.PreviewNextCraftOrder() };
            _active = state; __state = state;
        }
        private static bool ProducesEquipment(ComplexRecipe recipe)
        {
            foreach (var result in recipe.results)
                if (Assets.GetPrefab(result.material)?.GetComponent<Equippable>() != null) return true;
            return false;
        }
        internal static void SpawnPostfix(ComplexFabricator __instance, ComplexRecipe recipe, List<GameObject> __result)
        {
            Completion state = _active;
            if (state == null || !ReferenceEquals(state.Producer, __instance)) return;
            if (!ReferenceEquals(state.Recipe, recipe) || state.Products != null || __result == null)
                throw new InvalidOperationException("Canonical craft result does not match its exact completion transaction.");
            state.Products = new List<GameObject>(__result);
        }
        internal static void CompletePostfix(Completion __state)
        {
            if (__state == null) return;
            if (!ReferenceEquals(_active, __state) || __state.Products == null || __state.Identity.PreviewNextCraftOrder() != __state.Serial)
                throw new InvalidOperationException("Canonical craft completion has no complete original result batch.");
            var assignments = new List<(NativeIdentity View, NativeCraftedPickupKey Key)>();
            var distinct = new HashSet<GameObject>();
            for (int index = 0; index < __state.Products.Count; index++)
            {
                GameObject product = __state.Products[index];
                if (product == null || !distinct.Add(product)) throw new InvalidOperationException("Canonical craft result contains a missing or repeated object.");
                if (product.GetComponent<Equippable>() == null) continue;
                Pickupable pickup = product.GetComponent<Pickupable>();
                if (pickup == null || pickup.OnTake != null || pickup.PrimaryElement.Units != 1f || product.GetComponent<EntityPreview>() != null)
                    throw new InvalidOperationException("Canonical crafted equipment is not an intact native unit pickup.");
                NativeIdentity view = product.AddOrGet<NativeIdentity>();
                int prefab = pickup.KPrefabID.PrefabTag.GetHashCode();
                if (view.ReadCraftedPickupKey(prefab) != null) throw new InvalidOperationException("Canonical result copied an existing birth identity.");
                assignments.Add((view, new NativeCraftedPickupKey(__state.Target.WorldId, __state.Target.NetId,
                    __state.Target.LifecycleRevision, __state.Serial, index, prefab)));
            }
            if (assignments.Count == 0) throw new InvalidOperationException("Canonical equipment recipe returned no equipment.");
            // No counter or birth is committed on cancellation, partial result or original exception.
            foreach (var assignment in assignments) assignment.View.AssignCraftedPickupKey(assignment.Key);
            __state.Identity.CompleteCraftOrder(__state.Serial);
#if DEBUG
            foreach (var assignment in assignments) { try { LogBirth(assignment.Key); } catch { /* Diagnostics do not reject a successful native completion. */ } }
#endif
        }
        internal static Exception CompleteFinalizer(Exception __exception, Completion __state)
        {
            if (__state != null) _active = __state.Previous;
            return __exception;
        }
        internal static NativeCraftedPickupKey CaptureKey(Pickupable pickup)
        {
            NativeIdentity identity = pickup.GetComponent<NativeIdentity>();
            NativeCraftedPickupKey key = identity?.ReadCraftedPickupKey(pickup.KPrefabID.PrefabTag.GetHashCode());
            if (key != null && (pickup.GetComponent<Equippable>() == null || pickup.OnTake != null || pickup.PrimaryElement.Units != 1f))
                throw new InvalidOperationException("Crafted pickup lost its intact native equipment identity.");
            return key;
        }
#if DEBUG
        private static int _loggedBirths;
        private static void LogBirth(NativeCraftedPickupKey key)
        {
            if (_loggedBirths++ >= 32) return;
            ONI_Together.Diagnostics.ProductionLog.Debug("[canonical-crafted-birth] world=" + key.World + " producer=" + key.Producer
                + " revision=" + key.Revision + " order=" + key.Order + " output=" + key.ProductOrdinal + " prefab=" + key.PrefabHash);
        }
#endif
    }
}
