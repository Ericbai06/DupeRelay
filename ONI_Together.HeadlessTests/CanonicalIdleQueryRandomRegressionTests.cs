using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalIdleQueryRandomRegressionTests
{
    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation");
        string fixture = """
            using System;
            using System.Collections.Generic;
            public class KPrefabID {
                public int InstanceID; public bool conflicted,pendingDestruction;
                public string PrefabTag="PuftAlpha";
                public override bool Equals(object other)=>other is KPrefabID p && p.PrefabTag==PrefabTag;
                public override int GetHashCode()=>PrefabTag.GetHashCode();
            }
            public class KPrefabIDTracker {
                static KPrefabIDTracker instance=new(); public static KPrefabIDTracker Get()=>instance;
                public Dictionary<int,KPrefabID> entries=new();
                public KPrefabID GetInstance(int id)=>entries.TryGetValue(id,out var p)?p:null;
            }
            public enum NavType { Hover,Swim }
            namespace UnityEngine {
                public static class Random {
                    public struct State { public uint value; }
                    public static State state {get;set;}
                    public static void InitState(int seed)=>state=new State{value=unchecked((uint)seed)};
                    public static int Range(int a,int b) {
                        state=new State{value=unchecked(state.value*1664525u+1013904223u)};
                        return a+(int)(state.value%(uint)(b-a));
                    }
                }
            }
            public class IdleStates {
                public class Instance { public KPrefabID kpid; }
                public class MoveCellQuery {
                    public int maxIterations,calls; public bool fail; public NavType nav;
                    public void Reset(NavType type) {
                        calls++;nav=type;maxIterations=UnityEngine.Random.Range(5,25);
                        if(fail) throw new ApplicationException("query failure");
                    }
                }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
                public static class Probe {
                    static void Check(bool ok) {if(!ok) throw new Exception("idle query fixture failed");}
                    static IdleStates.Instance Make(int id,bool loaded) {
                        var p=new KPrefabID{InstanceID=id};KPrefabIDTracker.Get().entries[id]=p;
                        if(loaded) LoadedPrefabIdentity.ObserveDeserialized(p);
                        return new IdleStates.Instance{kpid=p};
                    }
                    public static void Run() {
                        var a=Make(52060,true);var b=Make(53295,true);var dynamic=Make(73112,false);
                        Check(a.kpid.Equals(b.kpid)); // The real game compares prefab kind, not object identity.
                        Check(LoadedPrefabIdentity.TryGetSavedId(a.kpid,out int aid) && aid==52060);
                        Check(LoadedPrefabIdentity.TryGetSavedId(b.kpid,out int bid) && bid==53295);
                        Check(!LoadedPrefabIdentity.TryGetSavedId(dynamic.kpid,out _));
                        LoadedPrefabIdentity.ObserveDeserialized(a.kpid);
                        Check(LoadedPrefabIdentity.TryGetSavedId(b.kpid,out bid) && bid==53295);
                        var query=new IdleStates.MoveCellQuery();
                        UnityEngine.Random.InitState(123);
                        uint before=UnityEngine.Random.state.value;
                        CanonicalIdleQueryRandom.Reset(query,NavType.Hover,a,true,1,211,8);
                        int budgetA=query.maxIterations;
                        CanonicalIdleQueryRandom.Reset(query,NavType.Swim,b,true,1,211,8);
                        int budgetB=query.maxIterations;
                        Check(UnityEngine.Random.state.value==before && query.calls==2 && query.nav==NavType.Swim);
                        // Reverse actor order and perturb the ambient stream.
                        UnityEngine.Random.InitState(999);
                        before=UnityEngine.Random.state.value;
                        CanonicalIdleQueryRandom.Reset(query,NavType.Swim,b,true,1,211,8);
                        Check(query.maxIterations==budgetB);
                        CanonicalIdleQueryRandom.Reset(query,NavType.Hover,a,true,1,211,8);
                        Check(query.maxIterations==budgetA && UnityEngine.Random.state.value==before);
                        Check(CanonicalIdleQueryRandom.ComputeSeed(52060,1,211,8,NavType.Hover)
                            !=CanonicalIdleQueryRandom.ComputeSeed(52060,1,211,9,NavType.Hover));
                        Check(CanonicalIdleQueryRandom.ComputeSeed(52060,1,211,8,NavType.Hover)
                            !=CanonicalIdleQueryRandom.ComputeSeed(52060,1,212,8,NavType.Hover));
                        Check(CanonicalIdleQueryRandom.ComputeSeed(52060,1,211,8,NavType.Hover)
                            !=CanonicalIdleQueryRandom.ComputeSeed(52060,2,211,8,NavType.Hover));
                        Check(CanonicalIdleQueryRandom.ComputeSeed(52060,1,211,8,NavType.Hover)
                            !=CanonicalIdleQueryRandom.ComputeSeed(52060,1,211,8,NavType.Swim));
                        // Unknown/dynamic and noncanonical calls consume the original stream.
                        CanonicalIdleQueryRandom.Reset(query,NavType.Hover,dynamic,true,1,211,8);
                        Check(UnityEngine.Random.state.value!=before);
                        before=UnityEngine.Random.state.value;
                        CanonicalIdleQueryRandom.Reset(query,NavType.Hover,a,false,1,211,8);
                        Check(UnityEngine.Random.state.value!=before);
                        before=UnityEngine.Random.state.value;
                        query.fail=true;bool failed=false;
                        try {CanonicalIdleQueryRandom.Reset(query,NavType.Hover,a,true,1,211,8);}
                        catch(ApplicationException) {failed=true;}
                        Check(failed && UnityEngine.Random.state.value==before);
                        query.fail=false;
                        int calls=query.calls;failed=false;
                        KPrefabIDTracker.Get().entries[52060]=new KPrefabID{InstanceID=52060};
                        try {CanonicalIdleQueryRandom.Reset(query,NavType.Hover,a,true,1,211,8);}
                        catch(InvalidOperationException error) {
                            failed=true;
                            Check(error.Message.Contains("saved=52060") && error.Message.Contains("current=52060")
                                && error.Message.Contains("prefab=PuftAlpha") && error.Message.Contains("trackerRef=False")
                                && error.Message.Contains("captured=True") && error.Message.Contains("capturedId=52060"));
                        }
                        Check(failed && query.calls==calls && UnityEngine.Random.state.value==before);
                        LoadedPrefabIdentity.ResetWorld();
                        CanonicalIdleQueryRandom.Reset(query,NavType.Hover,a,true,1,211,8);
                        Check(UnityEngine.Random.state.value!=before && query.calls==calls+1);
                    }
                }
            }
            """;
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("IdleQuery_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "LoadedPrefabIdentity.cs"))),
                CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "CanonicalIdleQueryRandom.cs"))),
                CSharpSyntaxTree.ParseText(fixture)],
            trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("ONI_Together.Multiplayer.GameBridge.Native.Simulation.Probe")!
            .GetMethod("Run")!.Invoke(null, null);
    }
}
