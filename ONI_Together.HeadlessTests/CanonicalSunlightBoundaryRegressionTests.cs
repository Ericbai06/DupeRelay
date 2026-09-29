using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalSunlightBoundaryRegressionTests
{
    private const string TargetId = "game.unsafe-sim-200ms";
    private const string PrefixName = "RefreshCanonicalEnvironmentPrefix";

    internal static void Verify()
    {
        SyntaxNode bootstrap = Read("Harmony/NativeHarmonyBootstrap.cs");
        InvocationExpressionSyntax binding = bootstrap.DescendantNodes()
            .OfType<InvocationExpressionSyntax>().Single(call =>
                call.Expression.ToString() == "PatchPrefix"
                && call.ArgumentList.ToString().Contains(TargetId, StringComparison.Ordinal));
        Require(binding.ArgumentList.ToString().Contains(PrefixName, StringComparison.Ordinal),
            "sunlight refresh is not a prefix on the native frame builder");
        Require(Read("Harmony/NativeHarmonyTargetCatalog.Abi.cs").DescendantNodes()
                .OfType<InvocationExpressionSyntax>().Any(call =>
                    call.ArgumentList.ToString().Contains(TargetId, StringComparison.Ordinal)
                    && call.ArgumentList.ToString().Contains("UnsafeSim200ms", StringComparison.Ordinal)
                    && call.ArgumentList.ToString().Contains("typeof(float)", StringComparison.Ordinal)),
            "native sunlight target does not bind the installed float-delta method");
        MethodDeclarationSyntax prefix = Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs")
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == PrefixName);
        string[] calls = prefix.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(call => call.Expression.ToString()).ToArray();
        Require(calls.SequenceEqual(new[] { "sunlight.UpdateSunlightIntensity" }),
            "the prefix must reuse the game's calculation without extra simulation calls");
        MethodInfo evaluate = CompilePrefix(prefix);
        Require((int)evaluate.Invoke(null, [1, true])! == 1, "canonical tick does not refresh exactly once");
        Require((int)evaluate.Invoke(null, [0, true])! == 0, "ordinary single-player execution is changed");
        Require((int)evaluate.Invoke(null, [-1, false])! == 0, "absent multiplayer runtime is not passed through");
        Require((int)evaluate.Invoke(null, [0, false])! == 0, "inactive session requires an irrelevant sunlight singleton");
        try { evaluate.Invoke(null, [1, false]); }
        catch (TargetInvocationException error) when (error.InnerException is InvalidOperationException) { return; }
        throw new InvalidOperationException("missing canonical sunlight inputs were silently accepted");
    }

    private static MethodInfo CompilePrefix(MethodDeclarationSyntax prefix)
    {
        PropertyDeclarationSyntax lease = Read("NativeSimulationLoopAdapter.cs")
            .DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Single(property => property.Identifier.ValueText == "IsExecutingCanonicalTick");
        string source = "using System; public class Simulation {"
            + "private readonly object _sync=new(); public object _activeLease;" + lease + "}"
            + "public class Runtime { public Simulation Simulation=new(); }"
            + "public class TimeOfDay { public static TimeOfDay Instance; public static int Calls;"
            + "public float UpdateSunlightIntensity(){Calls++;return 1;}}"
            + "public class Probe { private static Runtime _runtime;" + prefix
            + "public static int Evaluate(int state,bool available){TimeOfDay.Calls=0;"
            + "TimeOfDay.Instance=available?new TimeOfDay():null;"
            + "_runtime=state<0?null:new Runtime();"
            + "if(_runtime!=null)_runtime.Simulation._activeLease=state==1?new object():null;"
            + PrefixName + "();return TimeOfDay.Calls;}}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("CanonicalSunlight_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "sunlight boundary extraction failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Evaluate")!;
    }

    private static SyntaxNode Read(string relative)
        => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(), "ONI_Together/Multiplayer/GameBridge/Native", relative))).GetRoot();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
