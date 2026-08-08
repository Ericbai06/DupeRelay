using System;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class HostActivationCommitPumpContractTests
{
    internal static int RunCli()
    {
        try
        {
            ClaimedFreshHostActivationKeepsPumpingUntilCanonicalLive();
            Console.WriteLine("PASS host activation commit pump contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL host activation commit pump contract: " + error);
            return 1;
        }
    }

    private static void ClaimedFreshHostActivationKeepsPumpingUntilCanonicalLive()
    {
        string facts = Source(
            "Multiplayer/GameBridge/Native/Simulation/NativePreGenerationNativeTickFactsSource.cs");
        string factsType = Type(facts, "NativePreGenerationNativeTickFactsSource");
        string pump = Method(factsType, "PumpActivationAfterGameUpdate");
        RequireOrdered(
            pump,
            "NativePreGenerationNativeTickFactsState.Sealed",
            "_activationPumpIssued",
            "pump.PumpAfterNativeTickCapture();");
        Require(
            pump,
            "_state == NativePreGenerationNativeTickFactsState.Claimed");

        string bridge = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs");
        string bridgeType = Type(bridge, "ProductionSessionLifecycleBridge");
        string bridgePump = Method(bridgeType, "PumpAfterNativeTickCapture");
        RequireOrdered(
            bridgePump,
            "PumpClientHandshake(clientBootstrap);",
            "TryCommitHostActivationIfCanonicalLive();");
        Require(bridgePump, "_hostActivationAwaitingCanonicalLive");
        Require(bridge, "if (!_hostAuthority.IsCanonicalLive)");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw Failure("missing production source: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName).ToFullString();

    private static string Method(string type, string methodName)
        => Parse(type).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName).ToFullString();

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static void Require(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            return;
        throw Failure("missing required token: " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1,
                StringComparison.Ordinal);
            if (current < 0)
                throw Failure("missing or out-of-order token: " + token);
            previous = current;
        }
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
        => new("host activation commit pump contract: " + detail);
}
