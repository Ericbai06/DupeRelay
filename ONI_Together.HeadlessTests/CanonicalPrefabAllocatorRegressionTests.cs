using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalPrefabAllocatorRegressionTests
{
    internal static void Verify()
    {
        string root=Path.Combine(ModAssemblyFixture.RepositoryRoot(),"ONI_Together/Multiplayer/GameBridge/Native");
        using var game=AssemblyDefinition.ReadAssembly(Path.Combine(ModAssemblyFixture.ResolveGameLibs(),"Assembly-CSharp.dll"));
        TypeDefinition gameType=game.MainModule.Types.Single(t=>t.FullName=="Game");
        MethodDefinition settings=gameType.Methods.Single(m=>m.Name=="LoadSettings");
        Require(settings.Body.Instructions.Count(i=>i.Operand is MethodReference m && m.DeclaringType.FullName=="KPlayerPrefs" && m.Name=="SetInt")==1,
            "game settings no longer store the saved allocator in preferences exactly once");
        Require(!settings.Body.Instructions.Any(i=>i.Operand is MethodReference m && m.DeclaringType.FullName=="KPrefabID" && m.Name=="set_NextUniqueID"),
            "game now restores its live allocator; reassess this patch");
        MethodDefinition prefabInit=gameType.Methods.Single(m=>m.Name=="OnPrefabInit");
        Require(prefabInit.Body.Instructions.Any(i=>i.Operand is MethodReference m && m.DeclaringType.FullName=="KPrefabID" && m.Name=="set_NextUniqueID"),
            "the old allocator setup path changed");
        var load=game.MainModule.Types.Single(t=>t.FullName=="SaveLoader").Methods
            .Single(m=>m.HasBody && m.Body.Instructions.Any(i=>i.Operand is MethodReference called && called.DeclaringType.FullName=="Game" && called.Name=="LoadSettings"));
        var calls=load.Body.Instructions.Where(i=>i.Operand is MethodReference).Select(i=>(MethodReference)i.Operand).ToList();
        Require(calls.FindIndex(m=>m.DeclaringType.FullName=="Game" && m.Name=="LoadSettings")
                <calls.FindIndex(m=>m.Name=="PostLoadPrefabs"),"saved allocator is read after prefab construction");
        string catalog=File.ReadAllText(Path.Combine(root,"Harmony/NativeHarmonyTargetCatalog.Abi.cs"));
        string bootstrap=File.ReadAllText(Path.Combine(root,"Harmony/NativeHarmonyBootstrap.cs"));
        Require(catalog.Contains("game.load-settings",StringComparison.Ordinal)&&bootstrap.Contains("CanonicalPrefabAllocator",StringComparison.Ordinal),
            "loading a save leaves the allocator on the previous local value");
        string fixture="""
            using System;
            using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
            public static class KPrefabID {public static int NextUniqueID;public static int GetUniqueID()=>NextUniqueID++;}
            public static class Game {public static string NextUniqueIDKey="NextUniqueID";}
            public static class KPlayerPrefs {public static int Saved;public static int GetInt(string key,int fallback){if(key!="NextUniqueID")throw new Exception("wrong key");return Saved;}}
            namespace ONI_Together.Diagnostics {public static class ProductionLog {public static void Log(string text){}}}
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {public static class CanonicalSessionWindow {public static bool IsOpen;}}
            public static class Probe {
                static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
                public static void Run() {
                    CanonicalSessionWindow.IsOpen=true;
                    foreach(int previous in new[]{1,1000,987654}) {
                        KPrefabID.NextUniqueID=previous;KPlayerPrefs.Saved=234;
                        CanonicalPrefabAllocator.AfterLoadSettings();
                        Check(KPrefabID.GetUniqueID()==234&&KPrefabID.GetUniqueID()==235,"local allocator history reached new objects");
                        Check(KPlayerPrefs.Saved==234,"patch rewrote saved preferences");
                    }
                    KPlayerPrefs.Saved=400;CanonicalPrefabAllocator.AfterLoadSettings();
                    Check(KPrefabID.GetUniqueID()==400,"second world reused the first world's allocator");
                    CanonicalSessionWindow.IsOpen=false;KPrefabID.NextUniqueID=900;
                    CanonicalPrefabAllocator.AfterLoadSettings();Check(KPrefabID.NextUniqueID==900,"single-player allocator changed");
                    CanonicalSessionWindow.IsOpen=true;KPlayerPrefs.Saved=-1;bool refused=false;
                    try {CanonicalPrefabAllocator.AfterLoadSettings();}catch(InvalidOperationException){refused=true;}
                    Check(refused&&KPrefabID.NextUniqueID==900,"invalid saved frontier was installed");
                }
            }
            """;
        var paths=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation=CSharpCompilation.Create("PrefabAllocator_"+Guid.NewGuid(),
            new[]{CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Simulation/CanonicalPrefabAllocator.cs"))),CSharpSyntaxTree.ParseText(fixture)},
            paths.Select(p=>MetadataReference.CreateFromFile(p)),new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream=new MemoryStream();var result=compilation.Emit(stream);
        Require(result.Success,string.Join("\n",result.Diagnostics));
        Assembly.Load(stream.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null,null);
    }
    private static void Require(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
}
