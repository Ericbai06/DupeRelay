using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the joiner's live-bucket-graph wait to being bounded, observable, and
/// unable to end without saying which way it ended.
/// </summary>
/// <remarks>
/// This wait produced a wrong root cause during acceptance, and the reason was
/// not that it was broken -- the live logs show it completing in five to seven
/// frames on every healthy join. The reason was that a joiner in the middle of
/// it is indistinguishable from a joiner that is gone: no log line, no moving
/// field on the session surface, nothing. A process that was killed 5.6 seconds
/// into a perfectly normal wait was read as a 120-second hang in this code.
///
/// Two properties keep that from recurring, and both are pinned here because
/// both are the kind that can be removed without breaking anything visible:
/// the wait is bounded in wall-clock time rather than frames, and it publishes
/// where it has got to.
/// </remarks>
internal static class BucketGraphSettleContractTests
{
    internal static int RunCli()
    {
        try
        {
            TheWaitIsBoundedInWallClockNotFrames();
            TheWaitPublishesItsProgress();
            TheWaitSpeaksOnBothExits();
            Console.WriteLine("PASS bucket graph settle contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL bucket graph settle contract: " + error);
            return 1;
        }
    }

    /// <summary>
    /// A frame budget is the wrong unit for a bound whose entire purpose is to
    /// survive a low frame rate.
    /// </summary>
    /// <remarks>
    /// The retired budget was 900 frames, sized as "about fifteen seconds" at
    /// 60fps. The frames it counted are world-load frames, measured on the live
    /// rig at 0.95s and 1.48s each, so it was really fourteen to twenty-two
    /// minutes -- longer than every timeout that watches a join, which makes it
    /// not an escape hatch at all.
    /// </remarks>
    private static void TheWaitIsBoundedInWallClockNotFrames()
    {
        string watch = Method(SettlingType(), "Sample");
        string type = Source(
            "Multiplayer/GameBridge/Native/Simulation/NativeLiveBucketGraphSettling.cs");

        Require(type.Contains("TimeSpan.FromSeconds", StringComparison.Ordinal),
            "the settle wait no longer has a wall-clock deadline");
        Require(!type.Contains("FrameBudget", StringComparison.Ordinal),
            "the frame budget is back; frames are not a bound on a wait whose"
            + " whole risk is a low frame rate");
        Require(watch.Contains("DeadlineExpired", StringComparison.Ordinal),
            "Sample no longer consults the wall-clock deadline");
        Require(type.Contains("MinimumFrames", StringComparison.Ordinal),
            "the deadline has no frame floor, so a wait can give up without"
            + " having sampled the graph at all");
    }

    private static void TheWaitPublishesItsProgress()
    {
        string type = Source(
            "Multiplayer/GameBridge/Native/Simulation/NativeLiveBucketGraphSettling.cs");
        Require(type.Contains("_progress = new SettleProgress(", StringComparison.Ordinal),
            "the settle wait stopped publishing what it has observed");
        RequireOrdered(Method(SettlingType(), "Sample"),
            "_frames++",
            "CountRegistrations()",
            "_progress = new SettleProgress(");

        Require(
            Source("Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs")
                .Contains("NativeLiveBucketGraphSettling", StringComparison.Ordinal),
            "the session status no longer carries the settle progress, so an"
            + " external poller cannot tell a waiting joiner from a dead one");
        Require(
            Source("Multiplayer/Integration/Bootstrap/RuntimeStatusPort.cs")
                .Contains("WorldLoadSettle", StringComparison.Ordinal),
            "RuntimeSessionStatus no longer exposes the settle progress");
        Require(
            Source("../ONI_Together/DebugTools/DebugMenu.AgentQueries.cs")
                .Contains("worldLoadSettle", StringComparison.Ordinal),
            "the session query no longer reports the settle progress");
    }

    /// <summary>
    /// Neither exit may be silent, and the timed-out exit must still continue
    /// the restore rather than leave the join hanging.
    /// </summary>
    private static void TheWaitSpeaksOnBothExits()
    {
        string coroutine = Method(
            Type(Source("Multiplayer/GameBridge/Native/NativeWorldLifecycleAdapter.cs"),
                "NativeWorldLifecycleAdapter"),
            "ContinueWhenBucketGraphSettles");

        RequireOrdered(coroutine,
            "while (!watch.Sample())",
            "still waiting for the live bucket",
            "yield return null;",
            "if (watch.DeadlineExpired)",
            "never settled",
            "else",
            "settled at",
            "adapter._completions.OnWorldSpawned(completion);");
        Require(
            coroutine.IndexOf("adapter._completions.OnWorldSpawned(completion);",
                StringComparison.Ordinal)
                > coroutine.IndexOf("if (watch.DeadlineExpired)",
                    StringComparison.Ordinal),
            "the timed-out wait no longer continues the restore, so a graph"
            + " that never settles hangs the join instead of failing it with a"
            + " stated reason");
    }

    private static string SettlingType()
        => Type(
            Source("Multiplayer/GameBridge/Native/Simulation/NativeLiveBucketGraphSettling.cs"),
            "Watch");

    private static string Type(string source, string typeName)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot()
            .DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName)
            .ToFullString();

    private static string Method(string type, string methodName)
        => CSharpSyntaxTree.ParseText(type).GetCompilationUnitRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName)
            .ToFullString();

    private static string Source(string relativePath)
    {
        string path = Path.GetFullPath(Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath));
        if (!File.Exists(path))
            throw new InvalidOperationException("source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static void RequireOrdered(string body, params string[] fragments)
    {
        int cursor = 0;
        foreach (string fragment in fragments)
        {
            int index = body.IndexOf(fragment, cursor, StringComparison.Ordinal);
            if (index < 0)
                throw new InvalidOperationException(
                    "settle contract is missing or out of order: " + fragment);
            cursor = index + fragment.Length;
        }
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in
                 new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start);
                 current != null;
                 current = current.Parent)
            {
                if (Directory.Exists(Path.Combine(current.FullName, "Shared"))
                    && Directory.Exists(
                        Path.Combine(current.FullName, "ONI_Together")))
                    return current.FullName;
            }
        }
        throw new InvalidOperationException(
            "ONI_Together repository root was not found");
    }
}
