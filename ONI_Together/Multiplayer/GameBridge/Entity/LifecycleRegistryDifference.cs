using System;
using System.Collections.Generic;
using System.Globalization;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    /// <summary>
    /// Names the entries two lifecycle registry snapshots disagree about.
    /// </summary>
    /// <remarks>
    /// <c>entity.lifecycle/v1</c> is a digest over the whole registry, so a
    /// joiner whose restore fails to reproduce it learns only that *something*
    /// about the entity lifecycle moved. Every real cause -- an entry that
    /// never got its native re-bind, an id the loaded world does not carry, an
    /// allocator frontier that drifted -- is a single field on a single entry,
    /// and there is no way to see which from two 32-byte hashes. Rebuilding the
    /// mod with a print in it was the only way to find out, once per attempt,
    /// on a two-machine rig where one attempt costs ten minutes.
    /// </remarks>
    public static class LifecycleRegistryDifference
    {
        /// <summary>Maximum entries named before the description is elided.</summary>
        private const int MaximumNamedEntries = 24;

        public static string Describe(
            LifecycleRegistrySnapshot expected,
            LifecycleRegistrySnapshot observed)
        {
            if (expected == null) return "the expected lifecycle snapshot is absent.";
            if (observed == null) return "the observed lifecycle snapshot is absent.";
            var differences = new List<string>();
            if (expected.Allocator.NextNetId != observed.Allocator.NextNetId)
            {
                differences.Add(
                    "the allocator frontier expected "
                    + Number(expected.Allocator.NextNetId)
                    + " but observed " + Number(observed.Allocator.NextNetId));
            }
            Dictionary<long, LifecycleSnapshotEntry> right = Index(observed);
            foreach (LifecycleSnapshotEntry entry in expected.Entries)
            {
                if (!right.TryGetValue(entry.Identity.NetId, out LifecycleSnapshotEntry theirs))
                {
                    differences.Add(Name(entry) + " is missing after the restore");
                    continue;
                }
                right.Remove(entry.Identity.NetId);
                string mismatch = DescribeEntry(entry, theirs);
                if (mismatch != null) differences.Add(mismatch);
            }
            foreach (LifecycleSnapshotEntry entry in right.Values)
                differences.Add(Name(entry) + " appeared after the restore");
            if (differences.Count == 0)
                return "every lifecycle entry matches; the encoding differs.";
            int named = Math.Min(differences.Count, MaximumNamedEntries);
            string text = string.Join(
                "; ", differences.GetRange(0, named).ToArray());
            return differences.Count > named
                ? text + "; and " + Number(differences.Count - named)
                    + " further entries."
                : text + ".";
        }

        private static string DescribeEntry(
            LifecycleSnapshotEntry expected,
            LifecycleSnapshotEntry observed)
        {
            if (expected.State != observed.State)
            {
                return Name(expected) + " expected state " + expected.State
                    + " but observed " + observed.State
                    + (observed.State == LifecycleState.Allocated
                        && expected.State == LifecycleState.Bound
                        ? " (the loaded world never handed its identity back)"
                        : string.Empty);
            }
            if (expected.Identity.Revision != observed.Identity.Revision)
            {
                return Name(expected) + " expected revision "
                    + Number(expected.Identity.Revision) + " but observed "
                    + Number(observed.Identity.Revision);
            }
            if (expected.Identity.Descriptor.PrefabHash
                != observed.Identity.Descriptor.PrefabHash)
            {
                return Name(expected) + " expected prefab hash "
                    + Number(expected.Identity.Descriptor.PrefabHash)
                    + " but observed "
                    + Number(observed.Identity.Descriptor.PrefabHash);
            }
            if (expected.Identity.Descriptor.WorldId
                != observed.Identity.Descriptor.WorldId)
            {
                return Name(expected) + " expected world "
                    + Number(expected.Identity.Descriptor.WorldId)
                    + " but observed "
                    + Number(observed.Identity.Descriptor.WorldId);
            }
            if (expected.Identity.Descriptor.Family
                != observed.Identity.Descriptor.Family)
            {
                return Name(expected) + " expected family "
                    + expected.Identity.Descriptor.Family + " but observed "
                    + observed.Identity.Descriptor.Family;
            }
            return null;
        }

        private static Dictionary<long, LifecycleSnapshotEntry> Index(
            LifecycleRegistrySnapshot snapshot)
        {
            var index = new Dictionary<long, LifecycleSnapshotEntry>();
            foreach (LifecycleSnapshotEntry entry in snapshot.Entries)
                index[entry.Identity.NetId] = entry;
            return index;
        }

        private static string Name(LifecycleSnapshotEntry entry)
            => "entity " + Number(entry.Identity.NetId) + "/"
                + Number(entry.Identity.Revision) + " ("
                + entry.Identity.Descriptor.Family + " prefab "
                + Number(entry.Identity.Descriptor.PrefabHash) + " world "
                + Number(entry.Identity.Descriptor.WorldId) + ")";

        private static string Number(long value)
            => value.ToString(CultureInfo.InvariantCulture);
    }
}
