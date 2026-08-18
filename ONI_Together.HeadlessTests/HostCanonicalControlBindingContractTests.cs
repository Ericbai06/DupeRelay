using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class HostCanonicalControlBindingContractTests
{
    internal static int RunCli()
    {
        try
        {
            FormalCoordinatorRebindsTheFreshGenesisControlSlot();
            Console.WriteLine("PASS host canonical control binding contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL host canonical control binding contract: " + error);
            return 1;
        }
    }

    private static void FormalCoordinatorRebindsTheFreshGenesisControlSlot()
    {
        VerifyTemporaryGenesisBindingIsReleased();
        VerifyCoordinatorOwnsFormalBinding();
        VerifyRootPassesTheFormalSlot();
        VerifyGenesisAndRootShareTheSlot();
    }

    private static void VerifyTemporaryGenesisBindingIsReleased()
    {
        string registration = Source(
            "Multiplayer/Host/Joining/CanonicalControlRegistrationSource.cs");
        Require(registration, "new RestoreExecutor(_slot)");
        RequireOrdered(
            Type(registration, "CanonicalControlExecutionSlot"),
            "public IDisposable BindTemporary(",
            "return new TemporaryBinding(this, sink);",
            "private void ReleaseTemporary(",
            "_sink = null;");

        string genesis = Source(
            "Multiplayer/Host/Genesis/FreshHostGenesisBootstrapExecutor.cs");
        string executeTick = Method(
            Type(genesis, "FreshHostGenesisBootstrapExecutor"), "ExecuteTick");
        RequireOrdered(
            executeTick,
            "using (_ports.ControlSlot.BindTemporary(execution))",
            "preparation.Owner.FreshGenesisTickTransaction.Execute(",
            "new FreshGenesisTickRequest(");
    }

    private static void VerifyCoordinatorOwnsFormalBinding()
    {
        string cut = Source(
            "Multiplayer/Host/Joining/CanonicalCutCoordinator.cs");
        RequireOrdered(
            Type(cut, "CanonicalCutCoordinator"),
            "internal void BindControlExecution(",
            "slot.Bind(this);");

        string coordinator = Source(
            "Multiplayer/Host/HostAuthorityCoordinator.cs");
        string coordinatorType = Type(coordinator, "HostAuthorityCoordinator");
        Require(coordinatorType, "internal void BindCanonicalControlExecution(");
        RequireOrdered(
            Method(coordinatorType, "BindCanonicalControlExecution"),
            "if (controlExecution == null)",
            "_cut.BindControlExecution(controlExecution);");

        string sessionSlot = Source(
            "Multiplayer/Integration/Bootstrap/HostAuthoritySessionSlot.cs");
        string bind = Method(Type(sessionSlot, "HostAuthoritySessionSlot"), "Bind");
        Require(bind, "CanonicalControlExecutionSlot controlExecution");
        RequireOrdered(
            bind,
            "coordinator.BindCanonicalControlExecution(controlExecution);",
            "_coordinator = coordinator;");
    }

    private static void VerifyRootPassesTheFormalSlot()
    {
        string root = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        string rootType = Type(root, "MultiplayerPersistentRoot");
        Require(rootType, "private readonly CanonicalControlExecutionSlot");
        Require(rootType, "CanonicalControlExecutionSlot canonicalControlExecution");
        // The root passes itself as the third argument: it is the snapshot
        // refresh source the admission path re-cuts through, and binding the
        // session without it left every joiner admitted onto a snapshot the
        // host had already ticked past.
        RequireOrdered(
            Method(rootType, "BindHostSession"),
            "coordinator = _planes.HostSessions.Create(seed);",
            "_planes.Host.Bind(",
            "coordinator, _canonicalControlExecution, this);");

        string rootComposition = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        string compose = Method(
            Type(rootComposition, "ProductionPersistentRootComposition"), "Compose");
        RequireOrdered(
            compose,
            "new MultiplayerPersistentRoot(",
            "preRoot.Protocol.ControlExecution");
    }

    private static void VerifyGenesisAndRootShareTheSlot()
    {
        string providerComposition = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationProviderComposition.cs");
        RequireOrdered(
            providerComposition,
            "new FreshHostGenesisExecutionPorts(",
            "preRoot.Protocol.ControlExecution");

        string preRoot = Source(
            "Multiplayer/Integration/Runtime/ProductionPreRootComposition.cs");
        Require(preRoot, "var controlExecution = new CanonicalControlExecutionSlot();");
        RequireOrdered(
            Type(preRoot, "ProductionProtocolGraph"),
            "ControlExecution = controlExecution");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw Failure("missing production source: " + relativePath);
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
        => new("host canonical control binding contract: " + detail);
}
