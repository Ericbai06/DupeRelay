using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.HeadlessTests;

internal static partial class HostGenesisMinionAdmissionRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS host genesis admits exact saved minions before capture and clients restore the same identities"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL host genesis minion admission: " + error); return 1; }
    }

    internal static void Verify()
    {
        using var resolver = GameAssemblyResolver.Install();
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        string Source(string name) => File.ReadAllText(Path.Combine(root, name));
        var adapter = CSharpSyntaxTree.ParseText(Source("NativeLifecyclePatchAdapter.cs")).GetRoot();
        var targets = CSharpSyntaxTree.ParseText(Source("NativeTargetHandlePort.cs")).GetRoot();
        string Method(SyntaxNode source, string name, Func<MethodDeclarationSyntax, bool>? filter = null)
            => source.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == name && (filter == null || filter(method))).ToString();
        string fixture = Fixture
            .Replace("/* PREPARE */", Method(adapter, "PrepareHostGenesisMinionIdentities"), StringComparison.Ordinal)
            .Replace("/* ADMIT */", Method(adapter, "AdmitHostGenesisMinions"), StringComparison.Ordinal)
            .Replace("/* NATIVE_BIND */", Method(targets, "Bind"), StringComparison.Ordinal)
            .Replace("/* NATIVE_CAPTURE */", Method(targets, "TryCapture", method => method.ParameterList.Parameters[0].Type!.ToString() == "GameObject"), StringComparison.Ordinal)
            .Replace("/* TO_TARGET */", Method(targets, "ToTarget"), StringComparison.Ordinal)
            .Replace("/* OBSERVE_BINDING */", Method(targets, "ObserveBinding"), StringComparison.Ordinal);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Append(typeof(LifecycleRegistry).Assembly.Location)
            .Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("GenesisMinions_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(fixture)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException("production genesis fixture compilation: "
            + string.Join("; ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("GenesisMinionProbe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
        VerifyCompiledCaptureOrder();
        foreach (string file in new[] { "CanonicalLoadedTraitRandom.cs", "CanonicalEmoteTimerRandom.cs",
                     "CanonicalIdleTimerRandom.cs", "CanonicalIdleQueryRandom.cs", "CanonicalSearchTimerOffset.cs",
                     "CanonicalBrainOrder.cs", "CanonicalPathProbeScheduler.cs", "CanonicalFallSpeedKey.cs" })
        {
            var tree = CSharpSyntaxTree.ParseText(Source("Simulation/" + file)).GetRoot();
            Require(!tree.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(identifier => identifier.Identifier.ValueText is "NativeIdentity" or "NetId"),
                "late genesis NetId assignment would change loaded initialization or simulation keys: " + file);
        }
    }

    private static void VerifyCompiledCaptureOrder()
    {
        using var production = AssemblyDefinition.ReadAssembly(typeof(LifecycleRegistry).Assembly.Location);
        var adapter = production.MainModule.GetType("ONI_Together.Multiplayer.GameBridge.Native.NativeWorldLifecycleAdapter");
        var methods = adapter.Methods.Concat(adapter.NestedTypes.SelectMany(type => type.Methods));
        int sites = 0;
        foreach (var method in methods.Where(method => method.HasBody))
        {
            var body = method.Body.Instructions;
            for (int index = 0; index < body.Count; index++)
            {
                if (body[index].Operand is not MethodReference call
                    || call.Name != "PrepareHostGenesisMinionIdentities") continue;
                sites++;
                Require(body.Skip(index + 1).Select(instruction => instruction.Operand).OfType<MethodReference>()
                    .Any(next => next.Name == "OnWorldSpawned"),
                    "genesis identities are assigned after world completion/capture: " + method.FullName);
            }
        }
        Require(sites == 2, "settled world and no-Game fallback must both admit genesis minions before completion");
    }

    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }
}
