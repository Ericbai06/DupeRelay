using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalStorageTileSelectionRegressionTests
{
    internal static void Verify()
    {
        string root=Path.Combine(ModAssemblyFixture.RepositoryRoot(),"ONI_Together/Multiplayer/GameBridge/Native");
        string libs=ModAssemblyFixture.ResolveGameLibs();
        using var game=AssemblyDefinition.ReadAssembly(Path.Combine(libs,"Assembly-CSharp.dll"));
        var instance=game.MainModule.Types.Single(t=>t.FullName=="StorageTile").NestedTypes.Single(t=>t.Name=="Instance");
        var getter=instance.Methods.Single(m=>m.Name=="GetTreeFilterableCurrentTag");
        Require(getter.HasBody&&!instance.HasGenericParameters&&getter.Body.Instructions.Count(i=>i.Operand is MethodReference m
            &&m.DeclaringType.FullName=="Util"&&m.Name=="GetRandom"&&m.Parameters[0].ParameterType.FullName.StartsWith("System.Collections.Generic.IEnumerable",StringComparison.Ordinal))==1,
            "storage tile no longer selects a filter through the unseeded enumerable overload");
        foreach(string consumer in new[]{"get_IsPendingChange","ApplySettings"})
            Require(instance.Methods.Single(m=>m.Name==consumer).Body.Instructions.Any(i=>i.Operand is MethodReference m&&m.Name==getter.Name),
                "storage selection no longer feeds "+consumer);
        using var first=AssemblyDefinition.ReadAssembly(Path.Combine(libs,"Assembly-CSharp-firstpass.dll"));
        var util=first.MainModule.Types.Single(t=>t.FullName=="Util");
        Require(util.Methods.Single(m=>m.Name=="Shuffle"&&m.Parameters.Count==1&&m.Parameters[0].ParameterType.FullName.StartsWith("System.Collections.Generic.IEnumerable",StringComparison.Ordinal))
            .Body.Instructions.Any(i=>i.Operand is MethodReference m&&m.DeclaringType.FullName=="System.Random"&&m.Name==".ctor"&&m.Parameters.Count==0),
            "the enumerable random source no longer creates an unseeded generator");
        Require(File.ReadAllText(Path.Combine(root,"Harmony/NativeHarmonyTargetCatalog.Abi.cs")).Contains("storage-tile.current-filter",StringComparison.Ordinal)
            &&File.ReadAllText(Path.Combine(root,"Harmony/NativeHarmonyBootstrap.cs")).Contains("CanonicalStorageTileSelection",StringComparison.Ordinal),
            "storage task decisions still depend on process random state and set order");
        string fixture="""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
            public struct Tag {public string Name;public Tag(string name){Name=name;}}
            public class TreeFilterable {public HashSet<Tag> Tags;public HashSet<Tag> GetTags()=>Tags;}
            public class StorageTile {
                public static Tag INVALID_TAG=new Tag("invalid");
                public class Instance {public TreeFilterable treeFilterable=new();}
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {public static class CanonicalSessionWindow {public static bool IsOpen;}}
            public static class Probe {
                static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
                static string Read(params string[] names) {
                    var owner=new StorageTile.Instance();owner.treeFilterable.Tags=names==null?null:new HashSet<Tag>(names.Select(n=>new Tag(n)));
                    Tag result=new Tag("unchanged");bool original=CanonicalStorageTileSelection.Prefix(owner,ref result);
                    Check(!original,"canonical getter fell back to unseeded randomness");return result.Name;
                }
                public static void Run() {
                    CanonicalSessionWindow.IsOpen=true;
                    Check(Read("Iron","Copper","Gold")==Read("Gold","Iron","Copper"),"filter enumeration order chose a different task");
                    for(int i=0;i<100;i++)Check(Read("Iron","Copper","Gold")=="Copper","repeated getter changed the pending-work decision");
                    Check(Read()=="invalid"&&Read(null)=="invalid","empty-filter behaviour changed");
                    Check(Read("Iron")=="Iron","single selected material changed");
                    var owner=new StorageTile.Instance{treeFilterable=new TreeFilterable{Tags=new HashSet<Tag>(new[]{new Tag("Iron"),new Tag("Copper")})}};
                    var before=owner.treeFilterable.Tags.ToArray();Tag result=default;
                    CanonicalStorageTileSelection.Prefix(owner,ref result);
                    Check(before.SequenceEqual(owner.treeFilterable.Tags),"query mutated the filter");
                    CanonicalSessionWindow.IsOpen=false;result=new Tag("unchanged");
                    Check(CanonicalStorageTileSelection.Prefix(owner,ref result)&&result.Name=="unchanged","single-player getter was replaced");
                }
            }
            """;
        var references=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p=>MetadataReference.CreateFromFile(p));
        var compilation=CSharpCompilation.Create("StorageTileChoice_"+Guid.NewGuid(),
            new[]{CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Simulation/CanonicalStorageTileSelection.cs"))),CSharpSyntaxTree.ParseText(fixture)},
            references,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes=new MemoryStream();var result=compilation.Emit(bytes);
        Require(result.Success,string.Join("\n",result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null,null);
    }
    private static void Require(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
}
