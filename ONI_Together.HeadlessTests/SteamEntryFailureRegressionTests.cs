using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Steamworks;

namespace ONI_Together.HeadlessTests;

internal static class SteamEntryFailureRegressionTests
{
    internal static void Verify()
    {
        string path = Path.Combine(Directory.GetCurrentDirectory(), "ONI_Together",
            "Networking/Transport/Steamworks/SteamLobby.cs");
        SyntaxNode root = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
        MethodInfo describe = CompileDescription(root);
        var cases = new Dictionary<EChatRoomEnterResponse, string[]>
        {
            [EChatRoomEnterResponse.k_EChatRoomEnterResponseFull] = ["full"],
            [EChatRoomEnterResponse.k_EChatRoomEnterResponseDoesntExist] = ["exist", "closed"],
            [EChatRoomEnterResponse.k_EChatRoomEnterResponseNotAllowed] = ["allow", "permission", "invitation", "access"],
            [EChatRoomEnterResponse.k_EChatRoomEnterResponseRatelimitExceeded] = ["rate", "often", "frequent", "wait"],
        };
        var descriptions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var example in cases)
        {
            string text = (string)describe.Invoke(null, [false, example.Key])!;
            Require(example.Value.Any(word => text.Contains(word,
                StringComparison.OrdinalIgnoreCase)), "Steam failure loses its cause: " + text);
            Require(descriptions.Add(text), "distinct Steam failures collapse to one message");
        }
        string io = (string)describe.Invoke(null,
            [true, EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess])!;
        Require(!string.IsNullOrWhiteSpace(io) && descriptions.Add(io),
            "I/O failure must remain distinct even with a success-valued response");
        VerifyCallback(root);
    }

    private static void VerifyCallback(SyntaxNode root)
    {
        MethodDeclarationSyntax callback = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "OnLobbyEntered");
        InvocationExpressionSyntax describe = callback.DescendantNodes()
            .OfType<InvocationExpressionSyntax>().Single(call =>
                call.Expression.ToString() == "DescribeEntryFailure");
        Require(describe.ArgumentList.Arguments[0].ToString() == "ioFailure",
            "Steam callback must retain its actual I/O failure flag");
        string responseArgument = describe.ArgumentList.Arguments[1].ToString();
        ExpressionSyntax responseSource = callback.DescendantNodes()
            .OfType<VariableDeclaratorSyntax>().FirstOrDefault(variable =>
                variable.Identifier.ValueText == responseArgument)?.Initializer?.Value
            ?? describe.ArgumentList.Arguments[1].Expression;
        Require(responseSource.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>()
                .Any(member => member.Name.Identifier.ValueText == "m_EChatRoomEnterResponse"),
            "Steam callback must inspect its actual response code");
        Require(!callback.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Any(literal => literal.Token.ValueText == "Steam lobby entry was rejected."),
            "Steam callback still returns the old undifferentiated rejection");
    }

    private static MethodInfo CompileDescription(SyntaxNode root)
    {
        MethodDeclarationSyntax method = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == "DescribeEntryFailure");
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var references = trusted.Append(typeof(EChatRoomEnterResponse).Assembly.Location)
            .Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("SteamFailure_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText("using System; using Steamworks; public static "
                + "class Probe {" + method + "}")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Require(result.Success, "Steam failure description extraction failed: "
            + string.Join("; ", result.Diagnostics));
        return Assembly.Load(output.ToArray()).GetType("Probe")!
            .GetMethod("DescribeEntryFailure", BindingFlags.Static | BindingFlags.NonPublic)!;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
