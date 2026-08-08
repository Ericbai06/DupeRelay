using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class GenerationNativePlanRearmLoggingContractTests
{
    internal static int RunCli()
    {
        try
        {
            RearmPreservesExactNativeArmWithoutSynchronousLogging();
            Console.WriteLine(
                "PASS generation native plan rearm logging contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL generation native plan rearm logging contract: "
                + error);
            return 1;
        }
    }

    private static void RearmPreservesExactNativeArmWithoutSynchronousLogging()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/GenerationSimulationAggregate.cs");
        string planState = Type(source, "GenerationNativeStepPlanState");
        string rearm = Method(planState, "RearmAfterNativeExecution");

        Require(rearm, "_native.Arm(_armed);");
        foreach (string loggingToken in new[]
        {
            "ProductionLog.",
            "Debug.Log",
            "Debug.LogWarning",
            "Debug.LogError",
            "[U8-probe]",
        })
        {
            RequireAbsent(rearm, loggingToken);
        }
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together",
            relativePath);
        if (!File.Exists(path))
            throw Failure("missing production source: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName)
            .ToFullString();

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
        throw Failure("forbidden synchronous logging token: " + token);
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
        => new("generation native plan rearm logging contract: " + detail);
}
