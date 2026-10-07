using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class ClientSessionActivationContractTests
{
    internal static int RunCli()
    {
        try
        {
            ClientSessionActivationIsFailClosed();
            Console.WriteLine("PASS  client session activation contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL  client session activation contract: " + error);
            return 1;
        }
    }

    internal static void ClientSessionActivationIsFailClosed()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/ClientSessionActivationSlot.cs");
        string request = Type(source, "ClientSessionActivationRequest");
        string slot = Type(source, "ClientSessionActivationSlot");

        RequestRequiresAHello(request);
        CarrierFailureTerminates(slot);
        StartFailureTerminates(slot);
        TerminateClientIsTerminalAndDelegated(slot);
        InvalidAndDuplicateArmTerminates(slot);
        ProductionControlOwnsAndClosesClientActivation();
    }

    /// <summary>
    /// A join is a Hello, and there is no second way in.
    /// </summary>
    /// <remarks>
    /// This used to demand exactly one of Hello or Reconnect. The reconnect
    /// route was deleted, so the pin now says the opposite about it: the
    /// request carries a Hello, nothing may stand in for it, and no Reconnect
    /// comes back. A pin that still described the removed route only asserted
    /// that the deletion had not happened.
    /// </remarks>
    private static void RequestRequiresAHello(string request)
    {
        Require(request,
            "public INativeClientTransportConfiguration NativeConfiguration");
        Require(request, "public ClientHello Hello { get; }");
        RequireAbsent(request, "Reconnect");
        string constructor = Constructor(request);
        RequireOrdered(constructor,
            "NativeConfiguration = nativeConfiguration",
            "throw new ArgumentNullException(nameof(nativeConfiguration))",
            "Hello = hello ?? throw new ArgumentNullException(nameof(hello))");
        RequireAbsent(constructor, "default(");
        RequireAbsent(constructor, "Fallback");
    }

    private static void CarrierFailureTerminates(string slot)
    {
        string advance = Method(slot, "Advance");
        RequireOrdered(advance,
            "_carriers.TryResolveClientHostCarrier(out _)",
            "ClientSessionActivationAdvanceResult.AwaitingHostCarrier");
        Require(advance, "catch");
        RequireOrdered(advance,
            "catch",
            "Terminalize();",
            "return ClientSessionActivationAdvanceResult.Terminal;");
        RequireAbsent(advance, "throw;");
    }

    private static void StartFailureTerminates(string slot)
    {
        string start = Method(slot, "Start");
        Require(start, "started = hello != null && _control.TryStartHello(hello);");
        RequireAbsent(start, "Reconnect");
        Require(start, "catch");
        RequireOrdered(start,
            "catch",
            "Terminalize();",
            "return ClientSessionActivationAdvanceResult.Terminal;");
        RequireAbsent(start, "throw;");
    }

    private static void TerminateClientIsTerminalAndDelegated(string slot)
    {
        string terminate = Method(slot, "Terminate");
        Require(terminate, "Terminalize();");
        string terminalize = Method(slot, "Terminalize");
        RequireOrdered(terminalize,
            "SetTerminalLocked();",
            "_control.TerminateClient();");
        Require(slot, "ClientSessionActivationState.Terminal");
        RequireOrdered(Method(slot, "Advance"),
            "if (_state == ClientSessionActivationState.Terminal)",
            "return ClientSessionActivationAdvanceResult.Terminal;");
    }

    private static void InvalidAndDuplicateArmTerminates(string slot)
    {
        // The arming overload the request delegates to. With one route left,
        // "exactly one of two" collapses to "the one there is": a second arm
        // and a missing hello are still both terminal.
        string arm = Method(slot, "TryArm", 1, "ClientHello");
        RequireOrdered(arm,
            "terminal = _state != ClientSessionActivationState.Unarmed",
            "|| hello == null",
            "SetTerminalLocked();");
        RequireAbsent(arm, "reconnect");
        RequireOrdered(arm,
            "if (terminal) Terminalize();",
            "return !terminal;");
        Require(slot, "if (request == null) throw new ArgumentNullException(nameof(request));");
    }

    private static void ProductionControlOwnsAndClosesClientActivation()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/GenerationControl.cs");
        string control = Type(source, "ProductionSessionControl");

        ClientTransportActivationFailureTerminates(control);
        ClientActivationCloseIsSharedAndOneShot(control);
        PumpAcceptsOnlyLiveClientActivationResults(control);
    }

    private static void ClientTransportActivationFailureTerminates(string control)
    {
        string activate = Method(control, "TryActivateClient");
        RequireOrdered(activate,
            "_clientActivationOwned = true;",
            "try",
            "result = TransportActivation.TryActivateClient(",
            "catch",
            "Terminate();",
            "throw;");
        RequireOrdered(activate,
            "if (result != NativeTransportActivationResult.Started",
            "|| !ClientActivation.TryArm(request))",
            "Terminate();",
            "return result == NativeTransportActivationResult.Started");
    }

    private static void ClientActivationCloseIsSharedAndOneShot(string control)
    {
        string terminate = Method(control, "Terminate");
        string release = Method(control, "Release");
        string close = Method(control, "TryCloseClientActivation");

        Require(terminate, "TryCloseClientActivation(ref failure);");
        Require(release, "TryCloseClientActivation(ref failure);");
        RequireOrdered(close,
            "close = _clientActivationOwned && !_clientActivationCloseIssued;",
            "if (close) _clientActivationCloseIssued = true;",
            "if (!close) return;",
            "ClientActivation.Terminate();");
    }

    private static void PumpAcceptsOnlyLiveClientActivationResults(string control)
    {
        string advance = Method(control, "AdvanceClientAfterPump");
        Require(advance,
            "ClientSessionActivationAdvanceResult.Started");
        Require(advance,
            "ClientSessionActivationAdvanceResult.AlreadyStarted");
        Require(advance,
            "ClientSessionActivationAdvanceResult.AwaitingHostCarrier");
        RequireAbsent(advance,
            "ClientSessionActivationAdvanceResult.Terminal");
        RequireAbsent(advance,
            "ClientSessionActivationAdvanceResult.StartInFlight");
        RequireAbsent(advance,
            "ClientSessionActivationAdvanceResult.Unarmed");

        string pump = Method(control, "TryPump");
        PumpReturnsExistingOutcomesBeforeClientAdvance(pump);
        PumpAdvancesOnlyPumpedOutcome(pump);
    }

    private static void PumpReturnsExistingOutcomesBeforeClientAdvance(
        string pump)
    {
        RequireExpectedOrdered(
            [
                "TransportPumpOutcome outcome = TransportLifecycle.TryPump();",
                "if (outcome.Result == TransportPumpResult.Unbound)",
                "return outcome;",
                "if (outcome.Result == TransportPumpResult.Faulted)",
                "ReportTransportFault(outcome);",
                "TerminateAfterFault(outcome);",
                "return outcome;",
            ],
            pump);
    }

    private static void PumpAdvancesOnlyPumpedOutcome(string pump)
    {
        // Deferred hello admission belongs after a successful transport pump.
        // Both it and activation must remain inside this exact result branch;
        // textual adjacency of an old && expression no longer describes it.
        var tree = Parse(pump);
        IfStatementSyntax pumped = tree.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(statement => statement.Condition.ToString()
                == "outcome.Result == TransportPumpResult.Pumped");
        string body = pumped.Statement.ToFullString();
        RequireOrdered(body,
            "Ingress.PumpDeferredHellos() == SessionControlIngressStatus.Terminal",
            "TransportPumpOutcome.Faulted(",
            "TransportFaultCause.NativeIngressTerminal",
            "ReportTransportFault(deferredFault);",
            "TerminateAfterFault(deferredFault);",
            "return deferredFault;",
            "if (AdvanceClientAfterPump()) return outcome;");
        foreach (string call in new[] { "Ingress.PumpDeferredHellos", "AdvanceClientAfterPump" })
        {
            InvocationExpressionSyntax[] invocations = tree.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Where(invocation => invocation.Expression.ToString() == call).ToArray();
            if (invocations.Length != 1 || !invocations[0].Ancestors().OfType<IfStatementSyntax>()
                .Any(ancestor => ancestor.Span == pumped.Span))
                throw Failure(call + " must run once, only inside the successful transport-pump branch");
        }
        IfStatementSyntax terminal = pumped.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(statement => statement.Condition.ToString().Contains("Ingress.PumpDeferredHellos()"));
        RequireOrdered(terminal.Statement.ToFullString(),
            "ReportTransportFault(deferredFault);", "TerminateAfterFault(deferredFault);", "return deferredFault;");
        RequireAbsent(terminal.Statement.ToFullString(), "AdvanceClientAfterPump");
        RequireOrdered(pump.Substring(pumped.Span.End),
            "TerminateAfterFault(null);",
            "return TransportPumpOutcome.Faulted(",
            "TransportFaultCause.ClientAdvanceRejectedAfterPump);",
            "catch (Exception error)",
            "TerminateAfterFault(null);",
            "TransportFaultCause.ClientActivationAdvanceThrew");
        RequireExpectedAbsent("return TransportPumpResult.Faulted;", pump);
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("activation source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == typeName).ToFullString();

    private static string Method(
        string type,
        string methodName,
        int? parameterCount = null,
        string? firstParameterType = null)
        => Parse(type).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == methodName
                && (!parameterCount.HasValue
                    || method.ParameterList.Parameters.Count == parameterCount.Value)
                && (firstParameterType == null
                    || (method.ParameterList.Parameters.Count > 0
                        && method.ParameterList.Parameters[0].Type?.ToString()
                            == firstParameterType)))
            .ToFullString();

    private static string Constructor(string type)
        => Parse(type).DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Single().ToFullString();

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw Failure("missing source token: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw Failure("forbidden source token: " + token);
    }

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

    private static void RequireExpectedAbsent(
        string expectedAbsent,
        string actual)
    {
        if (actual.Contains(expectedAbsent, StringComparison.Ordinal))
            throw Failure("forbidden source token: " + expectedAbsent);
    }

    private static void RequireExpectedOrdered(
        string[] expected,
        string actual)
    {
        int previous = -1;
        foreach (string token in expected)
        {
            int current = actual.IndexOf(
                token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw Failure("missing or out-of-order source token: " + token);
            previous = current;
        }
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory != null;
                 directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName,
                        "ONI_Together/ONI_Together.csproj")))
                    return directory.FullName;
            }
        }
        throw Failure("ONI_Together repository root was not found");
    }

    private static InvalidOperationException Failure(string message)
        => new("client session activation contract: " + message);
}
