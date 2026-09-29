using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalEmoteTimerRandomRegressionTests
{
    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        SyntaxNode bootstrap = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,
            "Harmony/NativeHarmonyBootstrap.SimEveryTick.cs"))).GetRoot();
        string finalizer = bootstrap.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "CanonicalEmoteTimerFinalizer").ToString();
        string fixture = """
            using System;
            using System.Collections.Generic;
            public class KPrefabID {
                public int InstanceID; public bool conflicted,pendingDestruction; public string PrefabTag="DivergentBeetle";
                public override bool Equals(object o)=>o is KPrefabID p && p.PrefabTag==PrefabTag;
                public override int GetHashCode()=>PrefabTag.GetHashCode();
            }
            public class KPrefabIDTracker {
                static KPrefabIDTracker instance=new(); public static KPrefabIDTracker Get()=>instance;
                public Dictionary<int,KPrefabID> entries=new();
                public KPrefabID GetInstance(int id)=>entries.TryGetValue(id,out var p)?p:null;
            }
            public class CritterEmoteMonitor { public class Instance {public KPrefabID kpid; public T GetComponent<T>() where T:class => kpid as T;} }
            namespace UnityEngine {
                public static class Random {
                    public struct State {public uint value;}
                    public static State state; public static int draws;
                    public static void InitState(int seed)=>state=new State{value=unchecked((uint)seed)};
                    public static float Range(float a,float b) {
                        draws++;state.value=unchecked(state.value*1664525u+1013904223u);
                        return a+(b-a)*(state.value >> 8)*(1f/16777216f);
                    }
                }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
                public static class Probe {
            """ + finalizer + """
                    static void Check(bool ok) {if(!ok)throw new Exception("emote timer fixture failed");}
                    static CritterEmoteMonitor.Instance Make(int id,bool loaded) {
                        var p=new KPrefabID{InstanceID=id};KPrefabIDTracker.Get().entries[id]=p;
                        if(loaded)LoadedPrefabIdentity.ObserveDeserialized(p);
                        return new CritterEmoteMonitor.Instance{kpid=p};
                    }
                    static float Call(CritterEmoteMonitor.Instance actor,bool session,bool canonical,int ambient,bool fail=false) {
                        UnityEngine.Random.InitState(ambient);
                        var scope=CanonicalEmoteTimerRandom.Enter(actor,session,canonical);
                        float result=0;Exception failure=null;
                        int draws=UnityEngine.Random.draws;
                        try {
                            result=UnityEngine.Random.Range(37.5f,75f);
                            if(fail)throw new ApplicationException("original delay failed");
                        } catch(Exception error) {failure=error;}
                        finally {Check(ReferenceEquals(failure,CanonicalEmoteTimerFinalizer(scope,failure)));}
                        Check(UnityEngine.Random.draws==draws+1);
                        Check(result>=37.5f && result<=75f);
                        if(scope.HasValue)Check(UnityEngine.Random.state.value==unchecked((uint)ambient));
                        return result;
                    }
                    public static void Run() {
                        var a=Make(121191,true);var b=Make(114414,true);var dynamic=Make(90000,false);
                        // Loading has no canonical tick. Different peer RNG state
                        // and reversed creature startup order must reproduce delays.
                        float firstA=Call(a,true,false,42), firstB=Call(b,true,false,789);
                        Check(Call(b,true,false,100)==firstB && Call(a,true,false,123)==firstA);
                        Check(firstA!=firstB);
                        Check(Call(a,true,false,999,true)==firstA);
                        // A world reload creates new object references with the same saved ids.
                        LoadedPrefabIdentity.ResetWorld();
                        a=Make(121191,true);b=Make(114414,true);
                        Check(Call(a,true,false,11)==firstA && Call(b,true,false,22)==firstB);
                        // Gameplay including newborns must consume its canonical stream;
                        // single player and objects without saved identities remain vanilla.
                        Call(a,true,true,42);Check(UnityEngine.Random.state.value!=42);
                        Call(dynamic,true,false,42);Check(UnityEngine.Random.state.value!=42);
                        Call(a,false,false,42);Check(UnityEngine.Random.state.value!=42);
                        a.kpid.pendingDestruction=true;int before=UnityEngine.Random.draws;bool failed=false;
                        try {Call(a,true,false,42);}catch(InvalidOperationException){failed=true;}
                        Check(failed && UnityEngine.Random.draws==before && UnityEngine.Random.state.value==42);
                    }
                }
            }
            """;
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("EmoteTimer_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Simulation/LoadedPrefabIdentity.cs"))),
                CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Simulation/CanonicalEmoteTimerRandom.cs"))),
                CSharpSyntaxTree.ParseText(fixture)],
            trusted.Select(file=>MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes=new MemoryStream();var result=compilation.Emit(bytes);
        if(!result.Success)throw new InvalidOperationException(string.Join("; ",result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("ONI_Together.Multiplayer.GameBridge.Native.Simulation.Probe")!
            .GetMethod("Run")!.Invoke(null,null);
    }
}
