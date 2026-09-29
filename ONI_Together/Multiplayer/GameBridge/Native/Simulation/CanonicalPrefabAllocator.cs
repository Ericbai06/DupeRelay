using System;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    internal static class CanonicalPrefabAllocator
    {
        internal static void AfterLoadSettings()
        {
            if (!CanonicalSessionWindow.IsOpen) return;
            // Game.LoadSettings has just deserialized this save's frontier
            // into preferences. Its original body never updates the allocator
            // that Game.OnPrefabInit previously read from local preferences.
            int saved = KPlayerPrefs.GetInt(Game.NextUniqueIDKey, 0);
            if (saved < 0)
                throw new InvalidOperationException("Saved prefab allocator is invalid.");
            int previous = KPrefabID.NextUniqueID;
            KPrefabID.NextUniqueID = saved;
            Diagnostics.ProductionLog.Log("[prefab-id] restored allocator from loaded settings: previous="
                + previous + " next=" + saved + ".");
        }
    }
}
