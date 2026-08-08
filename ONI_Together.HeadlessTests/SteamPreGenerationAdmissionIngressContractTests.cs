using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class SteamPreGenerationAdmissionIngressContractTests
{
    internal static int RunCli()
    {
        try
        {
            PreGenerationAdmissionUsesBootstrapOnly();
            Console.WriteLine(
                "PASS Steam pre-generation admission ingress contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL Steam pre-generation admission ingress contract: "
                + error);
            return 1;
        }
    }

    private static void PreGenerationAdmissionUsesBootstrapOnly()
    {
        string control = Source(
            "Multiplayer/Integration/Transport/GenerationControl.cs");
        string wire = Type(control, "CanonicalWireIngressSlot");
        string session = Type(control, "SessionControlSlot");

        RequireOrdered(
            Method(wire, "Receive"),
            "sessionControl.TryReceive(canonicalBytes, source)",
            "case SessionControlIngressStatus.Not:",
            "root?.Receive(canonicalBytes, source)",
            "CanonicalWireIngressResult.Terminal");
        RequireAbsent(wire, "AuthenticatedControlBootstrap");
        RequireAbsent(wire, "BindPreGeneration");

        Require(session.Contains(
            "private ISessionControlIngress _preGeneration;",
            StringComparison.Ordinal),
            "session slot must own one pre-generation ingress target");
        RequireMethod(session, "BindPreGeneration");
        RequireMethod(session, "ReleasePreGeneration");
        RequireOrdered(
            Method(session, "TryReceive"),
            "if (control != null)",
            "return control.Ingress.TryReceive(canonicalBytes, source);",
            "preGeneration.TryReceive(canonicalBytes, source)",
            "SessionControlIngressStatus.Terminal");
        RequireAbsent(
            Method(session, "TryPump"),
            "_preGeneration");

        string preload = Source(
            "Multiplayer/Integration/Runtime/AuthenticatedClientPreloadSource.cs");
        string preloadType = Type(preload, "AuthenticatedClientPreloadSource");
        Require(preloadType.Contains(
            "private readonly SessionControlSlot _controlSlot;",
            StringComparison.Ordinal),
            "bootstrap owner must receive the shared session control slot");
        RequireOrdered(
            Constructor(preloadType, "AuthenticatedClientPreloadSource"),
            "SessionControlSlot controlSlot",
            "_controlSlot = controlSlot");
        RequireOrdered(
            Method(preloadType, "PrepareBootstrap"),
            "_bootstrap = _controls.PrepareBootstrap(_inputs);",
            "_controlSlot.BindPreGeneration(_bootstrap.Ingress);",
            "return _bootstrap;");
        RequireOrdered(
            Method(preloadType, "ReleaseAttempt"),
            "RequireCurrent(bootstrap);",
            "_controlSlot.ReleasePreGeneration(bootstrap.Ingress);",
            "bootstrap.TerminateAttempt();",
            "ClearCurrent();");
        RequireOrdered(
            Method(preloadType, "ReleaseActive"),
            "RequireCurrent(bootstrap);",
            "_controlSlot.ReleasePreGeneration(bootstrap.Ingress);",
            "bootstrap.TerminateAttempt();",
            "ClearCurrent();");

        string composition = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationProviderComposition.cs");
        RequireOrdered(
            composition,
            "new AuthenticatedClientPreloadSource(",
            "owners.SessionControlFactory,",
            "owners.Artifacts,",
            "preRoot.Generation.Control)");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together",
            relativePath);
        if (!File.Exists(path))
            throw Failure("source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName)
            .ToFullString();

    private static string Method(string type, string methodName)
        => Parse(type).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName)
            .ToFullString();

    private static string Constructor(string type, string typeName)
        => Parse(type).DescendantNodes()
            .OfType<ConstructorDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName)
            .ToFullString();

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1,
                StringComparison.Ordinal);
            if (current < 0)
                throw Failure("missing or out-of-order source token: " + token);
            previous = current;
        }
    }

    private static void RequireMethod(string type, string methodName)
    {
        if (!Parse(type).DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(node => node.Identifier.ValueText == methodName))
        {
            throw Failure("missing required method: " + methodName);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw Failure(message);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw Failure("forbidden pre-generation wiring token: " + token);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            DirectoryInfo? directory = new DirectoryInfo(start);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName,
                        "ONI_Together.sln")))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }
        throw Failure("repository root was not found");
    }

    private static InvalidOperationException Failure(string detail)
        => new("Steam pre-generation admission ingress contract violation: "
            + detail);
}
