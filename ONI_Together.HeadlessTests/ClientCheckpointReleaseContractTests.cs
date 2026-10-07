using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class ClientCheckpointReleaseContractTests
{
    internal static int RunCli()
    {
        try
        {
            ClientCheckpointReleaseIsExplicitAndFailClosed();
            Console.WriteLine("PASS client checkpoint release contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL client checkpoint release contract: " + error);
            return 1;
        }
    }

    internal static void ClientCheckpointReleaseIsExplicitAndFailClosed()
    {
        ReleasePathIsTypedAndExplicit();
        ReleaseIsIdempotentAndClearsBeforeTermination();
        FaultAndResetPathsPreserveTheCheckpoint();
        SessionSlotRetainsAndAdoptsTheCheckpointOwner();
    }

    private static void ReleasePathIsTypedAndExplicit()
    {
        string coordinator = Source(
            "Multiplayer/Client/Syncing/ClientAppliedCheckpointCoordinator.cs");
        string client = Source("Multiplayer/Client/ClientSessionSlot.cs");
        string root = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        string bootstrap = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerRuntimeBootstrap.cs");

        Require(Method(coordinator,
            "ClientAppliedCheckpointCoordinator", "ReleaseCheckpoint"),
            "_store.Clear(_checkpoint.Identity)");
        Require(Method(client, "ClientSessionRuntime", "ReleaseCheckpoint"),
            "CheckpointCoordinator.ReleaseCheckpoint()");
        Require(Method(client, "ClientSessionSlot", "ReleaseCheckpoint"),
            "owner?.ReleaseCheckpoint()");
        Require(Method(root,
            "MultiplayerPersistentRoot", "ReleaseSessionCheckpoint"),
            "_planes.ClientSessions.ReleaseCheckpoint()");
        Require(Method(bootstrap,
            "MultiplayerRuntimeBootstrap", "ReleaseSessionCheckpoint"),
            "root?.ReleaseSessionCheckpoint()");
    }

    private static void ReleaseIsIdempotentAndClearsBeforeTermination()
    {
        string coordinator = Source(
            "Multiplayer/Client/Syncing/ClientAppliedCheckpointCoordinator.cs");
        string release = Method(
            coordinator,
            "ClientAppliedCheckpointCoordinator",
            "ReleaseCheckpoint");
        string root = Method(
            Source("Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs"),
            "MultiplayerPersistentRoot",
            "ReleaseSessionCheckpoint");
        string runtimeRelease = Method(
            Source("Multiplayer/Client/ClientSessionSlot.cs"),
            "ClientSessionRuntime",
            "ReleaseCheckpoint");

        Require(coordinator, "private bool _checkpointReleased;");
        RequireOrdered(release,
            "if (_checkpointReleased)",
            "return;",
            "_store.Clear(_checkpoint.Identity)",
            "_checkpointReleased = true;");
        RequireOrdered(runtimeRelease,
            "CheckpointCoordinator.ReleaseCheckpoint()",
            "Terminate(");
        RequireOrdered(root,
            "_planes.ClientSessions.ReleaseCheckpoint()",
            "ResetSessionCore()");
    }

    private static void FaultAndResetPathsPreserveTheCheckpoint()
    {
        string coordinator = Source(
            "Multiplayer/Client/Syncing/ClientAppliedCheckpointCoordinator.cs");
        string client = Source("Multiplayer/Client/ClientSessionSlot.cs");
        string root = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        string bootstrap = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerRuntimeBootstrap.cs");

        RequireNoImplicitCheckpointRelease(Method(root,
            "MultiplayerPersistentRoot", "ResetSession"));
        RequireNoImplicitCheckpointRelease(Method(root,
            "MultiplayerPersistentRoot", "ResetSessionCore"));
        RequireNoImplicitCheckpointRelease(Method(root,
            "MultiplayerPersistentRoot", "HandleTransportFault"));
        RequireNoImplicitCheckpointRelease(Method(client,
            "ClientSessionRuntime", "Terminate"));
        string statusClear = Method(Source("Multiplayer/Integration/Runtime/SharedWorldReloadStatus.cs"),
            "SharedWorldReloadStatus", "Clear");
        Require(statusClear, "WaitingForBoundary = Active = Failed = false;");
        Require(statusClear, "Stage = string.Empty; Completed = Total = 0;");
        if (CSharpSyntaxTree.ParseText(statusClear).GetRoot().DescendantNodes()
            .OfType<InvocationExpressionSyntax>().Any())
            throw new InvalidOperationException("presentation status reset must not call checkpoint or session owners");
        RequireAbsent(Method(client,
            "ClientSessionSlot", "Reset"), "ReleaseCheckpoint(");
        RequireAbsent(Method(client,
            "ClientSessionSlot", "EnterTerminal"), "ReleaseCheckpoint(");
        RequireAbsent(bootstrap, "InMemoryClientAppliedCheckpointStore");
        RequireAbsent(bootstrap, "ProductionClientCheckpointStoreOwner");
        RequireAbsent(bootstrap, "IClientAppliedCheckpointStore");
        RequireAbsent(Method(coordinator,
            "ClientAppliedCheckpointCoordinator", "Restore"),
            "_checkpointReleased = false");
        RequireOccurrenceCount(coordinator,
            "_store.Clear(_checkpoint.Identity)", 1);
    }

    private static void RequireNoImplicitCheckpointRelease(string method)
    {
        // Presentation flags now reset with the room channel. Permit only that
        // exact receiver; checkpoint-store Clear and explicit release APIs remain
        // forbidden on fault/reset paths, including conditional-access calls.
        foreach (InvocationExpressionSyntax invocation in CSharpSyntaxTree.ParseText(method)
            .GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            string name = invocation.Expression switch
            {
                MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
                IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
                _ => string.Empty
            };
            if (name is "ReleaseCheckpoint" or "ReleaseSessionCheckpoint"
                || (name == "Clear" && invocation.Expression.ToString() != "SharedWorldReloadStatus.Clear"))
                throw new InvalidOperationException(
                    "client checkpoint release contract forbids implicit checkpoint release: " + invocation);
        }
    }

    private static void SessionSlotRetainsAndAdoptsTheCheckpointOwner()
    {
        string client = Source("Multiplayer/Client/ClientSessionSlot.cs");
        string runtime = Type(client, "ClientSessionRuntime");
        string slot = Type(client, "ClientSessionSlot");
        string bind = Method(client, "ClientSessionSlot", "Bind");
        string reset = Method(client, "ClientSessionSlot", "Reset");
        string release = Method(
            client, "ClientSessionSlot", "ReleaseCheckpoint");

        Require(runtime,
            "public ClientAppliedCheckpointIdentity CheckpointIdentity");
        Require(runtime, "CheckpointCoordinator.Checkpoint.Identity");
        Require(slot, "private ClientSessionRuntime _checkpointOwner;");
        RequireOrdered(reset,
            "retired = _runtime",
            "_runtime = null",
            "if (retired != null)",
            "_checkpointOwner = retired",
            "retired.Terminate(");
        RequireAbsent(reset, "_checkpointOwner = null");

        RequireOrdered(release,
            "owner = _runtime ?? _checkpointOwner",
            "_runtime = null",
            "_checkpointOwner = null",
            "try",
            "owner?.ReleaseCheckpoint()",
            "catch",
            "_checkpointOwner = owner",
            "throw;");

        RequireOrdered(bind,
            "_checkpointOwner != null",
            "if (!_checkpointOwner.CheckpointIdentity.ExactlyEquals(",
            "runtime.CheckpointIdentity",
            "_checkpointOwner.ReleaseCheckpoint()",
            "_checkpointOwner = runtime",
            "_runtime = runtime");
        RequireOccurrenceCount(bind, "ReleaseCheckpoint()", 1);
    }

    private static string Type(string source, string typeName)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        return root.DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName)
            .ToFullString();
    }

    private static string Method(
        string source,
        string typeName,
        string methodName)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        TypeDeclarationSyntax type = root.DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName);
        MethodDeclarationSyntax method = type.Members
            .OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName);
        return method.ToFullString();
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "client checkpoint release source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory);
             current != null;
             current = current.Parent)
        {
            if (File.Exists(Path.Combine(
                    current.FullName, "ONI_Together/ONI_Together.csproj")))
                return current.FullName;
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "client checkpoint release contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "client checkpoint release contract forbids: " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(
                token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    "client checkpoint release contract is missing or out of order: "
                    + token);
            previous = current;
        }
    }

    private static void RequireOccurrenceCount(
        string source,
        string token,
        int expected)
    {
        int count = 0;
        int offset = 0;
        while ((offset = source.IndexOf(
                   token, offset, StringComparison.Ordinal)) >= 0)
        {
            count++;
            offset += token.Length;
        }
        if (count != expected)
            throw new InvalidOperationException(
                "client checkpoint release contract requires " + expected
                + "occurrence(s) of " + token + ", found " + count + ".");
    }
}
