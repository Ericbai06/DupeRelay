using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class SteamClientAdmissionPromotionContractTests
{
    internal static int RunCli()
    {
        try
        {
            ClientHostPromotionUsesLogicalConnectionBinding();
            Console.WriteLine("PASS Steam client admission promotion contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL Steam client admission promotion contract: " + error);
            return 1;
        }
    }

    private static void ClientHostPromotionUsesLogicalConnectionBinding()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/TransportDirectories.cs");
        string method = Method(
            Type(source, "NetworkSessionTransportDirectory"),
            "TryPromoteAcceptedClientHost");

        RequireOrdered(method,
            "Matches(host.Source, _clientHostCarrier?.Identity)",
            "host.Connection.Equals(CreateBinding(host.Source))",
            "admission.LeaseBinding.Equals(host.LeaseBinding)",
            "BindClientHost(new AuthenticatedTransportConnection(");
        RequireAbsent(
            method,
            "ReferenceEquals(host.Connection, _clientHostCarrier.Connection)");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "Steam client admission promotion source is missing: " + path);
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

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw Failure("forbidden native-handle comparison: " + token);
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
            "Steam client admission promotion contract violation: " + detail);
}
