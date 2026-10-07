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
        Require(Read(probe, false, false) == "ONI ONLINE — loading-stage",
            "loading must stay visible before the session is live");
        Require(Read(probe, true, false) == "ONI ONLINE — loading-stage",
            "host rejoin loading must remain visible in an otherwise live session");
        Require(Read(probe, false, true) == terminal,
            "terminal disconnect must take precedence over stale loading progress");
        probe.GetMethod("SetLoading")!.Invoke(null, [false]);
        Require(string.IsNullOrEmpty(Read(probe, true, false)),
            "completed loading must clear its banner");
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
        string source = "using System; " + StatusStub + "public class Probe {"
            + "private string _message; private bool _alert; private static readonly Probe Shared = new();"
            + string.Join("\n", constants) + poll
            + "public static void SetLoading(bool active) => Runtime.SessionLoadingProgress.Current.IsActive = active;"
            + "public static string Read(bool live, bool terminal) {"
            + "MultiplayerRuntimeBootstrap.Current = new RuntimeSessionStatus { IsLive=live, IsClientTerminal=terminal };"
            + "Shared.Poll(); return Shared._message;} public static bool Alert()=>Shared._alert;}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("TerminalIndicator_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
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
        namespace Runtime {
            public sealed class LoadingSnapshot { public bool IsActive; }
            public static class SessionLoadingProgress {
                public static LoadingSnapshot Current = new();
                public static LoadingSnapshot Read() => Current;
            }
        }
        public static class SessionLoadingPresentation {
            public static string Describe(Runtime.LoadingSnapshot progress) => "loading-stage";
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
