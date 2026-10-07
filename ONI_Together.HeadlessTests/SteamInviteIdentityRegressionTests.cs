using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class SteamInviteIdentityRegressionTests
{
    private const ulong ExampleLobbyId = 123;
    private const string HostName = "Ada Host";
    private const string ColonyName = "Deep Haven";

    internal static void Verify(CompilationUnitSyntax root)
    {
        Type invitation = CompileInvitation(root);
        (string? Host, string? Colony)[] cases =
        [
            (HostName, ColonyName), (HostName, ""), ("", ColonyName),
            ("", ""), (null, null), (" ", ColonyName), (HostName, " "),
        ];
        foreach (var example in cases)
            VerifyIdentity(invitation, example.Host, example.Colony);
    }

    private static void VerifyIdentity(Type type, string? host, string? colony)
    {
        object invitation = Activator.CreateInstance(type,
            BindingFlags.Instance | BindingFlags.NonPublic, null,
            [ExampleLobbyId, true, colony, host], null)!;
        VerifyDestination(type, invitation, (host, colony));
        string text = (string)type.GetMethod("DescribeInvitation",
            BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(invitation, null)!;
        Require(!string.IsNullOrWhiteSpace(text), "invitation is blank");
        Require(text.Contains("invited", StringComparison.OrdinalIgnoreCase),
            "invitation no longer explains why the prompt appeared");
        if (!string.IsNullOrWhiteSpace(host))
            Require(text.Contains(host, StringComparison.Ordinal),
                "invitation omits the host identity: " + text);
        if (!string.IsNullOrWhiteSpace(colony))
            Require(text.Contains(colony, StringComparison.Ordinal),
                "invitation omits the colony identity: " + text);
        if (string.IsNullOrWhiteSpace(host) && string.IsNullOrWhiteSpace(colony))
            Require(text.Contains("lobby", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("colony", StringComparison.OrdinalIgnoreCase),
                "an unnamed invitation must still identify its destination kind");
        Require(!text.Contains("  ", StringComparison.Ordinal),
            "missing metadata leaves an empty name in the invitation: " + text);
    }

    private static void VerifyDestination(
        Type type, object invitation, (string? Host, string? Colony) names)
    {
        string destination = (string)type.GetMethod("Describe",
            BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(invitation, null)!;
        if (!string.IsNullOrWhiteSpace(names.Colony))
            Require(destination == names.Colony,
                "the supplied colony must identify the destination");
        else if (!string.IsNullOrWhiteSpace(names.Host))
            Require(destination.Contains(names.Host, StringComparison.Ordinal),
                "the host must identify a lobby without a colony name");
        else
            Require(!string.IsNullOrWhiteSpace(destination),
                "an unnamed lobby must still have a destination description");
    }

    private static Type CompileInvitation(CompilationUnitSyntax root)
    {
        ClassDeclarationSyntax declaration = root.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == "PendingSteamInvite")
            .WithModifiers(SyntaxFactory.TokenList(
                SyntaxFactory.Token(SyntaxKind.PublicKeyword)));
        string source = "using System;\n"
            + "public static class MultiplayerText { public static string Format(string english, string chinese, params object[] args) => string.Format(english,args); }\n"
            + declaration.NormalizeWhitespace();
        string[] trusted = ((string)AppContext.GetData(
            "TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create(
            "SteamInviteIdentity_" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Require(result.Success, "invitation extraction did not compile: "
            + string.Join("; ", result.Diagnostics));
        return Assembly.Load(output.ToArray()).GetType("PendingSteamInvite")!;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
