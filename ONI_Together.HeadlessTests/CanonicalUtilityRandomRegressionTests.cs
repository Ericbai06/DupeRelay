using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalUtilityRandomRegressionTests
{
    internal static void Verify()
    {
        string gameLibs = ModAssemblyFixture.ResolveGameLibs();
        using var context = new GameRandomContext(gameLibs);
        Assembly firstPass = context.LoadFromAssemblyPath(Path.Combine(gameLibs, "Assembly-CSharp-firstpass.dll"));
        Type random = firstPass.GetType("KRandom", true)!;
        MethodInfo next = random.GetMethod("Next", new[] { typeof(int) })!;
        MethodInfo shuffle = firstPass.GetType("WorldGenUtil", true)!.GetMethod("ShuffleSeeded")!.MakeGenericMethod(typeof(int));
        object New(int seed) => Activator.CreateInstance(random, seed)!;
        int Next(object rng, int max) => (int)next.Invoke(rng, new object[] { max })!;
        int[] Shuffle(object rng)
        {
            var cells = new List<int> { 123, 124, 125, 126 };
            shuffle.Invoke(null, new object[] { cells, rng });
            return cells.ToArray();
        }
        object a = New(11), b = New(77);
        int[][] ordersA = Enumerable.Range(0, 10).Select(_ => Shuffle(a)).ToArray();
        int[][] ordersB = Enumerable.Range(0, 10).Select(_ => Shuffle(b)).ToArray();
        Require(!ordersA.SelectMany(x => x).SequenceEqual(ordersB.SelectMany(x => x)),
            "actual KRandom/ShuffleSeeded did not reproduce unequal cell ordering");
        VerifyInstalledUtilityRandomPath(gameLibs);
        Console.WriteLine("INFO actual game KRandom and ShuffleSeeded reproduce different cell orders for different local seeds");

        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        string bootstrap = File.ReadAllText(Path.Combine(root, "Harmony/NativeHarmonyBootstrap.SimEveryTick.cs"));
        var seed = CSharpSyntaxTree.ParseText(bootstrap).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == "SeedCanonicalRandom");
        Require(seed.ToString().Contains("CanonicalUtilityRandom.Seed", StringComparison.Ordinal),
            "canonical sub-steps seed Unity but leave Util.random on the local stream");
        var finalize = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "Harmony/NativeHarmonyBootstrap.cs")))
            .GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "SimEveryTickFinalizer");
        Require(finalize.Body!.Statements[0].ToString().Contains("CanonicalUtilityRandom.Release", StringComparison.Ordinal),
            "utility random is not released on every finalizer route, including cleared patch state");

        string fixture = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
            public class KRandom {
                public static Func<int,object> Factory;
                public static Func<object,int,int> NextCall;
                public static Func<object,int[]> ShuffleCall;
                public object Raw;
                public KRandom(int seed) { Raw=Factory(seed); }
                public int Next(int max) => NextCall(Raw,max);
            }
            public static class Util { public static KRandom random; }
            public static class Probe {
                static void Check(bool ok,string why) { if(!ok)throw new Exception(why); }
                static string Session(int localSeed,int extraLocalDraws) {
                    var original=new KRandom(localSeed);var expected=new KRandom(localSeed);
                    for(int i=0;i<extraLocalDraws;i++) {original.Next(1000);expected.Next(1000);}
                    Util.random=original;
                    var orders=new List<int>();
                    for(int tick=0;tick<20;tick++) {
                        for(int sub=0;sub<4;sub++) {
                            CanonicalUtilityRandom.Seed(tick*100+sub);
                            orders.AddRange(KRandom.ShuffleCall(Util.random.Raw));
                        }
                        CanonicalUtilityRandom.Release();
                        CanonicalUtilityRandom.Release();
                        Check(ReferenceEquals(original,Util.random),"release replaced the outside stream");
                        Check(original.Next(1000)==expected.Next(1000),"canonical draws consumed the outside stream");
                    }
                    return string.Join(",",orders);
                }
                public static void Run() {
                    Check(Session(11,0)==Session(77,500),"local seed or presentation draws changed a canonical shuffle");
                    var outside=Util.random;
                    try { CanonicalUtilityRandom.Seed(30); throw new ApplicationException(); }
                    catch(ApplicationException) { CanonicalUtilityRandom.Release(); }
                    Check(ReferenceEquals(outside,Util.random),"exception leaked the canonical stream");
                }
            }
            """;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("UtilityRandom_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "Simulation/CanonicalUtilityRandom.cs"))), CSharpSyntaxTree.ParseText(fixture) },
            trusted.Select(p => MetadataReference.CreateFromFile(p)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var emitted = compilation.Emit(bytes);
        Require(emitted.Success, string.Join("\n", emitted.Diagnostics));
        Assembly probe = Assembly.Load(bytes.ToArray());
        Type bridge = probe.GetType("KRandom")!;
        bridge.GetField("Factory")!.SetValue(null, (Func<int, object>)New);
        bridge.GetField("NextCall")!.SetValue(null, (Func<object, int, int>)Next);
        bridge.GetField("ShuffleCall")!.SetValue(null, (Func<object, int[]>)Shuffle);
        probe.GetType("Probe")!.GetMethod("Run")!.Invoke(null, null);
    }

    private static void VerifyInstalledUtilityRandomPath(string gameLibs)
    {
        using var firstPass = AssemblyDefinition.ReadAssembly(Path.Combine(gameLibs, "Assembly-CSharp-firstpass.dll"));
        TypeDefinition util = firstPass.MainModule.Types.Single(t => t.FullName == "Util");
        Require(util.Fields.Any(f => f.Name == "random" && f.IsStatic && !f.IsInitOnly && f.FieldType.FullName == "KRandom"),
            "the audited utility random field changed");
        var listShuffle = util.Methods.Single(m => m.Name == "Shuffle" && m.Parameters.Count == 1
            && m.Parameters[0].ParameterType.FullName.StartsWith("System.Collections.Generic.IList", StringComparison.Ordinal));
        Require(listShuffle.Body.Instructions.Any(i => i.Operand is FieldReference f && f.Name == "random")
                && listShuffle.Body.Instructions.Any(i => i.Operand is MethodReference m && m.Name == "ShuffleSeeded"),
            "IList Shuffle no longer uses the utility stream");
        TypeDefinition krandom = firstPass.MainModule.Types.Single(t => t.FullName == "KRandom");
        Require(krandom.Methods.Single(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 0).Body.Instructions
            .Any(i => i.Operand is MethodReference m && m.DeclaringType.FullName == "System.Environment" && m.Name == "get_TickCount"),
            "the original unseeded RNG no longer uses process uptime");
    }

    private static void Require(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }

    private sealed class GameRandomContext(string directory) : AssemblyLoadContext(isCollectible: true), IDisposable
    {
        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name?.StartsWith("System", StringComparison.Ordinal) == true || name.Name == "mscorlib") return null;
            string path = Path.Combine(directory, name.Name + ".dll");
            return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
        }
        public void Dispose() => Unload();
    }
}
