using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    // Only exact native factory outputs and their clones enter this set. UI previews retain their
    // normal animation, validity and tag data, without joining the physical sim
    // or consuming a saved gameplay prefab identity on just one peer.
    internal static class NativeEntityPreviewIsolation
    {
        private sealed class FactoryPreview { }
        private static readonly ConditionalWeakTable<GameObject, FactoryPreview> FactoryPreviews = new();

        internal static void Install(HarmonyLib.Harmony harmony, NativeHarmonyTargetCatalog catalog)
        {
            harmony.Patch(catalog.Get("preview.factory"),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(NativeEntityPreviewIsolation), nameof(FactoryPostfix))));
            harmony.Patch(catalog.Get("preview.instantiate"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeEntityPreviewIsolation), nameof(InstantiatePrefix))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(NativeEntityPreviewIsolation), nameof(InstantiatePostfix))));
        }

        internal static void FactoryPostfix(GameObject __result)
        {
            if (__result == null || __result.GetComponent<EntityPreview>() == null)
                throw new InvalidOperationException("Native preview factory returned no EntityPreview prefab.");
            SimTemperatureTransfer thermal = __result.GetComponent<SimTemperatureTransfer>();
            if (__result.activeInHierarchy || (thermal != null && thermal.isSpawned))
                throw new InvalidOperationException("Native preview must be isolated before activation or thermal registration.");
            KPrefabID identity = __result.GetComponent<KPrefabID>()
                ?? throw new InvalidOperationException("Native preview factory returned no prefab tag identity.");
            // The native factory already uses this same immediate removal helper
            // for SaveLoadRoot and KSelectable. No chunk is added then removed.
            __result.UpdateComponentRequirement<SimTemperatureTransfer>(required: false);
            identity.InstanceID = KPrefabID.InvalidInstanceID;
            FactoryPreviews.GetValue(__result, _ => new FactoryPreview());
        }

        internal static void InstantiatePrefix(GameObject original, ref bool initialize_id, out bool __state)
        {
            __state = original != null && FactoryPreviews.TryGetValue(original, out _);
            if (__state) initialize_id = false;
        }

        internal static void InstantiatePostfix(GameObject __result, bool __state)
        {
            // Util runs the prefab instantiateFn before returning an inactive
            // clone. Recheck after it, before SetPreview can activate the clone.
            if (__state && __result != null) FactoryPostfix(__result);
        }
    }
}
