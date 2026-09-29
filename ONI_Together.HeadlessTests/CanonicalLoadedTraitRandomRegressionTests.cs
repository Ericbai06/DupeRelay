using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalLoadedTraitRandomRegressionTests
{
    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        string catalog = File.ReadAllText(Path.Combine(root, "Harmony/NativeHarmonyTargetCatalog.Abi.cs"));
        string bootstrap = File.ReadAllText(Path.Combine(root, "Harmony/NativeHarmonyBootstrap.cs"));
        foreach (string name in new[] { "Flatulence", "Stinky", "Narcolepsy" })
        {
            var type = game.MainModule.Types.Single(t => t.FullName == name);
            var spawn = type.Methods.Single(m => m.Name == "OnSpawn");
            Require(spawn.HasBody && !spawn.HasGenericParameters && !type.HasGenericParameters
                    && spawn.Body.Instructions.Count(i => i.Operand is MethodReference m && m.Name == "StartSM") == 1,
                name + " no longer starts its behaviour from the audited spawn method");
            var interval = type.NestedTypes.Single(t => t.Name == "States").Methods.Single(m => m.Name == "GetNewInterval");
            Require(interval.Body.Instructions.Count(i => i.Operand is MethodReference m
                    && m.DeclaringType.FullName == "Util" && m.Name == "GaussianRandom") == 1,
                name + " initial interval no longer reads the utility random stream");
            string id = "trait." + name.ToLowerInvariant() + "-spawn";
            Require(catalog.Contains(id, StringComparison.Ordinal) && bootstrap.Contains(id, StringComparison.Ordinal),
                "loaded trait initialization has no deterministic random scope: " + name);
        }
        string fixture = """
            using System;
            using System.Linq;
            using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
            public class KRandom { public Random Raw; public KRandom(int seed){Raw=new Random(seed);} }
            public static class Util { public static KRandom random; }
            public class KPrefabID { public int Id; public bool Loaded=true, Invalid; }
            public class KMonoBehaviour {
                public KPrefabID Prefab;
                public T GetComponent<T>() where T:class => Prefab as T;
            }
            public class Flatulence:KMonoBehaviour {}
            public class Stinky:KMonoBehaviour {}
            public class Narcolepsy:KMonoBehaviour {}
            namespace UnityEngine {
                public static class Random {
                    public struct State { public int Value; }
                    public static State state;
                    public static void InitState(int seed) { state=new State{Value=seed}; }
                    public static int Draw() { unchecked {state=new State{Value=state.Value*1664525+1013904223};} return state.Value; }
                }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
                public static class CanonicalSessionWindow { public static bool IsOpen; }
                public static class CanonicalUtilityRandom { public static bool IsActive; }
                public static class LoadedPrefabIdentity {
                    public static bool TryGetSavedId(KPrefabID p,out int id){id=p?.Id??-1;return p!=null&&p.Loaded;}
                    public static void Validate(KPrefabID p,int id){if(p.Invalid)throw new InvalidOperationException("bad identity");}
                }
            }
            public static class Probe {
                static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
                static string Spawn(KMonoBehaviour owner) {
                    CanonicalLoadedTraitRandom.Prefix(owner,out var scope);
                    try {return string.Join(",",Enumerable.Range(0,8).Select(_=>Util.random.Raw.Next()+":"+UnityEngine.Random.Draw()));}
                    finally {CanonicalLoadedTraitRandom.Finalizer(scope);}
                }
                public static void Run() {
                    CanonicalSessionWindow.IsOpen=true;
                    var a=new Flatulence{Prefab=new KPrefabID{Id=12}};
                    var b=new Narcolepsy{Prefab=new KPrefabID{Id=37}};
                    var outside=new KRandom(72);Util.random=outside;
                    UnityEngine.Random.InitState(22);
                    string firstA=Spawn(a),firstB=Spawn(b);
                    Check(ReferenceEquals(outside,Util.random)&&UnityEngine.Random.state.Value==22,"spawn retained a borrowed stream");
                    Util.random=new KRandom(992);UnityEngine.Random.InitState(5000);
                    Check(firstB==Spawn(b)&&firstA==Spawn(a),"spawn order or local RNG changed loaded trait deadlines");
                    Check(firstA!=Spawn(new Stinky{Prefab=a.Prefab}),"two traits share the same seeded sequence");
                    Check(firstA!=Spawn(new Flatulence{Prefab=new KPrefabID{Id=13}}),"different saved entities share the same sequence");
                    outside=Util.random;
                    CanonicalLoadedTraitRandom.Prefix(a,out var outer);
                    var parent=Util.random;int parentUnity=UnityEngine.Random.state.Value;
                    Spawn(b);
                    Check(ReferenceEquals(parent,Util.random)&&UnityEngine.Random.state.Value==parentUnity,"nested spawn lost the parent stream");
                    CanonicalLoadedTraitRandom.Finalizer(outer);
                    CanonicalLoadedTraitRandom.Finalizer(outer);
                    Check(ReferenceEquals(outside,Util.random),"double finalizer restored an obsolete nested stream");
                    foreach(int mode in new[]{0,1,2}) {
                        CanonicalSessionWindow.IsOpen=mode!=0;CanonicalUtilityRandom.IsActive=mode==1;
                        a.Prefab.Loaded=mode!=2;
                        CanonicalLoadedTraitRandom.Prefix(a,out var scope);
                        Check(scope==null&&ReferenceEquals(outside,Util.random),"single player, active tick, or unsaved spawn was reseeded");
                    }
                    CanonicalSessionWindow.IsOpen=true;CanonicalUtilityRandom.IsActive=false;a.Prefab.Loaded=true;
                    try { CanonicalLoadedTraitRandom.Prefix(a,out var scope);try{throw new ApplicationException();}finally{CanonicalLoadedTraitRandom.Finalizer(scope);} }
                    catch(ApplicationException){}
                    Check(ReferenceEquals(outside,Util.random),"spawn exception leaked the trait stream");
                    a.Prefab.Invalid=true;bool refused=false;
                    try {CanonicalLoadedTraitRandom.Prefix(a,out _);}catch(InvalidOperationException){refused=true;}
                    Check(refused&&ReferenceEquals(outside,Util.random),"invalid saved identity was used for a seed");
                }
            }
            """;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("LoadedTraits_"+Guid.NewGuid(),
            new[]{CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Simulation/CanonicalLoadedTraitRandom.cs"))),CSharpSyntaxTree.ParseText(fixture)},
            trusted.Select(p=>MetadataReference.CreateFromFile(p)),new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream=new MemoryStream();var result=compilation.Emit(stream);
        Require(result.Success,string.Join("\n",result.Diagnostics));
        Assembly.Load(stream.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null,null);
    }
    private static void Require(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
}
