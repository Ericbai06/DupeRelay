using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class SteamCrossTransportLeaseContractTests
{
    internal static int RunCli()
    {
        try
        {
            AdmissionLeaseMayDifferFromLocalTransportGeneration();
            Console.WriteLine("PASS Steam cross-transport lease contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL Steam cross-transport lease contract: " + error);
            return 1;
        }
    }

    private static void AdmissionLeaseMayDifferFromLocalTransportGeneration()
    {
        string composite = Source(
            "Multiplayer/Integration/Transport/Native/Steam/"
            + "CompositeSteamNativeTransportLifecycle.cs");
        RequireOrdered(
            composite,
            "new LoopbackNativeTransportLifecycle(ingress, generations)",
            "new SteamworksNativeTransportLifecycle(ingress, generations)");

        string lease = Type(
            Source("Multiplayer/Client/Session/ClientEpochTransaction.cs"),
            "ClientTransportLease");
        RequireOrdered(
            lease,
            "Connection = connection",
            "LeaseBinding = leaseBinding",
            "LeaseRevision = leaseRevision");
        RequireAbsent(
            lease,
            "LeaseBinding.FromTrustedConnection(Connection)");

        string materializer = Type(
            Source("Multiplayer/Integration/Transport/ProductionSessionFactory.cs"),
            "AuthenticatedClientSessionProjectionMaterializer");
        int constructionStart = materializer.IndexOf(
            "new ClientTransportLease(", StringComparison.Ordinal);
        int constructionEnd = materializer.IndexOf(
            ");", constructionStart, StringComparison.Ordinal);
        if (constructionStart < 0 || constructionEnd < 0)
            throw Failure("Client transport lease construction is missing");
        string construction = materializer.Substring(
            constructionStart, constructionEnd - constructionStart);
        RequireOrdered(
            construction,
            "new ClientTransportLease(",
            "trustedHost.Connection",
            "admission.LeaseBinding");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw Failure("Steam cross-transport source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName)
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
            throw Failure("local connection generation must not be required: " + token);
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
            "Steam cross-transport lease contract violation: " + detail);
}
