using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class SteamIngressExceptionCauseContractTests
{
    internal static int RunCli()
    {
        try
        {
            TransportFaultCauseIncludesIngressException();
            TerminalExceptionRetainsOriginalInnerException();
            SessionTransportPublishesOriginalInnerException();
            SteamIngressCatchPreservesCauseAndException();
            SteamLifecycleRetainsTerminalException();
            Console.WriteLine("PASS Steam ingress exception cause contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL Steam ingress exception cause contract: " + error);
            return 1;
        }
    }

    private static void TransportFaultCauseIncludesIngressException()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs");
        Require(source, "NativeIngressThrew");
    }

    private static void TerminalExceptionRetainsOriginalInnerException()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs");
        string terminal = Type(source, "NativeTransportTerminalException");
        Require(terminal, "Exception inner");
        // The sentence names whichever transport observed the callback now
        // that LiteNet raises this too, so the pin is on what has to survive:
        // the caller's exception reaches the base constructor unchanged.
        RequireOrdered(
            terminal,
            "Exception inner",
            "string transport = \"Steam\")",
            ": base(",
            "lifecycle observed a terminal callback.\",",
            "inner)");
    }

    private static void SessionTransportPublishesOriginalInnerException()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs");
        string pump = Method(
            Type(source, "SessionTransportLifecycle"), "TryPump");
        int faultedStart = pump.IndexOf(
            "TransportPumpOutcome.Faulted(", StringComparison.Ordinal);
        if (faultedStart < 0)
            throw Failure("transport faulted outcome call is missing");
        string faultedCall = pump.Substring(faultedStart);
        RequireOrdered(
            faultedCall,
            "terminal.Cause",
            "inner",
            "terminal.Details");
    }

    private static void SteamIngressCatchPreservesCauseAndException()
    {
        string source = Source(
            "Networking/Transport/Steamworks/"
                + "SteamworksNativeTransportLifecycle.Carriers.cs");
        // Cause first: it is ReportTerminal's required leading parameter now,
        // precisely so a caller cannot omit it and have someone else's failure
        // reported as a pump throw.
        string client = Method(source, "DispatchClientMessage");
        RequireOrdered(
            client,
            "catch (Exception exception)",
            "TransportFaultCause.NativeIngressThrew",
            "ReadConnectionDetails(message.m_conn)",
            "exception);");
        string host = Method(source, "DispatchHostMessage");
        Require(host, "TransportFaultCause.NativeIngressThrew");
    }

    private static void SteamLifecycleRetainsTerminalException()
    {
        string source = Source(
            "Networking/Transport/Steamworks/"
                + "SteamworksNativeTransportLifecycle.cs");
        string lifecycle = Type(source, "SteamworksNativeTransportLifecycle");
        Require(lifecycle, "private Exception _terminalException");
        int terminalStart = lifecycle.IndexOf(
            "new NativeTransportTerminalException(", StringComparison.Ordinal);
        if (terminalStart < 0)
            throw Failure("terminal exception reconstruction is missing");
        Require(
            lifecycle.Substring(terminalStart),
            "_terminalException");
        Require(lifecycle, "_terminalException = null");
        Require(lifecycle, "ReportTerminal(TransportFaultCause.NativePumpThrew, null, exception)");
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
            "Steam ingress exception cause contract violation: " + detail);
}
