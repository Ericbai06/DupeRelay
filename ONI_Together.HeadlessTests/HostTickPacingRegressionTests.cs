using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static partial class HostTickPacingRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS host tick pacing preserves frame remainder and bounds catch-up");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL host tick pacing: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/Host/Simulation");
        ClassDeclarationSyntax loop = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "TickAuthority.cs")))
            .GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == "HostSimulationLoop");
        string Method(string name) => loop.Members.OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name).ToString();
        string Field(string name) => loop.Members.OfType<FieldDeclarationSyntax>()
            .Single(field => field.Declaration.Variables.Any(value => value.Identifier.ValueText == name)).ToString();
        string BootstrapMethod(string file, string name) => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(
                ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/Integration/Bootstrap", file)))
            .GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name && method.Body != null).ToString();
        string fixture = Fixture.Replace("/* BEGIN */", Method("Begin"), StringComparison.Ordinal)
            .Replace("/* PEER_PACING */", Method("PaceForSlowestPeer"), StringComparison.Ordinal)
            .Replace("/* SESSION_LIFECYCLE */", string.Join("\n", new[] { "ResetSession", "SuspendPacing", "Complete",
                "ConsumeStale", "RequireActive", "ClearActive" }.Select(Method)), StringComparison.Ordinal)
            .Replace("/* PACING_FIELD */", Field("_pacing"), StringComparison.Ordinal)
            .Replace("/* CONSTANTS */", string.Join("\n", new[] { "FallbackTickIntervalMs",
                "TicksBehindPerDoubling", "MaximumPeerSlowdownFactor" }.Select(Field)), StringComparison.Ordinal)
            .Replace("/* CONSTRUCTOR */", loop.Members.OfType<ConstructorDeclarationSyntax>().Single().ToString(),
                StringComparison.Ordinal);
        string reloadFixture = ReloadFixture.Replace("/* ROOT_JOIN_POINT */", BootstrapMethod(
                "MultiplayerPersistentRoot.cs", "TryTakeHostJoinPoint"), StringComparison.Ordinal)
            .Replace("/* FORWARD_SUSPEND */", BootstrapMethod(
                "PersistentSimulationLoop.cs", "SuspendHostPacing"), StringComparison.Ordinal);
        var compilation = CSharpCompilation.Create("HostPacing_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "HostTickPacer.cs"))),
                CSharpSyntaxTree.ParseText(fixture), CSharpSyntaxTree.ParseText(reloadFixture) },
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        try
        {
            Assembly.Load(bytes.ToArray()).GetType("HostPacingProbe")!.GetMethod("Run")!.Invoke(null, null);
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            throw new InvalidOperationException(error.InnerException.Message, error.InnerException);
        }
    }
}
