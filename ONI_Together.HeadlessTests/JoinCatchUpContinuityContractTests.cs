using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the hand-over that keeps a joiner's authority-frame lineage contiguous
/// across the window in which the host cannot send it anything.
/// </summary>
/// <remarks>
/// <para>
/// A joiner is admitted with its Tail Accepted Cursor on the snapshot anchor and
/// is given the journal backlog after that anchor inside the snapshot transfer,
/// read once, at admission. Ready commit then stamps that cursor on the journal
/// head. Between those two moments the peer's lease is Loading, and
/// <c>FreezeLiveEgress</c> skips a lease that is not Live, so anything appended
/// in the window is a frame the host records the peer as holding and never sent.
/// </para>
/// <para>
/// The window used to be provably empty: the host holds its ticks for the whole
/// join and ticks were the only appender. The canonical join point is the first
/// appender that is not a tick -- <c>ScheduleJoinPointMarker</c> commits the
/// join-point control command from inside the admission that opens the window.
/// Measured on the 2026-09-07 two-machine run: the joiner was given anchor frame
/// 314 plus one backlog frame, the marker landed as frame 316 while the peer was
/// still Loading, and the join point's own first tick sent frame 317. The
/// joiner's receive cursor refused it -- "Authority frame ordinal is not
/// contiguous" -- and the session ended four milliseconds after it went live.
/// </para>
/// <para>
/// So these are the four halves that have to stay connected: the join point
/// still appends a frame, the Ready commit hands the appended frames over, it
/// does so before it promotes the peer and after it sends ReadyCommitted, and a
/// hand-over the transport refuses stops the promotion instead of passing.
/// </para>
/// </remarks>
internal static class JoinCatchUpContinuityContractTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS join catch-up continuity contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL join catch-up continuity contract: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyTheJoinPointStillAppendsAFrameWhileAPeerIsLoading();
        VerifyReadyCommitHandsOverBeforeItPromotesAndAfterItCommits();
        VerifyTheCatchUpReadsFromWhatThePeerWasActuallyGiven();
        VerifyAnUnreachableCatchUpRefusesTheReadyCommit();
        VerifyTheFrameGapRefusalNamesBothOrdinals();
        VerifyTheReloadPumpReportsItsSpanAndNotOnlyItsTicks();
    }

    /// <summary>
    /// Why the hand-over exists at all. The join-point marker is a control
    /// command, and committing one appends a journal frame; if that ever stops
    /// being true, whoever changed it should be reading this.
    /// </summary>
    private static void VerifyTheJoinPointStillAppendsAFrameWhileAPeerIsLoading()
    {
        string flow = Type(
            Production("Multiplayer/Host/HostCanonicalControlFlow.cs"),
            "HostAuthorityCoordinator");
        RequireOrdered(Method(flow, "ScheduleJoinPointMarker"),
            "CommitControlCommand(",
            "ControlCommandContracts.JoinPointRegistrationId");
        RequireOrdered(Method(flow, "CommitControlCommand"),
            "_frames.CreateCommand(",
            "PublishCommandPlan(");

        string commit = Type(
            Production("Multiplayer/Host/HostAuthorityCommandCommit.cs"),
            "HostAuthorityCoordinator");
        Require(
            Method(commit, "PublishCommandPlan")
                .Contains("_journal.Append(", StringComparison.Ordinal),
            "the canonical control plan no longer appends a journal frame, so "
            + "the reason the Ready catch-up exists has changed");
    }

    /// <summary>
    /// The two orderings the repair turns on, in one method body.
    /// </summary>
    /// <remarks>
    /// Reserved after the acknowledgement is validated and before
    /// <c>CommitLeaseAfterReservationUnderGate</c>, because the promotion is
    /// what stamps the peer's cursor on the head: a frame reserved after it
    /// would be one the host had already recorded as delivered.
    /// Dispatched after the ReadyCommitted handoff, because the joiner replays
    /// its snapshot backlog inside that message's own handler, so a frame that
    /// arrived first would meet a receive cursor still on the anchor.
    /// </remarks>
    private static void VerifyReadyCommitHandsOverBeforeItPromotesAndAfterItCommits()
    {
        RequireOrdered(CommitReady(),
            "_ready.Commit(",
            "ReserveJoinCatchUpUnderGate(",
            "_leases.Read(acknowledgement.Proof.Peer)",
            "action.CommitLeaseAfterReservationUnderGate(",
            "DispatchOutsideGate(new[] { handoff });",
            "DispatchOutsideGate(catchUp);");
    }

    /// <summary>
    /// The read starts at what the peer was given, not at what the host has.
    /// Reading from the head would return nothing and restore the defect
    /// silently.
    /// </summary>
    private static void VerifyTheCatchUpReadsFromWhatThePeerWasActuallyGiven()
    {
        RequireOrdered(ReserveJoinCatchUp(),
            "long delivered = joining.TailAccepted.Commitment.FrameOrdinal;",
            "_journal.ReadTail(delivered)",
            "new AuthorityEgressLeaseClaim(",
            "CommitEgressUnderGate(");
    }

    /// <summary>
    /// <c>AuthorityEgressTransaction.Reserve</c> skips a lease whose transport
    /// no longer resolves and reports it only by retaining nothing, which is the
    /// same silence this repair removes. It must stop the promotion, and it must
    /// stop it somewhere that refuses the handoff rather than killing the host.
    /// </summary>
    private static void VerifyAnUnreachableCatchUpRefusesTheReadyCommit()
    {
        string reserve = ReserveJoinCatchUp();
        RequireOrdered(reserve,
            "handoff.Request.FrozenRemoteLiveLeases.Count != 0",
            "ProductionLog.LogError(refusal)",
            "throw new InvalidOperationException(refusal);");
        Require(
            reserve.Contains("[join-catchup]", StringComparison.Ordinal),
            "a refused hand-over leaves no trail naming the peer or the frames");

        string slot = Type(
            Production("Multiplayer/Integration/Bootstrap/HostAuthoritySessionSlot.cs"),
            "HostAuthoritySessionSlot");
        Require(
            Method(slot, "TryCommitReady")
                .Contains("catch (InvalidOperationException) { return false; }",
                    StringComparison.Ordinal),
            "the refusal has nowhere to land as a rejected handoff, so it would "
            + "escape as a host fault instead of failing this one join");
    }

    /// <summary>
    /// The refusal that ended the 2026-09-07 session named neither ordinal, so
    /// the log could not tell a dropped frame from one that was never sent.
    /// </summary>
    private static void VerifyTheFrameGapRefusalNamesBothOrdinals()
    {
        string receive = Method(
            Type(
                Production("Multiplayer/Client/Syncing/JournalReceiveCursor.cs"),
                "JournalReceiveCursor"),
            "Receive");
        RequireOrdered(receive,
            "ClientFailureCode.FrameGap",
            "expected ",
            "(_commitment.FrameOrdinal + 1)",
            "item.Frame.FrameOrdinal");
    }

    /// <summary>
    /// The reload pump's throttled line can only report a call that happened, so
    /// its absence reads as a dead pump. It is not: ONI loads a world
    /// synchronously inside one Unity frame, so no Update runs across the swap.
    /// The span report is what says so in the log instead of leaving the next
    /// reader to re-derive it.
    /// </summary>
    private static void VerifyTheReloadPumpReportsItsSpanAndNotOnlyItsTicks()
    {
        string root = Type(
            Production("Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs"),
            "MultiplayerPersistentRoot");
        RequireOrdered(Method(root, "PumpTransportAcrossWorldLoad"),
            "NativeWorldReloadWindow.IsOpen",
            "_simulationLoop.PumpTransportFromUpdate()",
            "RecordReloadPumpSpan(reloading, pumped);",
            "if (!reloading) return;");
        string span = Method(root, "RecordReloadPumpSpan");
        RequireOrdered(span,
            "_reloadPumpWindowWasOpen = true;",
            "_reloadPumpCalls++;",
            "_reloadPumpWindowWasOpen = false;",
            "[reload-pump] the world reload window was open for");
        Require(
            span.Contains("_reloadPumpCalls == 0", StringComparison.Ordinal),
            "the span report does not distinguish zero pumps, which is the "
            + "reading that made a live run look like a dead pump");
    }

    private static string CommitReady()
        => Method(
            Type(
                Production("Multiplayer/Host/HostAuthorityCoordinator.cs"),
                "HostAuthorityCoordinator"),
            "CommitReady");

    private static string ReserveJoinCatchUp()
        => Method(
            Type(
                Production("Multiplayer/Host/HostAuthorityJoinCatchUp.cs"),
                "HostAuthorityCoordinator"),
            "ReserveJoinCatchUpUnderGate");

    /// <summary>
    /// Production source with every comment blanked, so a contract can never be
    /// satisfied by a sentence about the code instead of the code.
    /// </summary>
    private static string Production(string relativePath)
    {
        string path = Path.Combine(
            RepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("source is missing: " + path);
        return SourceCommentBlanking.Uncommented(
            File.ReadAllText(path));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ONI_Together.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new InvalidOperationException(
            "the repository root could not be found from "
            + Directory.GetCurrentDirectory());
    }

    private static string Type(string source, string typeName)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot()
            .DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName)
            .ToFullString();

    private static string Method(string type, string methodName)
        => CSharpSyntaxTree.ParseText(type).GetCompilationUnitRoot()
            .DescendantNodes().OfType<TypeDeclarationSyntax>().Single()
            .Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName)
            .ToFullString();

    private static void RequireOrdered(string body, params string[] fragments)
    {
        int cursor = 0;
        foreach (string fragment in fragments)
        {
            int index = body.IndexOf(fragment, cursor, StringComparison.Ordinal);
            Require(index >= 0,
                "the expected step is missing or out of order: " + fragment);
            cursor = index + fragment.Length;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
