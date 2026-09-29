using System;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    internal static class CanonicalStorageTileSelection
    {
        internal static bool Prefix(StorageTile.Instance __instance, ref Tag __result)
        {
            if (!CanonicalSessionWindow.IsOpen) return true;
            var tags = __instance.treeFilterable.GetTags();
            __result = StorageTile.INVALID_TAG;
            if (tags == null || tags.Count == 0) return false;
            // This getter also drives IsPendingChange and ApplySettings. Its
            // original IEnumerable.GetRandom creates a fresh System.Random,
            // so a repeated query can change which work/filter it selects.
            // Tag names are internal identities, compared without locale.
            bool found = false;
            foreach (Tag tag in tags)
                if (!found || string.Compare(tag.Name, __result.Name, StringComparison.Ordinal) < 0)
                {
                    __result = tag;
                    found = true;
                }
            return false;
        }
    }
}
