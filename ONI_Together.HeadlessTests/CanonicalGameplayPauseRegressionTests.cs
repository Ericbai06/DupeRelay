using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static partial class CanonicalGameplayPauseRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS canonical gameplay pause preserves commands, completion and snapshots");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL canonical gameplay pause: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer");
        string Read(string path) => File.ReadAllText(Path.Combine(root, path));
        SyntaxNode Parse(string path) => CSharpSyntaxTree.ParseText(Read(path)).GetRoot();
        string Method(string path, string name) => Parse(path).DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name
                && (m.Body != null || m.ExpressionBody != null)).ToString();
        string Class(string path, string name) => Parse(path).DescendantNodes()
            .OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == name).ToString();
        const string tick = "GameBridge/Native/Harmony/NativeHarmonyBootstrap.SimEveryTick.cs";
        const string bootstrap = "GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs";
        const string state = "GameBridge/Native/Simulation/NativeCanonicalSimulationStatePort.cs";
        string apply = Parse("GameBridge/Native/World/NativeWorldStateCommandPorts.cs")
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m =>
                m.Identifier.ValueText == "Apply" && m.ParameterList.Parameters.Count == 1
                && m.ParameterList.Parameters[0].Type!.ToString() == "GameplaySpeedCommit").ToString();
        string patchMethods = Method(tick, "SimEveryTickPrefix")
            + Method(bootstrap, "SimEveryTickPostfix")
            + Method(bootstrap, "InvokeOriginalSimEveryTick");
        string stateMethods = string.Join("\n", new[] { "Capture", "Restore", "Clear", "AbandonArmedPlanForWorldLoad",
            "CaptureNativeSimulationState", "RestoreNativeSimulationState",
            "DecodeNativeSimulationState", "CaptureSimStepState" }.Select(name => Method(state, name)));
        string constants = string.Join("\n", Parse(state).DescendantNodes()
            .OfType<FieldDeclarationSyntax>().Where(field => field.Declaration.Variables.Any(v =>
                v.Identifier.ValueText is "SnapshotSchemaVersion" or "StateHashSchemaVersion")));

        string fixture = Fixture.Replace("/* PATCH_METHODS */", patchMethods, StringComparison.Ordinal)
            .Replace("/* SPEED_APPLY */", apply, StringComparison.Ordinal)
            .Replace("/* STATE_METHODS */", stateMethods, StringComparison.Ordinal)
            .Replace("/* STATE_CONSTANTS */", constants, StringComparison.Ordinal)
            .Replace("/* STATE_CLASS */", Class("GameBridge/Simulation/SimulationTickBridge.cs",
                "CanonicalNativeSimulationState"), StringComparison.Ordinal)
            .Replace("/* PLAN_CLASS */", Class("Common/Protocol/AuthorityValues.cs",
                "CanonicalNativeStepPlan"), StringComparison.Ordinal)
            .Replace("/* SNAPSHOT_CLASS */", Class("Common/Persistence/CanonicalSnapshot.cs",
                "NativeSimulationState"), StringComparison.Ordinal)
            .Replace("/* LAYOUT_CODEC */", Class("GameBridge/Native/Simulation/NativeLayoutManifest.cs",
                "NativeLayoutSnapshotCodec"), StringComparison.Ordinal)
            .Replace("/* REQUIRE_CLIENT_LAYOUT */", Method("GameBridge/Native/Simulation/NativeLayoutTransition.cs",
                "RequireClientLayout"), StringComparison.Ordinal)
            .Replace("/* GENERATION_STRUCT */", Parse("Common/Session/AuthorityIdentity.cs").DescendantNodes()
                .OfType<StructDeclarationSyntax>().Single(s => s.Identifier.ValueText == "CanonicalEpochGeneration")
                .ToString(), StringComparison.Ordinal);
        CompileAndRun(fixture, Read("GameBridge/Native/Simulation/CanonicalGameplayPause.cs"));
    }

    private static void CompileAndRun(params string[] sources)
    {
        var compilation = CSharpCompilation.Create("GameplayPause_" + Guid.NewGuid(),
            sources.Select(source => CSharpSyntaxTree.ParseText(source)),
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success)
            throw new InvalidOperationException("pause production-method fixture failed to compile: "
                + string.Join("; ", result.Diagnostics));
        try
        {
            Assembly.Load(bytes.ToArray()).GetType("PauseProbe")!.GetMethod("Run")!.Invoke(null, null);
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            throw new InvalidOperationException("canonical gameplay pause regression: "
                + error.InnerException.Message, error.InnerException);
        }
    }
}
