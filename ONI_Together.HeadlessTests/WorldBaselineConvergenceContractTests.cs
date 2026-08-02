using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class WorldBaselineConvergenceContractTests
{
    internal static void WorldDataStartUsesCanonicalProviderWithoutCapture()
    {
        string root = FindRepositoryRoot();
        string source = File.ReadAllText(Path.Combine(
            root,
            "ONI_Together/Networking/Packets/World/WorldDataRequestPacket.cs"));
        SyntaxNode tree = CSharpSyntaxTree.ParseText(source).GetRoot();
        MethodDeclarationSyntax start = tree.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .SingleOrDefault(method => method.Identifier.ValueText
                == "TryStartWorldData")
            ?? throw new InvalidOperationException(
                "TryStartWorldData method was not found");
        bool providerCall = start.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Any(call => call.Expression is IdentifierNameSyntax identifier
                && identifier.Identifier.ValueText
                    == "TryGetCanonicalWorldSeal");
        bool directCapture = start.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Any(call => call.Expression is IdentifierNameSyntax identifier
                && identifier.Identifier.ValueText == "CaptureBaseline");
        if (!providerCall || directCapture)
            throw new InvalidOperationException(
                "WorldData start must use the canonical provider without capture");
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(
                    directory.FullName,
                    "ONI_Together/Networking/Packets/World/WorldDataRequestPacket.cs")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }
}
