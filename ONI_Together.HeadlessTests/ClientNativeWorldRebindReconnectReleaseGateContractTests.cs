using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static partial class ClientNativeWorldRebindContractTests
{
    private static void ReconnectOwnerReleaseGateIsTypedAndFailClosed()
    {
        string activationSource = Source(
            "Multiplayer/Integration/Runtime/ProductionClientReconnectActivation.cs");
        string controlSource = Source(
            "Multiplayer/Integration/Transport/GenerationControl.cs");
        string bridgeSource = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs");

        RequireReconnectInterfaceClose(activationSource);
        RequireConcreteCloseGate(activationSource);
        RequireSlotCloseGate(activationSource);
        RequireControlCloseOrder(controlSource);
        RequireBridgeCloseFailureBoundary(bridgeSource);
    }

    private static void RequireReconnectInterfaceClose(string source)
    {
        string contract = Type(source, "IClientReconnectActivation");
        MethodDeclarationSyntax[] closeMethods = Parse(contract)
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText == "Close")
            .ToArray();
        Require(closeMethods.Length == 1,
            "IClientReconnectActivation must expose exactly one Close method");
        MethodDeclarationSyntax close = closeMethods[0];
        Require(close.ReturnType.ToString() == "void",
            "IClientReconnectActivation.Close must be a void gate");
        Require(close.ParameterList.Parameters.Count == 0,
            "IClientReconnectActivation.Close must not accept a non-exact owner");
        RequireOrdered(contract,
            "bool TryActivate();",
            "void Close();");
    }

    private static void RequireConcreteCloseGate(string source)
    {
        string concrete = Type(source, "ProductionClientReconnectActivation");
        Require(concrete, ": IClientReconnectActivation");
        Require(concrete, "private bool _closed;");

        string activate = Method(concrete, "TryActivate");
        RequireOrdered(activate,
            "lock (_gate)",
            "if (_closed)",
            "return false;",
            "if (_activated)");

        string close = Method(concrete, "Close");
        RequireOrdered(close,
            "lock (_gate)",
            "_closed = true;");
        RequireAbsent(close, "TryActivate(");
    }

    private static void RequireSlotCloseGate(string source)
    {
        string slot = Type(source, "ProductionClientReconnectActivationSlot");
        Require(slot, ": IClientReconnectActivation");

        string bind = Method(slot, "Bind");
        RequireOrdered(bind,
            "lock (_gate)",
            "if (_active != null)",
            "_active = activation");

        string activate = Method(slot, "TryActivate");
        RequireOrdered(activate,
            "IClientReconnectActivation active;",
            "lock (_gate) active = _active;",
            "lock (_gate)",
            "if (!ReferenceEquals(_active, active))",
            "return active != null && active.TryActivate();");

        string close = Method(slot, "Close");
        RequireOrdered(close,
            "IClientReconnectActivation active;",
            "lock (_gate) active = _active;",
            "lock (_gate)",
            "if (!ReferenceEquals(_active, active))",
            "active?.Close();");
        RequireAbsent(close, "ClearExact(");
    }

    private static void RequireControlCloseOrder(string source)
    {
        string control = Type(source, "ProductionSessionControl");
        Require(control,
            "private readonly IClientReconnectActivation "
                + "_reconnectActivationInstance;");

        string pump = Method(control, "TryPump");
        RequireOrdered(pump,
            "try",
            "TransportPumpResult result = TransportLifecycle.TryPump();",
            "AdvanceClientAfterPump()",
            "catch (Exception)",
            "Terminate();",
            "return TransportPumpResult.Faulted;");
        Require(pump, "Terminate();\n            return TransportPumpResult.Faulted;");

        string terminate = Method(control, "Terminate");
        RequireOrdered(terminate,
            "Exception failure = null;",
            "try { _reconnectActivationInstance.Close(); }",
            "catch (Exception exception) { failure ??= exception; }",
            "TryCloseClientActivation(ref failure);",
            "try { _dispatch.TerminateDispatch(); }",
            "Bootstrap.ReleaseGeneration(CanonicalGeneration, this);",
            "_termination.TerminateSession();",
            "generation termination failed closed.");
        Require(Count(terminate, "_reconnectActivationInstance.Close();") == 1,
            "Terminate must close exactly the exact reconnect instance once");
        RequireAbsent(terminate, "_reconnectActivation.Close();");

        string release = Method(control, "Release");
        RequireOrdered(release,
            "_terminal = true;",
            "try { _reconnectActivationInstance.Close(); }",
            "catch (Exception exception) { failure ??= exception; }",
            "TryCloseClientActivation(ref failure);",
            "try { _dispatch.TerminateDispatch(); }",
            "Bootstrap.ReleaseGeneration(CanonicalGeneration, this);",
            "owner.ReleaseExact(this, this);",
            "_reconnectActivation.ClearExact(_reconnectActivationInstance);",
            "generation control release failed closed.");
        Require(Count(release, "_reconnectActivationInstance.Close();") == 1,
            "Release must close exactly the exact reconnect instance once");
        RequireAbsent(release, "_reconnectActivation.Close();");
        RequireReleaseExactCleanup(release);
    }

    private static void RequireReleaseExactCleanup(string release)
    {
        RequireOrdered(release,
            "bool ownerReleased = false;",
            "owner.ReleaseExact(this, this);",
            "ownerReleased = true;",
            "catch (Exception exception)",
            "failure ??= exception;",
            "if (ownerReleased)",
            "_reconnectActivation.ClearExact(_reconnectActivationInstance);",
            "catch (Exception exception)",
            "failure ??= exception;",
            "finally",
            "lock (_gate) _owner = null;");
        Require(Count(release, "owner.ReleaseExact(this, this);") == 1,
            "Release must have one exact owner release attempt");
        Require(Count(release, "_reconnectActivation.ClearExact(") == 1,
            "Release must have one exact reconnect slot clear attempt");
        Require(Count(release, "_owner = null;") == 1,
            "Release must clear the owner only in the successful-release cleanup");
        Require(release.IndexOf("_owner = null;", StringComparison.Ordinal)
                > release.IndexOf(
                    "_reconnectActivation.ClearExact(_reconnectActivationInstance);",
                    StringComparison.Ordinal),
            "Release must not clear the owner before exact reconnect cleanup");
    }

    private static void RequireBridgeCloseFailureBoundary(string source)
    {
        string bridge = Type(source, "ProductionSessionLifecycleBridge");
        string activate = Method(bridge, "TryActivateClient");
        RequireOrdered(activate,
            "if (!IsClientIdentity(localAuthority))",
            "AuthenticatedControlBootstrap bootstrap = _pendingClientBootstrap",
            "if (!_clientPreloads.TryReadAuthenticatedPreload(",
            "bool handedToCoordinator = false;",
            "try",
            "handedToCoordinator = true;",
            "_activeRuntime = _coordinator.AssembleClient(",
            "catch (ArgumentException)",
            "if (!handedToCoordinator)",
            "_clientPreloads.ReleaseAttempt(bootstrap);",
            "catch (InvalidOperationException)",
            "if (!handedToCoordinator)",
            "_clientPreloads.ReleaseAttempt(bootstrap);");
        RequireAbsent(activate, "_clientReconnect");
        RequireAbsent(activate, "fallback");
        RequireAbsent(activate, "Fallback");
    }

    private static int Count(string source, string token)
        => source.Split(token, StringSplitOptions.None).Length - 1;
}
