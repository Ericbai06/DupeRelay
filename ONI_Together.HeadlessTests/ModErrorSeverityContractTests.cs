using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// The mod may not raise a Unity <c>LogType.Error</c>, because in ONI that is
/// a request to end the process.
/// </summary>
/// <remarks>
/// <c>KCrashReporter.HandleLog</c> is subscribed to
/// <c>Application.logMessageReceived</c> for the life of the player and takes
/// the same branch for <c>LogType.Error</c> as for <c>LogType.Exception</c>:
/// it builds the "a mod caused an error" <c>ReportErrorDialog</c> in the
/// current scene and, for a non-dev mod, disables the mod named in the stack
/// trace. That dialog's <c>OnDestroy</c> is
/// <c>if (KCrashReporter.terminateOnError) App.QuitCode(1);</c>, and
/// <c>terminateOnError</c> is true in every non-editor build. The dialog is
/// therefore a primed charge: the next scene load destroys it and quits the
/// game, with no caller on the <c>Application.wantsToQuit</c> stack because
/// Unity defers the quit.
///
/// That is not a theory. One refused lobby password logged two errors at the
/// main menu, the first built the dialog, and the world load started by the
/// retry destroyed it -- the joiner died 9 times out of 9 after a refusal and
/// 0 times out of 6 without one, and the missing caller on the quit stack sent
/// a day of investigation after the network, Steam, Gatekeeper and two
/// endpoint agents.
///
/// So the rule is a property of the sink, not of any call site: severity stops
/// inside <see cref="ONI_Together.Diagnostics.ProductionLog"/>, and no
/// production source anywhere calls a Unity error log directly.
/// </remarks>
internal static class ModErrorSeverityContractTests
{
    internal static int RunCli()
    {
        try
        {
            VerifyAll();
            Console.WriteLine("PASS mod error severity contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL mod error severity contract: " + error);
            return 1;
        }
    }

    internal static void VerifyAll()
    {
        ProductionLogErrorDoesNotRaiseAUnityError();
        NoProductionSourceRaisesAUnityError();
    }

    private static void ProductionLogErrorDoesNotRaiseAUnityError()
    {
        string source = Source("Diagnostics/ProductionLog.cs");
        string logError = Method(source, "LogError");

        // Warning severity, and the word ERROR kept in the text so the line is
        // still findable by everyone who greps a Player.log for it.
        Require(logError, "PUtil.LogWarning(");
        Require(logError, "\"[ERROR] \"");
        RequireAbsent(logError, "PUtil.LogError(");
        RequireAbsent(logError, "Debug.LogError(");
    }

    private static void NoProductionSourceRaisesAUnityError()
    {
        string root = Path.Combine(FindRepositoryRoot(), "ONI_Together");
        var offenders = new List<string>();
        foreach (string path in Directory.EnumerateFiles(
                     root, "*.cs", SearchOption.AllDirectories))
        {
            if (IsGenerated(path)) continue;
            foreach (InvocationExpressionSyntax invocation in
                     Parse(File.ReadAllText(path))
                         .DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (invocation.Expression is not MemberAccessExpressionSyntax member)
                    continue;
                if (!ForbiddenSinks.Contains(member.Name.Identifier.ValueText))
                    continue;
                string receiver = member.Expression.ToString();
                if (!receiver.EndsWith("PUtil", StringComparison.Ordinal)
                    && !receiver.EndsWith("Debug", StringComparison.Ordinal))
                    continue;
                offenders.Add(
                    Path.GetRelativePath(root, path) + ": " + invocation);
            }
        }
        if (offenders.Count == 0) return;
        throw Failure(
            "these raise a Unity LogType.Error, which arms ONI's crash dialog"
            + " and quits the process on the next scene load; report them"
            + " through ProductionLog.LogError instead: "
            + string.Join(" | ", offenders));
    }

    private static readonly HashSet<string> ForbiddenSinks = new(StringComparer.Ordinal)
    {
        "LogError",
        "LogErrorFormat",
        "LogException",
        "LogAssertion",
    };

    private static bool IsGenerated(string path)
    {
        string normalized = path.Replace('\\', '/');
        return normalized.Contains("/obj/", StringComparison.Ordinal)
            || normalized.Contains("/bin/", StringComparison.Ordinal);
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw Failure("missing production source: " + path);
        return File.ReadAllText(path);
    }

    private static string Method(string source, string methodName)
        => Parse(source).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName)
            .ToFullString();

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static void Require(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            return;
        throw Failure("missing required token: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            return;
        throw Failure("forbidden token: " + token);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start);
                 current != null;
                 current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName,
                        "ONI_Together/ONI_Together.csproj")))
                    return current.FullName;
            }
        }
        throw Failure("could not locate ONI_Together repository root");
    }

    private static InvalidOperationException Failure(string detail)
        => new("mod error severity contract: " + detail);
}
