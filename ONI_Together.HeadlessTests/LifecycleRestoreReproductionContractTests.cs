using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// A joiner reproduces the host's <c>entity.lifecycle/v1</c> seal exactly when
/// every entry the snapshot left Bound comes back Bound, and not otherwise --
/// and when it does not, the failure must name the entry.
/// </summary>
/// <remarks>
/// This is the shape of the defect that stopped the second generation of a
/// two-machine session dead. The restore turns every Bound entry into
/// Allocated + RequiresNativeRestoreBinding and waits for the world load to
/// hand its identity back; an object that arrives carrying no identity says
/// nothing at all, so a single entry that never re-bound surfaced only as two
/// unequal 32-byte digests, a terminal client epoch, and nothing else in either
/// log. Both halves are pinned here: that a complete re-bind reproduces the
/// seal, and that an incomplete one is described entry by entry.
/// </remarks>
internal static class LifecycleRestoreReproductionContractTests
{
    internal static void VerifyAll()
    {
        ACompleteRebindReproducesTheHostSeal();
        AMissingRebindBreaksTheSealAndIsNamed();
        AnAllocatorFrontierDriftIsNamed();
    }

    private static void ACompleteRebindReproducesTheHostSeal()
    {
        LifecycleRegistry host = CreateBoundRegistry();
        LifecycleRegistrySnapshot snapshot = host.CaptureSnapshot();
        ImmutablePayload expected = Seal(host);

        LifecycleRegistry joiner = NewRegistry();
        joiner.RestoreSnapshot(snapshot);
        foreach (LifecycleSnapshotEntry entry in snapshot.Entries)
            RebindAfterLoad(joiner, entry);

        Require(Same(expected, Seal(joiner)),
            "a complete re-bind did not reproduce the host lifecycle seal");
        Require(LifecycleRegistryDifference.Describe(
                    snapshot, joiner.CaptureSnapshot())
                .Contains("every lifecycle entry matches", StringComparison.Ordinal),
            "a complete re-bind was reported as a difference");
    }

    private static void AMissingRebindBreaksTheSealAndIsNamed()
    {
        LifecycleRegistry host = CreateBoundRegistry();
        LifecycleRegistrySnapshot snapshot = host.CaptureSnapshot();
        ImmutablePayload expected = Seal(host);

        LifecycleRegistry joiner = NewRegistry();
        joiner.RestoreSnapshot(snapshot);
        // Every entry but the last one hands its identity back: exactly what a
        // world whose objects lost one serialised identity does, in silence.
        for (int index = 0; index < snapshot.Entries.Count - 1; index++)
            RebindAfterLoad(joiner, snapshot.Entries[index]);

        Require(!Same(expected, Seal(joiner)),
            "an entry that never re-bound still reproduced the seal");
        string difference = LifecycleRegistryDifference.Describe(
            snapshot, joiner.CaptureSnapshot());
        LifecycleSnapshotEntry missed =
            snapshot.Entries[snapshot.Entries.Count - 1];
        Require(difference.Contains(
                    "entity " + missed.Identity.NetId + "/"
                    + missed.Identity.Revision, StringComparison.Ordinal),
            "the lifecycle difference did not name the entry that never"
            + " re-bound: " + difference);
        Require(difference.Contains(
                    "expected state Bound but observed Allocated",
                    StringComparison.Ordinal),
            "the lifecycle difference did not say what moved: " + difference);
    }

    private static void AnAllocatorFrontierDriftIsNamed()
    {
        LifecycleRegistry host = CreateBoundRegistry();
        LifecycleRegistrySnapshot snapshot = host.CaptureSnapshot();
        var drifted = new LifecycleRegistrySnapshot(
            LifecycleRegistrySnapshot.CurrentSchemaVersion,
            new EntityIdAllocatorSnapshot(
                EntityIdAllocatorSnapshot.CurrentSchemaVersion,
                snapshot.Allocator.NextNetId + 7),
            snapshot.Entries);
        string difference = LifecycleRegistryDifference.Describe(
            snapshot, drifted);
        Require(difference.Contains("the allocator frontier expected",
                StringComparison.Ordinal),
            "an allocator frontier drift was not named: " + difference);
    }

    private static LifecycleRegistry CreateBoundRegistry()
    {
        LifecycleRegistry registry = NewRegistry();
        foreach (EntityLifecycleIdentity identity in new[]
                 {
                     Identity(1, EntityFamily.Building, 4242),
                     Identity(2, EntityFamily.Building, 4242),
                     Identity(3, EntityFamily.GenericPrefab, 9191),
                 })
        {
            registry.Admit(identity);
            registry.Bind(identity, new ExpectedBindingDescriptor(identity));
        }
        return registry;
    }

    private static void RebindAfterLoad(
        LifecycleRegistry registry, LifecycleSnapshotEntry entry)
    {
        if (entry.State != LifecycleState.Bound) return;
        registry.BindAfterNativeRestore(
            entry.Identity, new ExpectedBindingDescriptor(entry.Identity));
    }

    private static LifecycleRegistry NewRegistry()
        => new LifecycleRegistry(new EntityIdAllocator(), new RecordingSink());

    private static EntityLifecycleIdentity Identity(
        long netId, EntityFamily family, int prefabHash)
        => new EntityLifecycleIdentity(
            netId, 1, new EntityAllocationDescriptor(family, prefabHash, 0));

    private static ImmutablePayload Seal(LifecycleRegistry registry)
        => new LifecycleStateHashContributor(registry).CaptureCanonicalState();

    private static bool Same(ImmutablePayload left, ImmutablePayload right)
    {
        byte[] a = left.ToArray();
        byte[] b = right.ToArray();
        if (a.Length != b.Length) return false;
        for (int index = 0; index < a.Length; index++)
            if (a[index] != b[index]) return false;
        return true;
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private sealed class RecordingSink : ILifecycleEventSink
    {
        public void Record(
            ONI_Together.Multiplayer.GameBridge.Entity.LifecycleEvent lifecycleEvent)
        {
        }
    }
}
