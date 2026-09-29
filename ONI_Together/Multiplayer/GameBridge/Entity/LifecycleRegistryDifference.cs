using System;
using System.Collections.Generic;
using System.Globalization;
using ONI_Together.Multiplayer.Common.Protocol;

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
                return DescribeNoEntryDifference(expected, observed);
            int named = Math.Min(differences.Count, MaximumNamedEntries);
            string text = string.Join(
                "; ", differences.GetRange(0, named).ToArray());
            return differences.Count > named
                ? text + "; and " + Number(differences.Count - named)
                    + " further entries."
                : text + ".";
        }

        /// <summary>
        /// What to say when nothing above disagreed.
        /// </summary>
        /// <remarks>
        /// This used to assert "the encoding differs", on the assumption that
        /// nothing would ask for a description unless the two registries had
        /// already encoded to unequal bytes. That assumption is false: the one
        /// production caller attaches this to <em>every</em> post-native
        /// deterministic restore failure, and most of those have nothing to do
        /// with the lifecycle at all. A host's first join point failed on an
        /// armed native step plan and read back "every lifecycle entry matches;
        /// the encoding differs", which sent the next reader looking for an
        /// order-dependent codec that does not exist.
        ///
        /// The comparisons above are strictly stronger than the codec: every
        /// field <see cref="EntitySnapshotCodec.EncodeLifecycle"/> writes is
        /// compared here, plus the allocator frontier, which it does not write.
        /// So "no differences" already implies equal bytes. Rather than assert
        /// that, this measures it -- and if the two ever do disagree, that is a
        /// finding about the codec and says so instead of guessing.
        /// </remarks>
        private static string DescribeNoEntryDifference(
            LifecycleRegistrySnapshot expected,
            LifecycleRegistrySnapshot observed)
        {
            ImmutablePayload left = EntitySnapshotCodec.EncodeLifecycle(expected);
            ImmutablePayload right = EntitySnapshotCodec.EncodeLifecycle(observed);
            return left.Equals(right)
                ? "every lifecycle entry matches and both registries encode to"
                    + " the same " + Number(left.Length) + " bytes, so whatever"
                    + " this is attached to did not move the entity lifecycle."
                : "every lifecycle entry matches and yet the two registries"
                    + " encode differently, " + Number(left.Length)
                    + " bytes against " + Number(right.Length)
                    + ": the codec reads something no comparison here does.";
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
