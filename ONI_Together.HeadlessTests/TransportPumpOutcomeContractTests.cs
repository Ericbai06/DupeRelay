using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class TransportPumpOutcomeContractTests
{
    internal static int RunCli()
    {
        try
        {
            TypedTransportOutcomeCarriesEachFaultCause();
            ClientHandshakeFaultIsLatchedAndPublished();
            Console.WriteLine("PASS transport pump outcome contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL transport pump outcome contract: " + error);
            return 1;
        }
    }

    private static void TypedTransportOutcomeCarriesEachFaultCause()
    {
        string lifecycle = Source(
            "Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs");
        Require(lifecycle, "public enum TransportFaultCause");
        Require(lifecycle, "NativePumpThrew");
        Require(lifecycle, "ClientActivationTerminal");
        Require(lifecycle, "ClientAdvanceRejectedAfterPump");
        string outcome = Type(lifecycle, "TransportPumpOutcome");
        Require(outcome, "public TransportPumpResult Result { get; }");
        Require(outcome, "public TransportFaultCause FaultCause { get; }");
        Require(outcome, "public Exception Inner { get; }");

        string nativePump = Method(
            Type(lifecycle, "SessionTransportLifecycle"), "TryPump");
        Require(nativePump, "TransportPumpOutcome TryPump()");
        RequireOrdered(nativePump,
            "catch (NativeTransportTerminalException terminal)",
            "TransportPumpOutcome.Faulted(",
            "terminal.Cause",
            "terminal.Details");
        Require(nativePump, "catch (Exception error)");

        string bootstrap = Source(
            "Multiplayer/Integration/Transport/AuthenticatedControlBootstrap.cs");
        string bootstrapPump = Method(
            Type(bootstrap, "AuthenticatedControlBootstrap"), "TryPump");
        Require(bootstrapPump, "TransportPumpOutcome TryPump()");
        Require(bootstrapPump, "TransportFaultCause.ClientActivationTerminal");

        string generation = Source(
            "Multiplayer/Integration/Transport/GenerationControl.cs");
        Require(generation, "TransportPumpOutcome TryPump();");
        string sessionControl = Method(
            Type(generation, "ProductionSessionControl"), "TryPump");
        Require(sessionControl, "TransportPumpOutcome outcome = TransportLifecycle.TryPump();");
        Require(sessionControl, "TransportFaultCause.ClientAdvanceRejectedAfterPump");
        RequireAbsent(sessionControl, "return TransportPumpResult.Faulted;");
    }

    private static void ClientHandshakeFaultIsLatchedAndPublished()
    {
        string bridge = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs");
        string bridgeType = Type(bridge, "ProductionSessionLifecycleBridge");
        Require(bridgeType, "TransportPumpOutcome _clientHandshakeFault");
        Require(bridgeType, "Action<TransportPumpOutcome> _clientTransportFaulted");
        Require(bridgeType, "BindClientTransportFaulted");
        Require(bridgeType, "ClientHandshakeFault");
        Require(bridgeType, "_pendingClientBootstrap = null;");
        Require(bridgeType, "_clientHandshakeFault = null;");
        string pump = Method(bridgeType, "PumpClientHandshake");
        Require(pump, "TransportPumpOutcome outcome = bootstrap.TryPump();");
        Require(pump, "LatchClientHandshakeFault(outcome)");
        Require(pump, "CreateClientHandshakeFault(outcome)");
        string faultFactory = Method(bridgeType, "CreateClientHandshakeFault");
        Require(faultFactory, "outcome.FaultCause");
        Require(faultFactory, "outcome.Inner");
        string latch = Method(bridgeType, "LatchClientHandshakeFault");
        Require(latch, "_clientTransportFaulted");
        Require(latch, "callback?.Invoke(outcome)");
        RequireOrdered(Method(bridgeType,
                "PumpClientHandshakeBeforeNativeTickCapture"),
            "if (_clientHandshakeFault != null)",
            "return;");

        string bootstrap = Source(
            "Multiplayer/Integration/Bootstrap/PersistentSimulationLoop.cs");
        string transportPump = Method(bootstrap, "PumpTransport");
        Require(bootstrap, "Action<TransportPumpOutcome> _onTransportFault");
        Require(transportPump, "TransportPumpOutcome outcome = _sessionControl.TryPump();");
        Require(transportPump, "outcome.Result");
        Require(transportPump, "fault = outcome;");
        Require(transportPump, "_onTransportFault(fault);");

        string activation = Source(
            "Multiplayer/Integration/Runtime/SessionActivationContracts.cs");
        Require(activation,
            "void OnClientTransportFault(TransportPumpOutcome outcome);");
        string root = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        string fault = Method(Type(root, "MultiplayerPersistentRoot"),
            "HandleTransportFault");
        Require(fault, "TransportPumpOutcome outcome");
        RequireOrdered(fault,
            "_sessionActivationObserver?.OnClientTransportFault(outcome);",
            "ResetSession();");

        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        Require(owner, "IClientSessionActivationObserver");
        string ownerType = Type(owner, "ProductionSessionActivationOwner");
        Require(ownerType,
            "void IClientSessionActivationObserver.OnClientTransportFault(");
        string ownerFault = Method(ownerType, "OnClientTransportFault");
        Require(ownerFault, "TransportPumpOutcome outcome");
        Require(ownerFault,
            "if (_state == SessionState.Idle || _state == SessionState.Terminated)");
        Require(ownerFault, "TerminateFailedAttempt(ref detail)");
        Require(ownerFault, "SetState(SessionState.Terminated");
        Require(ownerFault, "outcome.FaultCause");

        string status = Source(
            "Multiplayer/Integration/Bootstrap/RuntimeStatusPort.cs");
        string statusType = Type(status, "RuntimeSessionStatus");
        Require(statusType,
            "public TransportFaultCause? ClientTransportFaultCause { get; }");
        Require(statusType,
            "IsClientTerminal = client.IsTerminal || clientTransportFaultCause.HasValue");
        string queries = Source("DebugTools/DebugMenu.AgentQueries.cs");
        Require(queries, "runtime.ClientTransportFaultCause");
        Require(queries, "[\"failed\"] = !string.IsNullOrWhiteSpace(error)");
        Require(queries, "runtime.ClientTransportFaultCause.HasValue");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
        {
            path = Path.Combine(FindRepositoryRoot(), relativePath);
        }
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
        throw Failure("forbidden legacy token: " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, StringComparison.Ordinal);
            if (current < 0 || current <= previous)
                throw Failure("required source order is missing at: " + token);
            previous = current;
        }
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            DirectoryInfo? directory = new DirectoryInfo(start);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "ONI_Together.sln")))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }
        throw Failure("repository root was not found");
    }

    private static InvalidOperationException Failure(string detail)
        => new InvalidOperationException(
            "transport pump outcome contract violation: " + detail);
}
