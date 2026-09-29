using System;
using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using HarmonyLib;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Replaces Diggable's render-clocked unstable-ground coroutine with a
    /// deduplicated recheck dispatched from canonical simulation sub-steps.
    /// </summary>
    internal static class CanonicalUnstableDigRecheck
    {
        private const float RecheckDelaySeconds = 2f;
        private static readonly CanonicalOrderedDueQueue<Diggable> Pending = new();
        private static readonly MethodInfo RefreshSolidState = AccessTools.Method(
            typeof(Diggable), "OnSolidChanged", new[] { typeof(object) })
            ?? throw new MissingMethodException(typeof(Diggable).FullName, "OnSolidChanged");
        private static readonly object[] NullEventData = { null };

        /// <summary>
        /// Keeps vanilla coroutine timing outside a multiplayer session. In a
        /// session, the callback is instead due after two game-clock seconds
        /// and runs in stable prefab-identity order on a canonical sub-step.
        /// </summary>
        internal static bool PeriodicRecheckPrefix(
            Diggable __instance,
            ref IEnumerator __result)
        {
            if (!CanonicalSessionWindow.IsOpen) return true;
            Schedule(__instance);
            __result = CompletedCoroutine();
            return false;
        }

        internal static void Drive()
        {
            if (!CanonicalSessionWindow.IsOpen || !CanonicalSubStepWindow.IsDriving)
                return;

            float now = CanonicalWallClock.Now;
            foreach (CanonicalOrderedDueQueue<Diggable>.Entry entry
                in Pending.TakeDue(now, RecheckDelaySeconds))
            {
                Diggable diggable = entry.Value;
                // A world reload can destroy a pending object before its
                // deadline. A destroyed Unity object compares equal to null.
                if (diggable == null) continue;
                int currentId = RequireStableIdentity(diggable);
                if (currentId != entry.StableId)
                    throw new InvalidOperationException(
                        "A pending unstable-dig recheck changed prefab identity: "
                        + entry.StableId + " -> " + currentId);

                try
                {
                    RefreshSolidState.Invoke(diggable, NullEventData);
                }
                catch (TargetInvocationException error) when (error.InnerException != null)
                {
                    ExceptionDispatchInfo.Capture(error.InnerException).Throw();
                    throw;
                }
            }
        }

        internal static void Reset() => Pending.Clear();

        private static void Schedule(Diggable diggable)
        {
            if (diggable == null) return;
            int stableId = RequireStableIdentity(diggable);

            // If a world reload reused a saved identity, discard the dead
            // object's old deadline before accepting the new live object.
            if (Pending.TryGet(stableId, out CanonicalOrderedDueQueue<Diggable>.Entry old)
                && old.Value == null)
                Pending.Remove(stableId);

            float now = CanonicalWallClock.Now;
            float dueAt = CanonicalWallClock.IsReading(now)
                ? now + RecheckDelaySeconds
                : CanonicalWallClock.Unavailable;
            Pending.Schedule(stableId, diggable, dueAt);
        }

        private static int RequireStableIdentity(Diggable diggable)
        {
            KPrefabID prefab = diggable.GetComponent<KPrefabID>();
            if (prefab == null || prefab.conflicted
                || prefab.InstanceID == 0
                || prefab.InstanceID == KPrefabID.InvalidInstanceID)
                throw new InvalidOperationException(
                    "Cannot canonically schedule an unstable Diggable without a unique saved prefab identity: "
                    + diggable.name);
            return prefab.InstanceID;
        }

        private static IEnumerator CompletedCoroutine()
        {
            yield break;
        }
    }
}
