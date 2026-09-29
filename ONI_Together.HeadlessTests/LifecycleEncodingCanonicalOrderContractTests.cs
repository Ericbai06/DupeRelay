using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// The lifecycle payload is written twice from the same list -- once as a
/// snapshot section by <c>EntitySnapshotCodec.EncodeLifecycle</c> and once as
/// the <c>entity.lifecycle/v1</c> seal contributor -- and both are canonical
/// only because <c>LifecycleRegistrySnapshot</c>'s own constructor orders its
/// entries by net id.
/// </summary>
/// <remarks>
/// That ordering is one <c>OrderBy</c> in a constructor, files away from either
/// reader, and nothing pinned it. A host's first join point read back "every
/// lifecycle entry matches; the encoding differs" and the obvious reading was
/// that the codec had a per-process input the seal did not. It does not: that
/// string was a hard-coded fallback for "no differences found", not a
/// measurement, and both readers walk the same ordered array. These pin the
/// property the string was wrongly suspected of breaking, so the next reader
/// gets an answer rather than a hypothesis.
///
/// Insertion order is genuinely the per-process quantity here. The registry
/// holds its entries in a <c>Dictionary&lt;long, Entry&gt;</c>, whose
/// enumeration order is its internal entry array -- insertion order, with freed
/// slots refilled -- so two peers that admitted the same ids in different
/// orders enumerate them differently. Everything downstream is canonical only
/// because nothing downstream reads that enumeration directly.
/// </remarks>
internal static class LifecycleEncodingCanonicalOrderContractTests
{
    internal static void VerifyAll()
    {
        TwoInsertionOrdersEncodeToTheSameBytes();
        TwoInsertionOrdersSealToTheSameBytes();
        TheSnapshotOrdersItsEntriesByNetId();
        ARestoredRegistryEncodesLikeTheOneItCameFrom();
        BothReadersWalkTheSnapshotsOwnOrderedEntries();
        NoEntryDifferenceIsReportedAsNoDifference();
        TheNoDifferenceVerdictIsMeasuredAndNotAsserted();
        AnEntryDifferenceIsStillNamed();
    }

    // Deliberately not consecutive and not in an order a dictionary would
    // happen to reproduce: ascending admission and this scrambled admission put
    // the same entries in different slots of the registry's internal entry
    // array, which is the only thing that differs between the two registries.
    private static readonly long[] Ascending =
        { 3, 17, 42, 108, 4096, 65537, 1_000_003 };

    private static readonly long[] Scrambled =
        { 65537, 3, 1_000_003, 108, 17, 4096, 42 };

    /// <remarks>
    /// Measured through <see cref="LifecycleRegistryDifference.Describe"/>
    /// rather than by calling the codec, because <c>EntitySnapshotCodec</c> is
    /// internal to the mod assembly and this one does not see its internals.
    /// Describe encodes both registries and reports whether the bytes matched,
    /// so pinning its verdict pins the codec -- and it is the surface a rig
    /// failure actually reads, which is where the wrong claim was read from.
    /// </remarks>
    private static void TwoInsertionOrdersEncodeToTheSameBytes()
    {
        RequireEncodingsAgree(
            Build(Ascending).CaptureSnapshot(),
            Build(Scrambled).CaptureSnapshot(),
            "the same logical lifecycle registry admitted in a different order");
    }

    private static void TwoInsertionOrdersSealToTheSameBytes()
    {
        Require(Same(Seal(Build(Ascending)), Seal(Build(Scrambled))),
            "entity.lifecycle/v1 sealed differently for the same logical"
            + " registry admitted in a different order, so the seal has been"
            + " passing only because two peers happened to share an order");
    }

    private static void TheSnapshotOrdersItsEntriesByNetId()
    {
        LifecycleRegistrySnapshot snapshot = Build(Scrambled).CaptureSnapshot();
        Require(snapshot.Entries.Count == Scrambled.Length,
            "the snapshot dropped or duplicated entries");
        for (int index = 1; index < snapshot.Entries.Count; index++)
        {
            Require(
                snapshot.Entries[index - 1].Identity.NetId
                    < snapshot.Entries[index].Identity.NetId,
                "the lifecycle snapshot's entries are not strictly ascending by"
                + " net id, which is the single stable key both the codec and"
                + " the seal contributor rely on");
        }
    }

    private static void ARestoredRegistryEncodesLikeTheOneItCameFrom()
    {
        LifecycleRegistry host = Build(Scrambled);
        LifecycleRegistrySnapshot snapshot = host.CaptureSnapshot();
        LifecycleRegistry joiner = NewRegistry();
        joiner.RestoreSnapshot(snapshot);
        foreach (LifecycleSnapshotEntry entry in snapshot.Entries)
            joiner.BindAfterNativeRestore(
                entry.Identity, new ExpectedBindingDescriptor(entry.Identity));
        RequireEncodingsAgree(snapshot, joiner.CaptureSnapshot(),
            "a registry restored from a snapshot against the registry the"
            + " snapshot was taken of");
        Require(Same(Seal(host), Seal(joiner)),
            "a registry restored from a snapshot sealed differently from the"
            + " registry the snapshot was taken of");
    }

    /// <summary>
    /// Neither reader may sort, group or re-key on its own.
    /// </summary>
    /// <remarks>
    /// Both are canonical for exactly one reason: they walk
    /// <c>snapshot.Entries</c>, which the snapshot constructor already ordered.
    /// A reader that reached past that -- to the registry's own dictionary, or
    /// to an ordering of its own -- would be canonical by coincidence or not at
    /// all, and the two would be free to drift apart from each other while both
    /// still looked ordered.
    /// </remarks>
    private static void BothReadersWalkTheSnapshotsOwnOrderedEntries()
    {
        RequireWalksSnapshotEntries(
            Body("ONI_Together/Multiplayer/GameBridge/Entity/EntitySnapshotCodec.cs",
                "EncodeLifecycle"),
            "EntitySnapshotCodec.EncodeLifecycle");
        RequireWalksSnapshotEntries(
            Body("ONI_Together/Multiplayer/GameBridge/Simulation/"
                + "LifecycleStateHashContributor.cs",
                "CaptureCanonicalState"),
            "LifecycleStateHashContributor.CaptureCanonicalState");

        string snapshotSource = Uncommented(File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Entity/LifecycleSnapshot.cs")));
        Require(
            snapshotSource.Contains(
                "OrderBy(entry => entry.Identity.NetId)", StringComparison.Ordinal),
            "LifecycleRegistrySnapshot no longer orders its entries by net id,"
            + " which is the only thing making either lifecycle payload"
            + " canonical");
    }

    private static void RequireWalksSnapshotEntries(string body, string name)
    {
        Require(body.Contains("snapshot.Entries", StringComparison.Ordinal),
            name + " no longer reads the snapshot's ordered entries");
        foreach (string forbidden in new[]
                 { "OrderBy", "Sort(", "GroupBy", "_entries", "Reverse" })
        {
            Require(!body.Contains(forbidden, StringComparison.Ordinal),
                name + " introduced its own ordering (" + forbidden + "), so it"
                + " is no longer the snapshot's order that makes it canonical");
        }
    }

    private static void NoEntryDifferenceIsReportedAsNoDifference()
    {
        string difference = LifecycleRegistryDifference.Describe(
            Build(Ascending).CaptureSnapshot(),
            Build(Scrambled).CaptureSnapshot());
        Require(
            difference.Contains(
                "every lifecycle entry matches", StringComparison.Ordinal),
            "two identical registries were reported as differing: " + difference);
        // The measured claim, not the old assumption. "the encoding differs"
        // was returned whenever nothing differed, on every post-native restore
        // failure the production caller attaches this to -- including failures
        // with no lifecycle involvement at all, which is what a host's first
        // join point hit.
        Require(
            difference.Contains(
                "did not move the entity lifecycle", StringComparison.Ordinal),
            "the no-difference description no longer says the lifecycle did not"
            + " move: " + difference);
        Require(
            !difference.Contains("the encoding differs", StringComparison.Ordinal),
            "the no-difference description claims the encoding differs without"
            + " having compared any: " + difference);
    }

    /// <summary>
    /// The no-difference verdict must encode both registries and compare, not
    /// state an outcome.
    /// </summary>
    /// <remarks>
    /// The behavioural check above cannot see the difference: because Describe
    /// compares every field the codec writes and the allocator frontier as
    /// well, "no differences" already implies equal bytes, so the unequal
    /// branch is unreachable from a caller and a hard-coded "they matched"
    /// would pass. That is exactly how the old string survived -- it asserted
    /// an outcome nobody had measured, and one rig run read it as a finding.
    /// So the measurement itself is pinned here.
    /// </remarks>
    private static void TheNoDifferenceVerdictIsMeasuredAndNotAsserted()
    {
        string body = Body(
            "ONI_Together/Multiplayer/GameBridge/Entity/"
            + "LifecycleRegistryDifference.cs",
            "DescribeNoEntryDifference");
        foreach (string required in new[]
                 {
                     "EntitySnapshotCodec.EncodeLifecycle(expected)",
                     "EntitySnapshotCodec.EncodeLifecycle(observed)",
                     "left.Equals(right)",
                 })
        {
            Require(body.Contains(required, StringComparison.Ordinal),
                "the lifecycle no-difference verdict no longer measures the"
                + " encodings it reports on: " + required + " is gone");
        }
    }

    private static void AnEntryDifferenceIsStillNamed()
    {
        LifecycleRegistry shorter = NewRegistry();
        for (int index = 0; index < Ascending.Length - 1; index++)
            AdmitAndBind(shorter, Ascending[index]);
        string difference = LifecycleRegistryDifference.Describe(
            Build(Ascending).CaptureSnapshot(), shorter.CaptureSnapshot());
        Require(
            difference.Contains(
                "entity " + Ascending[Ascending.Length - 1] + "/1",
                StringComparison.Ordinal),
            "a genuinely missing entry was not named: " + difference);
        Require(
            !difference.Contains(
                "every lifecycle entry matches", StringComparison.Ordinal),
            "a genuinely missing entry was reported as no difference: "
            + difference);
    }

    private static void RequireEncodingsAgree(
        LifecycleRegistrySnapshot left,
        LifecycleRegistrySnapshot right,
        string subject)
    {
        string difference = LifecycleRegistryDifference.Describe(left, right);
        Require(
            difference.Contains(
                "encode to the same", StringComparison.Ordinal),
            subject + " did not encode to the same bytes: " + difference);
    }

    private static LifecycleRegistry Build(long[] netIds)
    {
        LifecycleRegistry registry = NewRegistry();
        foreach (long netId in netIds) AdmitAndBind(registry, netId);
        return registry;
    }

    private static void AdmitAndBind(LifecycleRegistry registry, long netId)
    {
        var identity = new EntityLifecycleIdentity(
            netId,
            1,
            new EntityAllocationDescriptor(
                netId % 2 == 0 ? EntityFamily.Building : EntityFamily.Creature,
                unchecked((int)(netId * 31 + 7)),
                (int)(netId % 3)));
        registry.Admit(identity);
        registry.Bind(identity, new ExpectedBindingDescriptor(identity));
    }

    private static LifecycleRegistry NewRegistry()
        => new LifecycleRegistry(new EntityIdAllocator(), new SilentSink());

    private static ImmutablePayload Seal(LifecycleRegistry registry)
        => new LifecycleStateHashContributor(registry).CaptureCanonicalState();

    private static string Body(string relative, string method)
    {
        SyntaxNode root = CSharpSyntaxTree.ParseText(File.ReadAllText(
            Path.Combine(Directory.GetCurrentDirectory(), relative))).GetRoot();
        foreach (MethodDeclarationSyntax declaration
                 in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (declaration.Identifier.Text == method)
                return Uncommented(declaration.ToString());
        }
        throw new InvalidOperationException(
            relative + " no longer declares " + method);
    }

    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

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

    private sealed class SilentSink : ILifecycleEventSink
    {
        public void Record(
            ONI_Together.Multiplayer.GameBridge.Entity.LifecycleEvent
                lifecycleEvent)
        {
        }
    }
}
