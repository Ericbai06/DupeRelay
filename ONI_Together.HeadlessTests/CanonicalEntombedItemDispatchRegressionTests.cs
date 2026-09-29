using System.Text;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalEntombedItemDispatchRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS canonical entombed pickup order and fail-closed identity");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL canonical entombed pickup order: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyInstallContract();
        string sourcePath = Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalEntombedItemDispatch.cs");
        string source = File.ReadAllText(sourcePath);
        var compilation = CSharpCompilation.Create("CanonicalEntombedItems_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(Fixture) },
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        EmitResult result = compilation.Emit(bytes);
        Require(result.Success, "production entombed-item dispatcher failed to compile: "
            + string.Join("; ", result.Diagnostics));
        Type probe = Assembly.Load(bytes.ToArray()).GetType("Probe")!;
        probe.GetMethod("Run")!.Invoke(null, null);
    }

    private static void VerifyInstallContract()
    {
        string root = ModAssemblyFixture.RepositoryRoot();
        string catalog = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeHarmonyTargetCatalog.Abi.cs"));
        string bootstrap = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs"));
        Require(catalog.Contains("\"entombed-items.sim-33ms\"", StringComparison.Ordinal)
            && catalog.Contains("nameof(EntombedItemManager.Sim33ms)", StringComparison.Ordinal),
            "EntombedItemManager.Sim33ms is missing from the exact ABI target catalog");
        Require(bootstrap.Contains("catalog.Get(\"entombed-items.sim-33ms\")", StringComparison.Ordinal)
            && bootstrap.Contains("CanonicalEntombedItemDispatch", StringComparison.Ordinal),
            "the canonical entombed-item replacement is not installed at the cataloged seam");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

        public enum SimHashes { Oxygen = 1, Hydrogen = 2 }
        public static class CanonicalFlags { public static bool Session; public static bool SubStep; }
        namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
            internal static class CanonicalSessionWindow { internal static bool IsOpen => CanonicalFlags.Session; }
            internal static class CanonicalSubStepWindow { internal static bool IsDriving => CanonicalFlags.SubStep; }
        }
        public sealed class KPrefabID {
            public const int InvalidInstanceID = -1; public int InstanceID; public bool conflicted;
        }
        public sealed class GameObject { public int InstanceID; }
        public sealed class Pickupable {
            public int InstanceID; public int cell; public bool eligible=true; public string name=>"pickup-"+InstanceID;
            public KPrefabID prefab; public GameObject gameObject; public PrimaryElement PrimaryElement;
            public T GetComponent<T>() where T:class => prefab as T;
        }
        public sealed class PrimaryElement {
            public SimHashes ElementID; public float Mass; public float Temperature; public byte DiseaseIdx; public int DiseaseCount;
        }
        public sealed class Element { public SimHashes id; public float maxMass; public int idx; }
        public static class Grid {
            public static readonly float[] Mass=new float[128]; public static readonly Element[] Element=new Element[128];
            public static int PosToCell(Pickupable item)=>item.cell;
        }
        public static class ElementLoader {
            public static Element FindElementByHash(SimHashes id)=>new Element{id=id,idx=(int)id,maxMass=100f};
        }
        public sealed class EntombedItemVisualizer {
            public readonly List<int> cells=new(); public void AddItem(int cell){cells.Add(cell);Probe.Events.Add("visual:"+cell);}
        }
        public sealed class Game {
            public static readonly Game Instance=new(); public T GetComponent<T>() where T:class => Probe.Visualizer as T;
        }
        public sealed class EntombedItemManager {
            public readonly List<Pickupable> pickupables=new(); public readonly List<int> cells=new(), elementIds=new(), diseaseCounts=new();
            public readonly List<float> masses=new(), temperatures=new(); public readonly List<byte> diseaseIndices=new();
            public static bool CanEntomb(Pickupable item)=>item!=null&&item.eligible;
        }
        public sealed class CellEventLogger { public static readonly CellEventLogger Instance=new(); public string ElementConsumerSimUpdate=>"consumer"; }
        public static class SimMessages {
            public static void AddRemoveSubstance(int cell,int element,string callback,float mass,float temperature,byte disease,int count)
                =>Probe.Events.Add("merge:"+cell);
        }
        public static class Util { public static void KDestroyGameObject(GameObject gameObject)=>Probe.Events.Add("destroy:"+gameObject.InstanceID); }
        public static class Probe {
            public static readonly List<string> Events=new(); public static EntombedItemVisualizer Visualizer;
            private static void Check(bool value,string why){if(!value)throw new Exception(why);}
            private static void Refused(Action action,string why){try{action();}catch(InvalidOperationException){return;}throw new Exception(why);}
            private static Pickupable Make(int id,int cell,SimHashes element,bool eligible=true){
                var item=new Pickupable{InstanceID=id,cell=cell,eligible=eligible,prefab=new KPrefabID{InstanceID=id},gameObject=new GameObject{InstanceID=id},
                    PrimaryElement=new PrimaryElement{ElementID=element,Mass=.5f,Temperature=300f,DiseaseIdx=2,DiseaseCount=3}};
                return item;
            }
            private static void Reset(){
                Events.Clear();Visualizer=new EntombedItemVisualizer();CanonicalFlags.Session=true;CanonicalFlags.SubStep=true;
                Array.Clear(Grid.Mass,0,Grid.Mass.Length);Array.Clear(Grid.Element,0,Grid.Element.Length);
                foreach(int cell in new[]{10,20,30,40})Grid.Element[cell]=new Element{id=SimHashes.Oxygen,maxMass=100f,idx=1};
                Grid.Mass[20]=100f;
            }
            private static string[] Simulate(int[] ids){
                Reset();var all=new Dictionary<int,Pickupable>{
                    [10]=Make(10,10,SimHashes.Oxygen),[20]=Make(20,20,SimHashes.Oxygen),
                    [30]=Make(30,30,SimHashes.Hydrogen),[40]=Make(40,40,SimHashes.Oxygen,false)};
                Grid.Element[30]=new Element{id=SimHashes.Oxygen,maxMass=100f,idx=1};
                var manager=new EntombedItemManager();foreach(int id in ids)manager.pickupables.Add(all[id]);
                manager.pickupables.Add(all[10]); // duplicate reference is removed before dispatch
                CanonicalEntombedItemDispatch.SimulateInStableOrder(manager);
                Check(manager.pickupables.Count==0,"processed pickup queue was not cleared");
                Check(manager.cells.SequenceEqual(new[]{20,30})&&manager.elementIds.SequenceEqual(new[]{1,2}),
                    "non-mergeable items were not stored in canonical order");
                return Events.ToArray();
            }
            public static void Run(){
                string[] first=Simulate(new[]{30,20,10,40});
                string[] second=Simulate(new[]{40,10,30,20});
                Check(first.SequenceEqual(second),"HashSet/list registration order changed native writes or destruction callbacks");
                Check(first.SequenceEqual(new[]{"merge:10","destroy:10","visual:20","destroy:20","visual:30","destroy:30"}),
                    "canonical order did not cover merge checks and component-disable writes");

                Reset();var duplicateIds=new EntombedItemManager();duplicateIds.pickupables.Add(Make(7,7,SimHashes.Oxygen));duplicateIds.pickupables.Add(Make(7,8,SimHashes.Oxygen));
                Refused(()=>CanonicalEntombedItemDispatch.SimulateInStableOrder(duplicateIds),"duplicate stable prefab ids were accepted");
                Check(duplicateIds.pickupables.Count==2&&Events.Count==0,"identity refusal mutated the pickup queue or emitted native writes");

                Reset();var invalidId=new EntombedItemManager();invalidId.pickupables.Add(Make(KPrefabID.InvalidInstanceID,7,SimHashes.Oxygen));
                Refused(()=>CanonicalEntombedItemDispatch.SimulateInStableOrder(invalidId),"invalid stable prefab id was accepted");
                Check(invalidId.pickupables.Count==1&&Events.Count==0,"invalid-id refusal mutated the pickup queue");

                Reset();var gated=new EntombedItemManager();gated.pickupables.Add(Make(1,10,SimHashes.Oxygen));CanonicalFlags.Session=false;
                Check(CanonicalEntombedItemDispatch.Prefix(gated,.033f)&&gated.pickupables.Count==1,"single-player did not retain the original Sim33ms path");
                CanonicalFlags.Session=true;CanonicalFlags.SubStep=false;
                Check(CanonicalEntombedItemDispatch.Prefix(gated,.033f)&&gated.pickupables.Count==1,"out-of-substep call did not retain the original Sim33ms path");
                CanonicalFlags.SubStep=true;
                Check(!CanonicalEntombedItemDispatch.Prefix(gated,.033f)&&gated.pickupables.Count==0,"canonical Sim33ms was not replaced by stable dispatch");
            }
        }
        """;
}
