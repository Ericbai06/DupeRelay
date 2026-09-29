using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalCometInitializationRegressionTests
{
    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native");
        string Read(string path) => File.ReadAllText(Path.Combine(root, path));
        SyntaxNode tick = CSharpSyntaxTree.ParseText(Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs")).GetRoot();
        MethodDeclarationSyntax Method(string name) => tick.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name);
        string prefix = Method("CanonicalCometInitializationPrefix").ToString();
        string finalizer = Method("CanonicalCometInitializationFinalizer").ToString();
        string diseasePrefix = Method("CanonicalSlimeDiseaseInitializationPrefix").ToString();
        Require(diseasePrefix.Contains("_runtime?.Simulation.IsExecutingCanonicalTick == true", StringComparison.Ordinal),
            "slime disease scope must use full canonical execution predicate");
        Require(prefix.Contains("_runtime?.Simulation.IsExecutingCanonicalTick == true", StringComparison.Ordinal),
            "comet initialization must use the full canonical execution predicate");
        string source = Read("Simulation/CanonicalCometInitialization.cs");
        string code = SourceCommentBlanking.Uncommented(source);
        foreach (string forbidden in new[] { "InstanceID", "GetHashCode", "App.isLoading", "CanonicalSubStepWindow", "Time." })
            Require(!code.Contains(forbidden, StringComparison.Ordinal), "comet initialization reads " + forbidden);
        string catalog = Read("Harmony/NativeHarmonyTargetCatalog.Abi.cs");
        Require(catalog.Contains("\"comet.randomize-initial-state\"", StringComparison.Ordinal)
            && catalog.Contains("Signature<Comet>(nameof(Comet.RandomizeMassAndTemperature), typeof(void), false)",
                StringComparison.Ordinal), "comet initialization target does not bind the non-generic game method");
        string bootstrap = Read("Harmony/NativeHarmonyBootstrap.cs");
        Require(bootstrap.Contains("prefix: Method(nameof(CanonicalCometInitializationPrefix))", StringComparison.Ordinal)
            && bootstrap.Contains("finalizer: Method(nameof(CanonicalCometInitializationFinalizer))", StringComparison.Ordinal),
            "comet initialization must install both entry and exception-safe restoration");

        string fixture = """
            using System;
            namespace UnityEngine {
                public class GameObject { public Comet comet; public T GetComponent<T>() where T:class=>comet as T; }
                public struct Vector2 { public float x, y; public Vector2(float x, float y) { this.x=x; this.y=y; } }
                public struct Vector3 { public float x, y, z; }
                public class Transform { public Vector3 position = new Vector3 { x=138.786942f, y=373.9668f };
                    public Vector3 GetPosition() => position; }
                public static class Random {
                    public struct State { public int value; }
                    public static State state; public static int Initializes;
                    public static void InitState(int seed) { state.value = seed; Initializes++; }
                    public static int Next() { state.value = unchecked(state.value * 214013 + 2531011); return state.value; }
                    public static float Range(float low,float high) => low+(unchecked((uint)Next())/(float)uint.MaxValue)*(high-low);
                }
            }
            public class KPrefabID { public int InstanceID; public string PrefabTag="SlimeComet"; }
            public class PrimaryElement { public float Mass=458.630371f, Temperature=316.388245f; public int DiseaseCount,Calls;
                public void AddDisease(int count) {DiseaseCount+=count;Calls++;} }
            public class Comet {
                public KPrefabID prefab = new KPrefabID(); public PrimaryElement primary = new PrimaryElement();
                public UnityEngine.Transform transform = new UnityEngine.Transform();
                public UnityEngine.Vector2 Velocity = new UnityEngine.Vector2(-1.2f,-14.5f);
                public UnityEngine.Vector2 massRange = new UnityEngine.Vector2(320,480);
                public UnityEngine.Vector2 temperatureRange = new UnityEngine.Vector2(310.15f,323.15f);
                public T GetComponent<T>() where T:class => (typeof(T)==typeof(KPrefabID) ? (object)prefab : primary) as T;
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
                public static class CanonicalSessionWindow { public static bool IsOpen; }
                public class SimState { public bool IsExecutingCanonicalTick; }
                public class Runtime { public SimState Simulation = new SimState(); }
                public static class CometScopeProbe {
                    private static Runtime _runtime;
            """ + prefix + diseasePrefix + finalizer + """
                    private static void Check(bool value) { if(!value) throw new Exception("comet scope fixture failed"); }
                    private static int Call(Comet comet, int outerSeed, bool fail=false) {
                        UnityEngine.Random.state.value=outerSeed;
                        CanonicalCometInitializationPrefix(comet, out var scope);
                        int draw=0; Exception failure=null;
                        try {
                            draw=UnityEngine.Random.Next();
                            if(fail) throw new ApplicationException("original");
                        } catch(Exception error) { failure=error; }
                        finally {
                            Check(object.ReferenceEquals(failure, CanonicalCometInitializationFinalizer(scope,failure)));
                        }
                        if(scope!=null) Check(UnityEngine.Random.state.value==outerSeed);
                        return draw;
                    }
                    private static int Disease(Comet comet, int outerSeed, bool fail=false) {
                        UnityEngine.Random.state.value=outerSeed;
                        CanonicalSlimeDiseaseInitializationPrefix(new UnityEngine.GameObject {comet=comet},out var scope);
                        Exception failure=null;int added=0;
                        try {
                            added=(int)(UnityEngine.Random.Range(0.9f,1.2f)*50f*100000f);
                            comet.primary.AddDisease(added);
                            if(fail) throw new ApplicationException("disease original");
                        } catch(Exception error) {failure=error;}
                        finally {Check(object.ReferenceEquals(failure,CanonicalCometInitializationFinalizer(scope,failure)));}
                        if(scope!=null) Check(UnityEngine.Random.state.value==outerSeed);
                        return added;
                    }
                    public static void Run() {
                        var host=new Comet(); host.prefab.InstanceID=122537;
                        var client=new Comet(); client.prefab.InstanceID=122538;
                        CanonicalSessionWindow.IsOpen=true; _runtime=null;
                        int first=Call(host,123), second=Call(client,987);
                        Check(first==second && UnityEngine.Random.Initializes==2);
                        Check(Call(host,555,true)==first && UnityEngine.Random.state.value==555);
                        int disease= Disease(host,123), diseasePeer=Disease(client,987);
                        Check(disease==diseasePeer && disease>=4500000 && disease<=6000000);
                        Check(host.primary.Calls==1 && client.primary.Calls==1);
                        Check(Disease(host,555,true)==disease && UnityEngine.Random.state.value==555);
                        Check(host.primary.Calls==2 && host.primary.DiseaseCount==2*disease);
                        int physicalSeed=CanonicalCometInitialization.ComputeSeed(host.prefab.PrefabTag,
                            host.transform.GetPosition(),host.Velocity,host.primary.Mass,host.primary.Temperature,
                            host.massRange,host.temperatureRange);
                        Check(CanonicalCometInitialization.DiseaseSeed(physicalSeed)!=physicalSeed);
                        int original=first;
                        client.primary.Mass+=1;
                        Check(Call(client,987)!=original);
                        client.primary.Mass=host.primary.Mass;
                        client.Velocity.x+=1;
                        Check(Call(client,987)!=original);
                        UnityEngine.Random.Initializes=0;
                        _runtime=new Runtime(); _runtime.Simulation.IsExecutingCanonicalTick=true;
                        int running=Call(host,123);
                        Check(UnityEngine.Random.Initializes==0 && UnityEngine.Random.state.value==running);
                        int beforeDiseaseInit=UnityEngine.Random.Initializes;
                        Disease(host,123);
                        Check(UnityEngine.Random.Initializes==beforeDiseaseInit && UnityEngine.Random.state.value!=123);
                        // The load scope does not substitute a stream inside a
                        // real tick, regardless of the object's per-process id.
                        Check(Call(client,123)==running && UnityEngine.Random.Initializes==0);
                        CanonicalSessionWindow.IsOpen=false; _runtime=null;
                        int singlePlayer=Call(host,789);
                        Check(UnityEngine.Random.Initializes==0 && UnityEngine.Random.state.value==singlePlayer);
                        Disease(host,789);
                        Check(UnityEngine.Random.Initializes==0 && UnityEngine.Random.state.value!=789);
                    }
                }
            }
            """;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("CometInitialization_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(fixture)],
            trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "comet scope extraction failed: " + string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType(
            "ONI_Together.Multiplayer.GameBridge.Native.Simulation.CometScopeProbe")!
            .GetMethod("Run")!.Invoke(null, null);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
