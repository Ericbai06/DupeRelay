using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>Samples world carried-item bones before their native cell-change pump.</summary>
    internal static class CanonicalCarriedTrackerClock
    {
        private static readonly HashSet<KBatchedAnimTracker> Candidates = new();
        private static readonly HashSet<KBatchedAnimTracker> Initialized = new();
        private static readonly HashSet<KBatchedAnimTracker> Initializing = new();
        private static readonly HashSet<KBatchedAnimTracker> Retired = new();
        private static readonly HashSet<KBatchedAnimTracker> Carried = new();
        private static readonly Action<KBatchedAnimTracker> Start = AccessTools.MethodDelegate<Action<KBatchedAnimTracker>>(
            AccessTools.DeclaredMethod(typeof(KBatchedAnimTracker), "Start", Type.EmptyTypes));
        private static readonly Action<KBatchedAnimTracker> UpdateFrame = AccessTools.MethodDelegate<Action<KBatchedAnimTracker>>(
            AccessTools.DeclaredMethod(typeof(KBatchedAnimTracker), "UpdateFrame", Type.EmptyTypes));
        private static readonly FieldInfo FrameIndex = AccessTools.Field(typeof(KAnimControllerBase), "curAnimFrameIdx");
        private static readonly FieldInfo Alive = AccessTools.Field(typeof(KBatchedAnimTracker), "alive");
        private static readonly FieldInfo Batch = AccessTools.Field(typeof(KBatchedAnimController), "batch");

        internal static bool IsWorldHeatCandidate(KBatchedAnimTracker tracker)
            => tracker != null && tracker.GetComponent<Pickupable>() != null
                && tracker.GetComponent<SimTemperatureTransfer>() != null
                && tracker.GetComponent<EntityPreview>() == null
                && tracker.GetComponent<RectTransform>() == null
                && !IsUi(tracker.controller) && !IsUi(tracker.GetComponent<KBatchedAnimController>());

        private static bool IsUi(KBatchedAnimController controller)
            => controller != null && (controller.visibilityType == KAnimControllerBase.VisibilityType.Always
                || controller.materialType == KAnimBatchGroup.MaterialType.UI);

        internal static void Register(KBatchedAnimTracker tracker)
        {
            // Storage/controller are dynamic: a tracker started before pickup
            // must remain discoverable when it later becomes a carried item.
            if (!Retired.Contains(tracker) && IsWorldHeatCandidate(tracker))
            {
                Candidates.Add(tracker);
                Storage owner = tracker.GetComponent<Pickupable>().storage;
                if (owner != null && owner.GetComponent<MinionIdentity>() != null) Carried.Add(tracker);
            }
        }

        internal static void Remove(KBatchedAnimTracker tracker)
        { Candidates.Remove(tracker); Initialized.Remove(tracker); Initializing.Remove(tracker); Retired.Remove(tracker); Carried.Remove(tracker); }

        internal static bool AllowStart(KBatchedAnimTracker tracker)
            => !Carried.Contains(tracker) || Initializing.Contains(tracker)
                || !Initialized.Contains(tracker) && !Retired.Contains(tracker);

        internal static void Started(KBatchedAnimTracker tracker)
        { if (IsWorldHeatCandidate(tracker)) Initialized.Add(tracker); Register(tracker); }

        internal static void Added(GameObject item)
        {
            if (item == null) return;
            foreach (KBatchedAnimTracker tracker in item.GetComponents<KBatchedAnimTracker>()) Register(tracker);
        }

        internal static void BeforeRemove(GameObject item)
        {
            KBatchedAnimTracker tracker = item == null ? null : item.GetComponent<KBatchedAnimTracker>();
            if (tracker != null && IsWorldHeatCandidate(tracker))
            { Register(tracker); Candidates.Remove(tracker); Retired.Add(tracker); }
        }

        internal static bool AllowLateUpdate(KBatchedAnimTracker tracker)
        {
            if (!IsWorldHeatCandidate(tracker)) return true;
            Register(tracker);
            // Keep suppressing a dropped tracker's stale parent until native
            // destruction removes it. The SIM driver rechecks its actual owner.
            return !Carried.Contains(tracker)
                || !CanonicalSessionWindow.IsOpen && !NativeHarmonyBootstrap.TerminalWorldBlocksSimulation();
        }

        internal static void Drive()
        {
            if (!CanonicalSessionWindow.IsOpen || NativeHarmonyBootstrap.TerminalWorldBlocksSimulation()) return;
            if (!NativeHarmonyBootstrap.IsExecutingCanonicalTick)
                throw new InvalidOperationException("Carried tracker drive needs the canonical execution lease.");
            var ordered = new SortedDictionary<long, Storage>();
            Candidates.RemoveWhere(tracker => tracker == null);
            foreach (KBatchedAnimTracker tracker in Candidates)
            {
                if (!IsWorldHeatCandidate(tracker) || Retired.Contains(tracker) || !tracker.gameObject.activeInHierarchy) continue;
                Storage storage = tracker.GetComponent<Pickupable>().storage;
                if (storage == null || storage.GetComponent<MinionIdentity>() == null) continue;
                NativeIdentity carrier = storage.GetComponent<NativeIdentity>();
                if (carrier == null || carrier.NetId <= 0 || carrier.LifecycleRevision <= 0)
                    throw new InvalidOperationException("World carried tracker carrier has no canonical identity.");
                if (ordered.TryGetValue(carrier.NetId, out Storage prior) && !ReferenceEquals(prior, storage))
                    throw new InvalidOperationException("Distinct carrier storages share one canonical identity.");
                ordered[carrier.NetId] = storage;
            }
            foreach (Storage storage in ordered.Values)
            {
                // Native MinionBrain creates one tracker per Storage.items
                // entry. Preserve that original stored-item order; never sort
                // resource objects by a local Unity instance id or sim handle.
                GameObject[] items = storage.items.ToArray();
                foreach (GameObject item in items)
                {
                    if (item == null) continue;
                    foreach (KBatchedAnimTracker tracker in item.GetComponents<KBatchedAnimTracker>())
                    {
                        if (!Candidates.Contains(tracker) || Retired.Contains(tracker) || !IsWorldHeatCandidate(tracker)
                            || !ReferenceEquals(tracker.GetComponent<Pickupable>().storage, storage)) continue;
                        if (!Initialized.Contains(tracker))
                        {
                            Initializing.Add(tracker);
                            try { Start(tracker); Started(tracker); }
                            finally { Initializing.Remove(tracker); }
                        }
                        if (!tracker.enabled || !tracker.gameObject.activeInHierarchy) continue;
                        KBatchedAnimController controller = tracker.controller;
                        if (controller == null || !ReferenceEquals(controller.gameObject, storage.gameObject)) continue;
                        if (IsUi(controller)) continue;
                        if (controller.CurrentAnim != null && !controller.IsStopped()
                            && !CanonicalAnimationClock.TrySynchronizeWorldController(controller))
                            throw new InvalidOperationException("Active carried-item animation has no canonical animation-event clock.");
                        // Refresh only the stock pure bone index, bypassing
                        // UpdateAnim's camera gate and animation event writes.
                        FrameIndex.SetValue(controller, controller.GetFrameIdx(controller.GetElapsedTime(), true));
                        if (controller.CurrentAnim != null && Batch.GetValue(controller) == null)
                            throw new InvalidOperationException("Carried-item bone sample has no native animation batch.");
                        UpdateFrame(tracker);
                        if (!(bool)Alive.GetValue(tracker)) tracker.enabled = false;
                    }
                }
            }
        }
    }
}
