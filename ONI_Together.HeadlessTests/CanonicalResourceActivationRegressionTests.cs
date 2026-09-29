using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalResourceActivationRegressionTests
{
    internal static void Verify()
    {
        string path = Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        string method = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(item => item.Identifier.ValueText == "CanonicalResourceActivationPostfix").ToString();
        string fixture = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            public class KMonoBehaviour {
                public UnityEngine.GameObject obj;public bool enabled=true,isSpawned;public int starts;
                public bool isActiveAndEnabled=>obj.active && enabled;
                public Action onSpawn;
                public void Spawn(){if(isSpawned)return;isSpawned=true;starts++;onSpawn?.Invoke();}
            }
            public static class Util { public static void SpawnComponent(KMonoBehaviour component)=>component.Spawn(); }
            namespace UnityEngine {
                public class GameObject {
                    public bool active;public int disease;public float mass; public KMonoBehaviour[] components;
                    public T[] GetComponents<T>()=>components.Cast<T>().ToArray();
                }
            }
            public static class Probe {
                public class Simulation {public bool IsExecutingCanonicalTick;}
                public class Runtime {public Simulation Simulation=new();}
                static Runtime _runtime=new();
            """ + method + """
                static List<UnityEngine.GameObject> objects=new(),registered=new();
                static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
                static UnityEngine.GameObject Resource(bool manual=false) {
                    var obj=registered.FirstOrDefault();
                    if(obj==null){
                        obj=new UnityEngine.GameObject();
                        var item=obj;
                        obj.components=new[]{new KMonoBehaviour{obj=obj,onSpawn=()=>{
                            Check(item.disease>0,"Spawn ran before activation completed disease initialization");registered.Add(item);
                        }},new KMonoBehaviour{obj=obj},new KMonoBehaviour{obj=obj,enabled=false}};
                        objects.Add(obj);
                    }
                    obj.mass+=2;
                    if(!manual)Activate(obj);
                    return obj;
                }
                static void Activate(UnityEngine.GameObject obj){obj.active=true;obj.disease++;CanonicalResourceActivationPostfix(obj);}
                static void Render(){foreach(var o in objects.ToArray())foreach(var c in o.components)if(c.isActiveAndEnabled)c.Spawn();}
                static int Run(bool canonical,int renderGap) {
                    objects.Clear();registered.Clear();_runtime.Simulation.IsExecutingCanonicalTick=canonical;
                    for(int i=0;i<8;i++){Resource();for(int r=0;r<renderGap;r++)Render();}
                    Render();
                    Check(registered.Sum(o=>o.mass)==16,"mass changed");
                    Check(objects.All(o=>o.components[0].starts==1 && o.components[1].starts==1
                        && o.components[2].starts==0),"duplicate or disabled component spawn");
                    return objects.Count;
                }
                public static void Run(){
                    Check(Run(false,0)==8 && Run(false,1)==1,"fixture does not reproduce the original frame-dependent merge window");
                    foreach(int gap in new[]{0,1,7})Check(Run(true,gap)==1,"canonical merge still depends on Unity Start cadence");
                    objects.Clear();registered.Clear();var obj=Resource(true);
                    Check(!obj.active && !obj.components[0].isSpawned,"manual activation was bypassed");
                    Activate(obj);Check(obj.components[0].isSpawned && registered.Count==1,"explicit activation did not finish spawning");
                    Activate(obj);Render();Check(obj.components[0].starts==1,"merged active object was spawned twice");
                    _runtime.Simulation.IsExecutingCanonicalTick=false;objects.Clear();registered.Clear();var loading=Resource();
                    Check(!loading.components[0].isSpawned,"noncanonical load spawn was forced");
                    CanonicalResourceActivationPostfix(null);
                }
            }
            """;
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("ResourceActivation_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(fixture)], trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null);
    }
}
