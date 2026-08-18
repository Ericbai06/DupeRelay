using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class SteamTransportFaultDetailsContractTests
{
    internal static int RunCli()
    {
        try
        {
            NativeFaultDetailsAreTyped();
            SteamTerminalCallbackCapturesNativeDetails();
            ClientMessageTerminalPreservesNativeDetails();
            RuntimeStatusPublishesNativeDetails();
            Console.WriteLine("PASS Steam transport fault details contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL Steam transport fault details contract: " + error);
            return 1;
        }
    }

    private static void NativeFaultDetailsAreTyped()
    {
        string contracts = Source(
            "Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs");
        Require(contracts, "public sealed class NativeTransportFaultDetails");
        string details = Type(contracts, "NativeTransportFaultDetails");
        Require(details, "public string ConnectionState { get; }");
        Require(details, "public int? EndReason { get; }");
        Require(details, "public string EndDebug { get; }");
        Require(details, "public string ConnectionDescription { get; }");

        string terminal = Type(contracts, "NativeTransportTerminalException");
        Require(terminal,
            "public NativeTransportFaultDetails Details { get; }");

        string outcome = Type(contracts, "TransportPumpOutcome");
        Require(outcome,
            "public NativeTransportFaultDetails NativeFault { get; }");
        Require(outcome, "NativeTransportFaultDetails nativeFault");

        string pump = Method(
            Type(contracts, "SessionTransportLifecycle"), "TryPump");
        Require(pump, "NativeTransportTerminalException terminal");
        Require(pump, "terminal.Details");
        // The typed terminal is answered before the catch-all, so its own cause
        // and connection details reach the outcome. With the order the other
        // way round every terminal callback was flattened into
        // "NativePumpThrew" with nothing attached to say what really died.
        RequireOrdered(pump,
            "terminal.Cause",
            "terminal.Details",
            "TransportFaultCause.NativePumpThrew");
    }

    private static void SteamTerminalCallbackCapturesNativeDetails()
    {
        string steam = Source(
            "Networking/Transport/Steamworks/"
                + "SteamworksNativeTransportLifecycle.cs");
        string lifecycle = Type(
            steam, "SteamworksNativeTransportLifecycle");
        Require(lifecycle, "NativeTransportFaultDetails _terminalDetails");
        Require(lifecycle, "m_info.m_eState");
        Require(lifecycle, "m_info.m_eEndReason");
        Require(lifecycle, "m_info.m_szEndDebug");
        Require(lifecycle, "m_info.m_szConnectionDescription");
        // The cause is explicit now: a closed carrier is reported as
        // NativeCarrierClosed rather than defaulting to a pump throw the
        // reader would then hunt a nonexistent exception for.
        Require(lifecycle, "TransportFaultCause.NativeCarrierClosed, details);");
        Require(lifecycle, "NativeTransportTerminalException");

        string callback = Method(lifecycle, "HandleConnectionStatus");
        Require(callback, "NativeTransportFaultDetails details");
        RequireOrdered(callback,
            "data.m_info.m_eState",
            "data.m_info.m_eEndReason",
            "data.m_info.m_szEndDebug",
            "data.m_info.m_szConnectionDescription",
            "TransportFaultCause.NativeCarrierClosed, details);");

        string pump = Method(lifecycle, "PumpNative");
        Require(pump, "SteamAPI.RunCallbacks();");
        Require(pump, "NativeTransportTerminalException");
        Require(pump, "_terminalDetails");
    }

    private static void RuntimeStatusPublishesNativeDetails()
    {
        string status = Source(
            "Multiplayer/Integration/Bootstrap/RuntimeStatusPort.cs");
        string runtime = Type(status, "RuntimeSessionStatus");
        Require(runtime,
            "public string ClientTransportState { get; }");
        Require(runtime,
            "public int? ClientTransportEndReason { get; }");
        Require(runtime,
            "public string ClientTransportEndDebug { get; }");
        Require(runtime,
            "public string ClientTransportConnectionDescription { get; }");
        Require(runtime, "transportFault?.NativeFault");

        string queries = Source("DebugTools/DebugMenu.AgentQueries.cs");
        Require(queries, "[\"clientTransportState\"]");
        Require(queries, "runtime.ClientTransportState");
        Require(queries, "[\"clientTransportEndReason\"]");
        Require(queries, "runtime.ClientTransportEndReason");
        Require(queries, "[\"clientTransportEndDebug\"]");
        Require(queries, "runtime.ClientTransportEndDebug");
        Require(queries, "[\"clientTransportConnectionDescription\"]");
        Require(queries, "runtime.ClientTransportConnectionDescription");
    }

    private static void ClientMessageTerminalPreservesNativeDetails()
    {
        string carriers = Source(
            "Networking/Transport/Steamworks/"
                + "SteamworksNativeTransportLifecycle.Carriers.cs");
        string clientDispatch = Method(carriers, "DispatchClientMessage");
        Require(clientDispatch, "CanonicalWireIngressResult.Terminal");
        Require(clientDispatch, "SteamNetworkingSockets.GetConnectionInfo");
        RequireAbsent(clientDispatch, "ReportTerminal();");
        RequireOrdered(
            clientDispatch,
            "SteamNetworkingSockets.GetConnectionInfo",
            "ReportTerminal(");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            path = Path.Combine(FindRepositoryRoot(), relativePath);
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
            "Steam transport fault details contract violation: " + detail);
}
