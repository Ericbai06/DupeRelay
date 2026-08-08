using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class SteamIngressTerminalCauseContractTests
{
    internal static int RunCli()
    {
        try
        {
            TransportFaultCauseIncludesIngressTerminal();
            NativeTerminalExceptionCarriesItsCause();
            SessionTransportPreservesNativeCause();
            SteamClientIngressPublishesIngressCause();
            Console.WriteLine("PASS Steam ingress terminal cause contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL Steam ingress terminal cause contract: " + error);
            return 1;
        }
    }

    private static void TransportFaultCauseIncludesIngressTerminal()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs");
        Require(source, "public enum TransportFaultCause");
        Require(source, "NativePumpThrew");
        Require(source, "NativeIngressTerminal");
    }

    private static void NativeTerminalExceptionCarriesItsCause()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs");
        string terminal = Type(source, "NativeTransportTerminalException");
        Require(terminal, "public TransportFaultCause Cause { get; }");
        Require(terminal, "NativeTransportFaultDetails Details { get; }");
    }

    private static void SessionTransportPreservesNativeCause()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs");
        string pump = Method(
            Type(source, "SessionTransportLifecycle"), "TryPump");
        Require(pump, "terminal.Cause");
        RequireOrdered(
            pump,
            "catch (NativeTransportTerminalException terminal)",
            "TransportPumpOutcome.Faulted(",
            "terminal.Cause",
            "terminal.Details");
    }

    private static void SteamClientIngressPublishesIngressCause()
    {
        string source = Source(
            "Networking/Transport/Steamworks/"
                + "SteamworksNativeTransportLifecycle.Carriers.cs");
        string dispatch = Method(source, "DispatchClientMessage");
        Require(dispatch, "CanonicalWireIngressResult.Terminal");
        Require(dispatch, "SteamNetworkingSockets.GetConnectionInfo");
        Require(dispatch, "ReportTerminal(");
        Require(dispatch,
            "details, TransportFaultCause.NativeIngressTerminal");
        RequireOrdered(
            dispatch,
            "SteamNetworkingSockets.GetConnectionInfo",
            "ReportTerminal(",
            "details, TransportFaultCause.NativeIngressTerminal");

        string lifecycle = Source(
            "Networking/Transport/Steamworks/"
                + "SteamworksNativeTransportLifecycle.cs");
        string type = Type(lifecycle, "SteamworksNativeTransportLifecycle");
        Require(type, "TransportFaultCause _terminalCause");
        Require(type, "new NativeTransportTerminalException(");
        Require(type, "_terminalCause");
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
            "Steam ingress terminal cause contract violation: " + detail);
}
