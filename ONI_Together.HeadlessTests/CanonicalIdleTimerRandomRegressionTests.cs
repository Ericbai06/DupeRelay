using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalIdleTimerRandomRegressionTests
{
    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        SyntaxNode bootstrap = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,
            "Harmony/NativeHarmonyBootstrap.SimEveryTick.cs"))).GetRoot();
        string finalizer = bootstrap.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "CanonicalIdleTimerFinalizer").ToString();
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
            public class IdleStates { public class Instance {public KPrefabID kpid;} }
            namespace UnityEngine {
                public static class Random {
                    public struct State {public uint value;}
                    public static State state; public static int draws;
                    public static void InitState(int seed)=>state=new State{value=unchecked((uint)seed)};
                    public static int Range(int a,int b) {
                        draws++;state.value=unchecked(state.value*1664525u+1013904223u);
                        return a+(int)(state.value%(uint)(b-a));
                    }
                }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
                public static class Probe {
            """ + finalizer + """
                    static void Check(bool ok) {if(!ok)throw new Exception("idle timer fixture failed");}
                    static IdleStates.Instance Make(int id,bool loaded) {
                        var p=new KPrefabID{InstanceID=id};KPrefabIDTracker.Get().entries[id]=p;
                        if(loaded)LoadedPrefabIdentity.ObserveDeserialized(p);
                        return new IdleStates.Instance{kpid=p};
                    }
                    static float Call(IdleStates.Instance actor,bool canonical,int ambient,bool fail=false) {
                        UnityEngine.Random.InitState(ambient);
                        var scope=CanonicalIdleTimerRandom.Enter(actor,canonical,1,635,0);
                        float result=0;Exception failure=null;
                        int draws=UnityEngine.Random.draws;
                        try {
                            result=UnityEngine.Random.Range(3,10); // Original method's one integer draw.
                            if(fail)throw new ApplicationException("original timer failure");
                        } catch(Exception error) {failure=error;}
                        finally {Check(ReferenceEquals(failure,CanonicalIdleTimerFinalizer(scope,failure)));}
                        Check(UnityEngine.Random.draws==draws+1);
                        Check(result>=3 && result<10 && result==(int)result);
                        if(scope!=null)Check(UnityEngine.Random.state.value==unchecked((uint)ambient));
                        return result;
                    }
                    public static void Run() {
                        var a=Make(53301,true);var b=Make(52060,true);var dynamic=Make(90000,false);
                        float firstA=Call(a,true,42),firstB=Call(b,true,42);
                        Check(Call(b,true,789)==firstB && Call(a,true,123)==firstA);
                        Check(Call(a,true,999,true)==firstA); // Exception and foreign stream restoration.
                        Check(Call(a,true,100)==firstA); // Repeated point remains deterministic.
                        Call(dynamic,true,42);Check(UnityEngine.Random.state.value!=42);
                        Call(a,false,42);Check(UnityEngine.Random.state.value!=42);
                        Check(CanonicalIdleTimerRandom.ComputeSeed(53301,1,635,0)
                            !=CanonicalIdleTimerRandom.ComputeSeed(53301,2,635,0));
                        Check(CanonicalIdleTimerRandom.ComputeSeed(53301,1,635,0)
                            !=CanonicalIdleTimerRandom.ComputeSeed(53301,1,636,0));
                        Check(CanonicalIdleTimerRandom.ComputeSeed(53301,1,635,0)
                            !=CanonicalIdleTimerRandom.ComputeSeed(53301,1,635,1));
                        // A stale loaded identity must fail before original RNG is touched.
                        a.kpid.pendingDestruction=true;int before=UnityEngine.Random.draws;bool failed=false;
                        try {Call(a,true,42);}catch(InvalidOperationException){failed=true;}
                        Check(failed && UnityEngine.Random.draws==before && UnityEngine.Random.state.value==42);
                    }
                }
            }
            """;
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("IdleTimer_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Simulation/LoadedPrefabIdentity.cs"))),
                CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Simulation/CanonicalIdleTimerRandom.cs"))),
                CSharpSyntaxTree.ParseText(fixture)],
            trusted.Select(file=>MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes=new MemoryStream();var result=compilation.Emit(bytes);
        if(!result.Success)throw new InvalidOperationException(string.Join("; ",result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("ONI_Together.Multiplayer.GameBridge.Native.Simulation.Probe")!
            .GetMethod("Run")!.Invoke(null,null);
    }
}
