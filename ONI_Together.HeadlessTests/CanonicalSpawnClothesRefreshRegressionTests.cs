using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalSpawnClothesRefreshRegressionTests
{
    internal static void Verify()
    {
        string source = File.ReadAllText(Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalSpawnClothesRefresh.cs"));
        source += """
            public class Component {
                public System.Collections.Generic.Dictionary<System.Type,object> parts = new();
                public T GetComponent<T>() where T:class => parts.TryGetValue(typeof(T),out var p)?p as T:null;
            }
            public class MinionIdentity:Component {}
            public class KPrefabID:Component {
                public int InstanceID; public bool conflicted; public bool pendingDestruction;
                public string PrefabTag="Minion";
                public override bool Equals(object other)=>other is KPrefabID p && p.PrefabTag==PrefabTag;
                public override int GetHashCode()=>PrefabTag.GetHashCode();
            }
            public class KPrefabIDTracker {
                static KPrefabIDTracker instance=new(); public static KPrefabIDTracker Get()=>instance;
                public System.Collections.Generic.Dictionary<int,KPrefabID> entries=new();
                public KPrefabID GetInstance(int id)=>entries.TryGetValue(id,out var p)?p:null;
            }
            public class CreatureSimTemperatureTransfer:Component {
                public int id; public static System.Collections.Generic.List<int> calls=new();
                public void RefreshRegistration()=>calls.Add(id);
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
                public static class Probe {
                    static CreatureSimTemperatureTransfer Make(int id,bool loaded) {
                        var m=new MinionIdentity(); var k=new KPrefabID{InstanceID=id};
                        KPrefabIDTracker.Get().entries[id]=k;
                        var t=new CreatureSimTemperatureTransfer{id=id};
                        k.parts[typeof(MinionIdentity)]=m;
                        m.parts[typeof(KPrefabID)]=k;
                        t.parts[typeof(MinionIdentity)]=m;
                        if(loaded) LoadedPrefabIdentity.ObserveDeserialized(k);
                        return t;
                    }
                    static void Check(bool ok) { if(!ok) throw new System.Exception("spawn clothing fixture failed"); }
                    static string Calls()=>string.Join(",",CreatureSimTemperatureTransfer.calls);
                    public static void Run() {
                        var a=Make(9,true);var b=Make(2,true);var dynamic=Make(5,false);
                        CanonicalSpawnClothesRefresh.Refresh(a);
                        Check(Calls()=="9"); // Outside pump retains original semantics.
                        CreatureSimTemperatureTransfer.calls.Clear();
                        CanonicalSpawnClothesRefresh.BeginPump();
                        try {
                            CanonicalSpawnClothesRefresh.Refresh(a);
                            CanonicalSpawnClothesRefresh.Refresh(dynamic);
                            CanonicalSpawnClothesRefresh.Refresh(b);
                            Check(Calls()=="5");
                            CanonicalSpawnClothesRefresh.Flush();
                            Check(Calls()=="5,2,9");
                        } finally { CanonicalSpawnClothesRefresh.EndPump(); }
                        CreatureSimTemperatureTransfer.calls.Clear();
                        CanonicalSpawnClothesRefresh.BeginPump();
                        bool failed=false;
                        try {
                            CanonicalSpawnClothesRefresh.Refresh(a);
                            CanonicalSpawnClothesRefresh.Refresh(b);
                            b.GetComponent<MinionIdentity>().GetComponent<KPrefabID>().InstanceID=8;
                            CanonicalSpawnClothesRefresh.Flush();
                        } catch(System.InvalidOperationException) { failed=true; }
                        finally { CanonicalSpawnClothesRefresh.EndPump(); }
                        Check(failed && Calls()==""); // Validate entire batch before any mutation.
                        CanonicalSpawnClothesRefresh.BeginPump();
                        try { CanonicalSpawnClothesRefresh.Flush();Check(Calls()==""); }
                        finally { CanonicalSpawnClothesRefresh.EndPump(); }
                        // A later deserialized object can overwrite the tracker
                        // while the old object retains its original integer ID.
                        KPrefabIDTracker.Get().entries[9]=new KPrefabID {InstanceID=9};
                        CanonicalSpawnClothesRefresh.BeginPump();
                        failed=false;
                        try { CanonicalSpawnClothesRefresh.Refresh(a); }
                        catch(System.InvalidOperationException) { failed=true; }
                        finally { CanonicalSpawnClothesRefresh.EndPump(); }
                        Check(failed && Calls()=="");
                        CanonicalSpawnClothesRefresh.ResetWorld();
                        LoadedPrefabIdentity.ResetWorld();
                        CanonicalSpawnClothesRefresh.BeginPump();
                        try { CanonicalSpawnClothesRefresh.Refresh(a);Check(Calls()=="9"); }
                        finally { CanonicalSpawnClothesRefresh.EndPump(); }
                    }
                }
            }
            """;
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("SpawnClothes_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(File.ReadAllText(
                Path.Combine(ModAssemblyFixture.RepositoryRoot(),
                    "ONI_Together/Multiplayer/GameBridge/Native/Simulation/LoadedPrefabIdentity.cs")))],
            trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("ONI_Together.Multiplayer.GameBridge.Native.Simulation.Probe")!
            .GetMethod("Run")!.Invoke(null, null);
    }
}
