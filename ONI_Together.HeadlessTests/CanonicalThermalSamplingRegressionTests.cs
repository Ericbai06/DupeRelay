using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalThermalSamplingRegressionTests
{
    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "Harmony/NativeHarmonyBootstrap.SimEveryTick.cs"))).GetRoot();
        var bootstrap = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "Harmony/NativeHarmonyBootstrap.cs"))).GetRoot();
        foreach (var binding in new[] { ("thermal.render-update", "CanonicalThermalRenderPrefix"),
                     ("thermal.sim-sample", "CanonicalThermalSamplePrefix") })
            if (!bootstrap.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call =>
                    call.Expression.ToString() == "PatchPrefix"
                    && call.ArgumentList.ToString().Contains(binding.Item1, StringComparison.Ordinal)
                    && call.ArgumentList.ToString().Contains(binding.Item2, StringComparison.Ordinal)))
                throw new InvalidOperationException("Thermal sampling hook is not installed: " + binding.Item1);
        string Method(string name) => tree.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name).ToString();
        string fixture = """
            using System;
            using System.Collections.Generic;
            public class Runtime { public Simulation Simulation=new(); }
            public class Simulation { public bool IsExecutingCanonicalTick; }
            public class CanonicalSessionWindow { public static bool IsOpen; }
            public class NativeWorldReloadWindow { public static bool IsOpen; }
            public class CreatureSimTemperatureTransfer {
                public int NativeFrame;
                public List<int> Samples=new();public List<float> Steps=new();
                public void unsafeUpdateAverageKiloWattsExchanged(float dt){Samples.Add(NativeFrame);Steps.Add(dt);}
            }
            public class Probe {
                static Runtime _runtime;
            """ + Method("CanonicalThermalRenderPrefix") + Method("CanonicalThermalSamplePrefix") + """
                static void Check(bool value){if(!value)throw new Exception("thermal cadence failed");}
                static string Sample(int renders) {
                    var owner=new CreatureSimTemperatureTransfer();_runtime=new Runtime();CanonicalSessionWindow.IsOpen=true;
                    for(int frame=1;frame<=20;frame++) {
                        owner.NativeFrame=frame;
                        for(int render=0;render<renders;render++)
                            if(CanonicalThermalRenderPrefix())owner.unsafeUpdateAverageKiloWattsExchanged(0.01f);
                        _runtime.Simulation.IsExecutingCanonicalTick=true;CanonicalThermalSamplePrefix(owner,0.2f);
                        _runtime.Simulation.IsExecutingCanonicalTick=false;CanonicalThermalSamplePrefix(owner,0.2f);
                    }
                    Check(owner.Samples.Count==20 && owner.Steps.TrueForAll(dt=>dt==0.2f));
                    return string.Join(",",owner.Samples);
                }
                public static void Run() {
                    Check(Sample(0)==Sample(30));Check(Sample(1)==string.Join(",",System.Linq.Enumerable.Range(1,20)));
                    CanonicalSessionWindow.IsOpen=false;Check(CanonicalThermalRenderPrefix());
                    NativeWorldReloadWindow.IsOpen=true;Check(!CanonicalThermalRenderPrefix());
                    _runtime=null;CanonicalThermalSamplePrefix(null,0.2f);
                }
            }
            """;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("ThermalCadence_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(fixture)], trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null);
    }
}
