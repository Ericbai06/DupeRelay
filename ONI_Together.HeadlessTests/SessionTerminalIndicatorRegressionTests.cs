using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class SessionTerminalIndicatorRegressionTests
{
    internal static void Verify()
    {
        Type probe = CompilePoll();
        string? terminal = Read(probe, false, true);
        Require(!string.IsNullOrWhiteSpace(terminal),
            "a terminal client loses its warning when IsLive becomes false");
        Require(terminal!.Contains("disconnected", StringComparison.OrdinalIgnoreCase)
                && terminal.Contains("Multiplayer", StringComparison.Ordinal)
                && terminal.Contains("rejoin", StringComparison.OrdinalIgnoreCase),
            "terminal warning must identify the lost connection and rejoin action");
        Require((bool)probe.GetMethod("Alert")!.Invoke(null, null)!,
            "terminal warning must use alert severity");
        Require(Read(probe, false, true) == terminal,
            "terminal warning disappears on the next poll");
        Require(string.IsNullOrEmpty(Read(probe, false, false)),
            "ordinary idle state retains a stale warning");
        Require(!(bool)probe.GetMethod("Alert")!.Invoke(null, null)!,
            "ordinary idle state retains stale alert severity");
        Require(string.IsNullOrEmpty(Read(probe, true, false)),
            "healthy live session shows a warning");
        probe.GetMethod("SetLoading")!.Invoke(null, [true]);
        Require(Read(probe, false, false)!.Contains("Connecting to host", StringComparison.Ordinal),
            "loading must stay visible before the session is live");
        Require(Read(probe, true, false)!.Contains("Connecting to host", StringComparison.Ordinal),
            "host rejoin loading must remain visible in an otherwise live session");
        Require(Read(probe, false, true) == terminal,
            "terminal disconnect must take precedence over stale loading progress");
        probe.GetMethod("SetRecovery")!.Invoke(null, [false]);
        string restoring = Read(probe, false, true)!;
        Require(restoring.Contains("Restoring synchronization", StringComparison.Ordinal)
            && restoring.Contains("Connecting to host", StringComparison.Ordinal)
            && !restoring.Contains("disconnected", StringComparison.OrdinalIgnoreCase),
            "active recovery must take precedence over terminal state and retain the loading stage");
        Require(!(bool)probe.GetMethod("Alert")!.Invoke(null, null)!
            && !(bool)probe.GetMethod("RecoveryPaused")!.Invoke(null, null)!,
            "active recovery must not expose failure severity or paused-only actions");
        probe.GetMethod("SetRecovery")!.Invoke(null, [true]);
        string paused = Read(probe, false, true)!;
        Require(paused.Contains("Recovery is paused", StringComparison.Ordinal)
            && paused.Contains("fixture-recovery-failure", StringComparison.Ordinal)
            && !paused.Contains("Connecting to host", StringComparison.Ordinal),
            "paused recovery must replace stale loading and terminal warnings with its reason and actions");
        Require((bool)probe.GetMethod("Alert")!.Invoke(null, null)!
            && (bool)probe.GetMethod("RecoveryPaused")!.Invoke(null, null)!,
            "paused recovery must expose alert severity and recovery actions");
        Require((string?)probe.GetMethod("ReadWithoutRuntime")!.Invoke(null, null) == paused,
            "runtime teardown hid the persistent paused recovery message");
        probe.GetMethod("ClearRecovery")!.Invoke(null, null);
        Require(Read(probe, false, true) == terminal
            && !(bool)probe.GetMethod("RecoveryPaused")!.Invoke(null, null)!,
            "explicit recovery reset left paused actions or masked the terminal message");
        probe.GetMethod("SetLoading")!.Invoke(null, [false]);
        Require(string.IsNullOrEmpty(Read(probe, true, false)),
            "completed loading must clear its banner");
        VerifyRefusalNotice(probe);
        VerifySharedWorldReload(probe);
    }

    private static void VerifySharedWorldReload(Type probe)
    {
        probe.GetMethod("SetSharedBoundary")!.Invoke(null, null);
        string waiting = Read(probe, true, false)!;
        Require(waiting.Contains("Synchronizing current world for players", StringComparison.Ordinal)
            && waiting.Contains("current simulation step to finish", StringComparison.Ordinal),
            "shared recovery did not explain its boundary wait");
        Require((string?)probe.GetMethod("ReadWithoutRuntime")!.Invoke(null, null) == waiting,
            "shared boundary message disappeared while the runtime was detached");
        probe.GetMethod("SetLoading")!.Invoke(null, [true]);
        probe.GetMethod("SetShared")!.Invoke(null, ["preparing", 2, 3]);
        string preparing = Read(probe, false, false)!;
        Require(preparing.Contains("Preparing the current world", StringComparison.Ordinal)
            && preparing.Contains("Players ready: 2 / 3", StringComparison.Ordinal)
            && preparing.Contains("Connecting to host", StringComparison.Ordinal),
            "shared progress lost ready-player counts or the observed local loading stage");
        Require(((string)probe.GetMethod("ReadLag")!.Invoke(null, null)!).Contains(
                "Synchronizing current world for players", StringComparison.Ordinal),
            "lag warning hid the shared reload banner");
        foreach (var item in new[] { ("receiving", "Receiving current world data"),
            ("loading", "Loading the current world"), ("confirming", "Verifying players' shared state") })
        {
            probe.GetMethod("SetShared")!.Invoke(null, [item.Item1, 1, 3]);
            Require(Read(probe, true, false)!.Contains(item.Item2, StringComparison.Ordinal),
                "shared reload stage was not presented: " + item.Item1);
        }
        probe.GetMethod("SetRecovery")!.Invoke(null, [false]);
        Require(Read(probe, true, false)!.Contains("Restoring synchronization", StringComparison.Ordinal),
            "shared reload masked an active recovery");
        probe.GetMethod("SetRecovery")!.Invoke(null, [true]);
        probe.GetMethod("BindRetry")!.Invoke(null, [true]);
        Require(Read(probe, true, false)!.Contains("Retry synchronization or exit the room", StringComparison.Ordinal),
            "shared host pause did not retain the host recovery actions");
        probe.GetMethod("BindRetry")!.Invoke(null, [false]);
        string paused = Read(probe, true, false)!;
        Require(paused.Contains("Waiting for the host to retry synchronization", StringComparison.Ordinal)
            && paused.Contains("fixture-recovery-failure", StringComparison.Ordinal)
            && !paused.Contains("Players ready", StringComparison.Ordinal)
            && (bool)probe.GetMethod("RecoveryPaused")!.Invoke(null, null)!,
            "shared client pause must explain host-controlled retry and retain the actual failure reason");
        probe.GetMethod("ClearRecovery")!.Invoke(null, null);
        probe.GetMethod("FailShared")!.Invoke(null, null);
        Require(Read(probe, true, false)!.Contains("Synchronization is paused", StringComparison.Ordinal)
            && (bool)probe.GetMethod("Alert")!.Invoke(null, null)!,
            "shared failure was presented as ordinary progress");
        probe.GetMethod("ClearShared")!.Invoke(null, null);
        probe.GetMethod("SetLoading")!.Invoke(null, [false]);
        Require(string.IsNullOrEmpty(Read(probe, true, false))
            && !(bool)probe.GetMethod("RecoveryPaused")!.Invoke(null, null)!,
            "clearing shared recovery left a banner or paused actions in healthy play");
    }

    private static void VerifyRefusalNotice(Type probe)
    {
        probe.GetMethod("RecordRefusal")!.Invoke(null, [1L, "Target disappeared"]);
        string first = Read(probe, true, false)!;
        Require(first.Contains("Action declined", StringComparison.Ordinal)
            && first.Contains("Target disappeared", StringComparison.Ordinal),
            "ordinary refusal is not visible to the player");
        Require(!(bool)probe.GetMethod("Alert")!.Invoke(null, null)!
            && !(bool)probe.GetMethod("HoldingWorld")!.Invoke(null, null)!,
            "ordinary refusal paused simulation or became a terminal alert");
        probe.GetMethod("SetTime")!.Invoke(null, [4.9]);
        Require(Read(probe, true, false) == first, "refusal notice did not remain visible for five seconds");
        probe.GetMethod("SetTime")!.Invoke(null, [5d]);
        Require(string.IsNullOrEmpty(Read(probe, true, false))
            && string.IsNullOrEmpty(Read(probe, true, false)),
            "polling the same refusal restarted its expired notice");
        probe.GetMethod("RecordRefusal")!.Invoke(null, [2L, new string('x', 400) + "\ntrailer"]);
        string second = Read(probe, true, false)!;
        Require(second.Length < 260 && second.EndsWith("…", StringComparison.Ordinal),
            "refusal detail was not bounded to a readable notice");
        Require(((string)probe.GetMethod("ReadLag")!.Invoke(null, null)!).Contains("ticks behind", StringComparison.Ordinal),
            "ordinary refusal hid an actionable simulation lag warning");
        probe.GetMethod("SetRecovery")!.Invoke(null, [false]);
        Require(Read(probe, true, false)!.Contains("Restoring synchronization", StringComparison.Ordinal),
            "ordinary refusal hid recovery progress");
        probe.GetMethod("ClearRecovery")!.Invoke(null, null);
        probe.GetMethod("SetTime")!.Invoke(null, [10d]);
        Require(string.IsNullOrEmpty(Read(probe, true, false)), "masked refusal reappeared after expiration");
    }

    private static string? Read(Type probe, bool live, bool terminal)
        => (string?)probe.GetMethod("Read")!.Invoke(null, [live, terminal]);

    private static Type CompilePoll()
    {
        string path = Path.Combine(Directory.GetCurrentDirectory(), "ONI_Together",
            "Multiplayer/Integration/Presentation/SessionLagIndicator.cs");
        SyntaxNode root = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
        var constants = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(field => field.Modifiers.Any(SyntaxKind.ConstKeyword));
        MethodDeclarationSyntax poll = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Poll");
        string source = "using System; using Runtime = ONI_Together.Multiplayer.Integration.Runtime; "
            + "using ONI_Together.Multiplayer.Integration.Presentation; " + StatusStub + "public class Probe {"
            + "private string _message; private bool _alert, _recoveryPaused; private static readonly Probe Shared = new();"
            + "private static double Now; private readonly ProposalRefusalPresentation _refusalNotice = new(() => Now);"
            + string.Join("\n", constants) + poll
            + "public static void SetLoading(bool active) => Runtime.SessionLoadingProgress.Begin(active ? Runtime.SessionLoadingStage.Connecting : Runtime.SessionLoadingStage.None);"
            + "public static void SetRecovery(bool paused) { Runtime.SessionRecovery.Clear(); "
            + "Runtime.SessionRecovery.Request(\"fixture-recovery-failure\", true); Runtime.SessionRecovery.TryStartAttempt(); "
            + "if (paused) Runtime.SessionRecovery.Pause(\"fixture-recovery-failure\"); }"
            + "public static void ClearRecovery() => Runtime.SessionRecovery.Clear();"
            + "public static void SetSharedBoundary() { Runtime.SharedWorldReloadStatus.Clear(); Runtime.SharedWorldReloadStatus.WaitingForBoundary = true; }"
            + "public static void SetShared(string stage, int completed, int total) => Runtime.SharedWorldReloadStatus.Report(stage, completed, total);"
            + "public static void ClearShared() => Runtime.SharedWorldReloadStatus.Clear();"
            + "public static void FailShared() => Runtime.SharedWorldReloadStatus.Fail();"
            + "public static void BindRetry(bool enabled) => Runtime.SessionRecovery.BindActions(enabled ? (System.Action)(() => {}) : null, () => {});"
            + "public static bool RecoveryPaused() => Shared._recoveryPaused;"
            + "public static bool HoldingWorld() => Runtime.SessionRecovery.IsHoldingWorld;"
            + "public static void SetTime(double now) => Now = now;"
            + "public static void RecordRefusal(long ordinal, string reason) => ProposalRefusalLedger.Current = new RefusalRecord { Ordinal = ordinal, Reason = reason };"
            + "public static string ReadLag() { MultiplayerRuntimeBootstrap.Current = new RuntimeSessionStatus { IsLive = true, ClientTicksBehindAuthority = 60 }; Shared.Poll(); return Shared._message; }"
            + "public static string ReadWithoutRuntime() { MultiplayerRuntimeBootstrap.Current = null; Shared.Poll(); return Shared._message; }"
            + "public static string Read(bool live, bool terminal) {"
            + "MultiplayerRuntimeBootstrap.Current = new RuntimeSessionStatus { IsLive=live, IsClientTerminal=terminal };"
            + "Shared.Poll(); return Shared._message;} public static bool Alert()=>Shared._alert;}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        string integration = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText(source) };
        foreach (string file in new[] { "Runtime/SessionRecovery.cs", "Runtime/SessionLoadingProgress.cs",
            "Runtime/SharedWorldReloadStatus.cs", "Presentation/SharedWorldReloadPresentation.cs",
            "Presentation/SessionRecoveryPresentation.cs", "Presentation/SessionLoadingPresentation.cs",
            "Presentation/ProposalRefusalPresentation.cs" })
            trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(integration, file))));
        var compilation = CSharpCompilation.Create("TerminalIndicator_" + Guid.NewGuid(),
            trees,
            trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Require(result.Success, "indicator poll extraction failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(output.ToArray()).GetType("Probe")!;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private const string StatusStub = """
        public static class MultiplayerText {
            public static string Format(string english, string chinese, params object[] args)
                => string.Format(english, args);
        }
        public sealed class RefusalRecord { public long Ordinal; public string Reason; }
        public static class ProposalRefusalLedger {
            public static RefusalRecord Current;
            public static RefusalRecord ReadLatest() => Current;
        }
        public sealed class RuntimeSessionStatus {
            public bool IsLive, IsClientTerminal;
            public long? MillisecondsSinceAuthorityFrame;
            public int? ClientTicksBehindAuthority;
            public long? PeerWorstTicksBehind;
        }
        public static class MultiplayerRuntimeBootstrap {
            public static RuntimeSessionStatus Current;
            public static bool TryReadRuntimeStatus(out RuntimeSessionStatus status) {
                status = Current; return status != null;
            }
        }
        """;
}
