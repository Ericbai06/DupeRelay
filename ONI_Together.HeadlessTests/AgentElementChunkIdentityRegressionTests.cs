using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static class AgentElementChunkIdentityRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS exact chunk identity, native field ABI, dirty stamps/bounds and read-only diagnostic isolation"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL chunk identity: " + error); return 1; }
    }
    internal static void Verify()
    {
        using var resolver = GameAssemblyResolver.Install();
        VerifyCore();
    }
    private static void VerifyCore()
    {
        string libs = ModAssemblyFixture.ResolveGameLibs();
        using var game = ModuleDefinition.ReadModule(Path.Combine(libs, "Assembly-CSharp.dll"));
        using var first = ModuleDefinition.ReadModule(Path.Combine(libs, "Assembly-CSharp-firstpass.dll"));
        void Fields(ModuleDefinition module, string owner, params string[] fields)
        {
            TypeDefinition type = module.Types.Single(type => type.Name == owner);
            foreach (string field in fields) Require(type.Fields.Any(value => value.Name == field), owner + "." + field);
        }
        Fields(game, "SimTemperatureTransfer", "handleInstanceMap", "simHandle");
        Fields(game, "Pickupable", "<storage>k__BackingField");
        Fields(first, "KPrefabID", "InstanceID", "PrefabTag", "<conflicted>k__BackingField", "<pendingDestruction>k__BackingField");
        Fields(first, "CellChangeMonitor", "gridWidth", "cellChangedHandlers", "pendingDirtyTransforms", "dirtyTransforms", "movingTransforms", "previouslyMovingTransforms");
        Fields(first, "HybridListHashSet`1", "dict");
        Fields(game, "GameClock", "cycle", "timeSinceStartOfCycle");
        var monitor = first.Types.Single(type => type.Name == "CellChangeMonitor");
        Require(monitor.NestedTypes.Single(type => type.Name == "CellChangedEntry").Fields.Any(field => field.Name == "lastCell"), "lastCell ABI");
        var method = monitor.Methods.Single(value => value.Name == "MarkDirty");
        Require(method.HasBody && !method.IsStatic && method.ReturnType.FullName == "System.Void"
            && method.Parameters.Count == 1 && method.Parameters[0].ParameterType.FullName == "UnityEngine.Transform"
            && !method.IsPInvokeImpl && !method.IsInternalCall, "MarkDirty managed patchability ABI");
        Type actualMonitor = Assembly.LoadFrom(Path.Combine(libs, "Assembly-CSharp-firstpass.dll")).GetType("CellChangeMonitor", true)!;
        MethodInfo actualDirty = actualMonitor.GetMethods(BindingFlags.Public | BindingFlags.Instance).Single(value => value.Name == "MarkDirty");
        Require(HarmonyLib.PatchProcessor.GetOriginalInstructions(actualDirty).Any(), "actual Harmony cannot read MarkDirty original IL");
        var getter = game.Types.Single(type => type.Name == "Pickupable").Methods.Single(value => value.Name == "get_storage");
        Require(getter.Body.Instructions.All(value => value.OpCode.Code is Code.Nop or Code.Ldarg_0 or Code.Ldfld or Code.Ret), "storage getter contract changed");
        string path = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/DebugTools/AgentControl/AgentElementChunkIdentity.cs");
        string source = File.ReadAllText(path);
        Require(!source.Contains("deltaKJ") && !source.Contains("GetProperty") && !source.Contains("SetValue") && !source.Contains(".Invoke("), "unsafe observation API");
        string driver = File.ReadAllText(Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.SimEveryTick.cs"));
        string drive = driver.Substring(driver.IndexOf("private static void DriveCanonicalCellChanges()", StringComparison.Ordinal));
        drive = drive.Substring(0, drive.IndexOf("private static void ReverseCellChangeUpdate", StringComparison.Ordinal));
        Require(drive.IndexOf("ObserveChunkPumpDebug(\"before\")", StringComparison.Ordinal) < drive.IndexOf("ReverseCellChangeUpdate(monitor)", StringComparison.Ordinal)
            && drive.IndexOf("ObserveChunkPumpDebug(\"after\")", StringComparison.Ordinal) > drive.IndexOf("finally", StringComparison.Ordinal), "reverse-call observation seam missing");
        Require(!driver.Contains("AgentControl") && !driver.Contains("DebugTools"), "raw native source crossed the Release diagnostic boundary");
        string bridge = File.ReadAllText(Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/DebugTools/AgentControl/AgentElementChunkPumpBridge.cs"));
        Require(bridge.Contains("AgentElementChunkIdentity.ObservePump(phase)") && bridge.Contains("catch"), "debug bridge lost observer isolation");
        Require(!CSharpSyntaxTree.ParseText(bridge).GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().Any(), "bridge leaked outside DEBUG");
        string json = Path.Combine(libs, "Newtonsoft.Json.dll"); Assembly.LoadFrom(json);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Append(json).Distinct();
        var compilation = CSharpCompilation.Create("ChunkIdentity_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(preprocessorSymbols: new[] { "DEBUG" })), CSharpSyntaxTree.ParseText(Fixture) },
            references.Select(path => MetadataReference.CreateFromFile(path)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        Require(result.Success, string.Join(";", result.Diagnostics.Where(value => value.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null) { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
        Require(!CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().Any(), "helper leaked outside DEBUG");
    }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

    internal const string Fixture = """
using System;using System.Collections;using System.Collections.Generic;using System.Reflection;using Newtonsoft.Json.Linq;
namespace UnityEngine {
 public struct Vector3 {public float x,y,z; public Vector3(float x,float y,float z=0){this.x=x;this.y=y;this.z=z;}}
 public class GameObject {public bool ThrowOnRead;public Transform transform; public Dictionary<Type,object> components=new(); public GameObject(){transform=new Transform{gameObject=this};}public T GetComponent<T>()where T:class {if(ThrowOnRead)throw new Exception("injected read failure");return components.TryGetValue(typeof(T),out var v)?v as T:null;}}
 public class Transform {public GameObject gameObject; public Transform parent;public Vector3 position,localPosition;public int id;public int GetInstanceID()=>id;public T GetComponent<T>()where T:class=>gameObject.GetComponent<T>();}
 public static class Time {public static int frameCount;public static float time;}
}
namespace HarmonyLib {public class Harmony {public void Patch(MethodBase method,HarmonyMethod prefix,HarmonyMethod postfix){}}public class HarmonyMethod {public HarmonyMethod(Type t,string n){}}public static class AccessTools {public static MethodInfo Method(Type t,string n,Type[] args)=>t.GetMethod(n);}}
public class Singleton<T> {public static T Instance;}
public class GameClock:Singleton<GameClock>{public int cycle=9;public float timeSinceStartOfCycle=22;}
public class Tag {public string name="Ore";public override string ToString()=>name;}
public class KPrefabID {public int InstanceID;public Tag PrefabTag=new();public bool conflicted{get;set;}public bool pendingDestruction{get;set;}}
public class Storage {public UnityEngine.GameObject gameObject;}
public class Pickupable {public Storage storage{get;set;}}
public class SimTemperatureTransfer {public UnityEngine.GameObject gameObject;public UnityEngine.Transform transform=>gameObject.transform;public int simHandle;public static Dictionary<int,SimTemperatureTransfer> handleInstanceMap=new();public T GetComponent<T>()where T:class=>gameObject.GetComponent<T>();public float Temperature=>throw new Exception("lazy thermal getter invoked");}
public class HybridListHashSet<T>{public Dictionary<T,int> dict=new();}
public class CellChangeMonitor {public int gridWidth=736;public Hashtable cellChangedHandlers=new();public HybridListHashSet<int> pendingDirtyTransforms=new(),dirtyTransforms=new(),movingTransforms=new(),previouslyMovingTransforms=new();public class Entry{public int lastCell;}public void MarkDirty(UnityEngine.Transform transform){pendingDirtyTransforms.dict[transform.id]=1;}}
public static class Grid {public static byte[] WorldIdx=new byte[736*304];public static int PosToCell(UnityEngine.Vector3 p)=>(int)p.y*736+(int)p.x;public static bool IsValidCell(int c)=>c>=0&&c<WorldIdx.Length;}
namespace ONI_Together.Multiplayer.GameBridge.Native {public class NativeIdentity {private long _netId=71,_lifecycleRevision=2;private int _family=7;}}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {public class NativeHarmonyBootstrap {internal static long NativeSimEveryTickStamp;}}
namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {public static class LoadedPrefabIdentity {public static Dictionary<KPrefabID,int> loaded=new();public static bool TryGetSavedId(KPrefabID p,out int id){id=-1;return p!=null&&loaded.TryGetValue(p,out id);}}}
public static class Probe {
 static void Check(bool value,string message){if(!value)throw new Exception(message);}
 static Type helper=typeof(ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity);
 static void Before(UnityEngine.Transform t,out bool state){object[] args={t,false};helper.GetMethod("DirtyPrefix",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args);state=(bool)args[1];}
 static void After(UnityEngine.Transform t,bool state)=>helper.GetMethod("DirtyPostfix",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{t,state});
 public static void Run(){
  var game=new UnityEngine.GameObject();game.transform.id=41;game.transform.position=new(98.5f,114.99f);game.transform.localPosition=new(0.3f,0.7f);
  var prefab=new KPrefabID{InstanceID=222};game.components[typeof(KPrefabID)]=prefab;ONI_Together.Multiplayer.GameBridge.Native.Simulation.LoadedPrefabIdentity.loaded[prefab]=111;
  game.components[typeof(ONI_Together.Multiplayer.GameBridge.Native.NativeIdentity)]=new ONI_Together.Multiplayer.GameBridge.Native.NativeIdentity();
  var parent=new UnityEngine.GameObject();parent.transform.id=42;parent.components[typeof(KPrefabID)]=new KPrefabID{InstanceID=333};game.transform.parent=parent.transform;
  var storage=new Storage{gameObject=parent};game.components[typeof(Pickupable)]=new Pickupable{storage=storage};
  var transfer=new SimTemperatureTransfer{gameObject=game,simHandle=16777659};game.components[typeof(SimTemperatureTransfer)]=transfer;SimTemperatureTransfer.handleInstanceMap[16777659]=transfer;
  var monitor=new CellChangeMonitor();Singleton<CellChangeMonitor>.Instance=monitor;monitor.cellChangedHandlers[41]=new CellChangeMonitor.Entry{lastCell=84737};
  var row=ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.Capture(16777659);
  Check((string)row["status"]=="mapped_component_view"&&(int)row["object"]["savedInstanceId"]==111&&(long)row["object"]["nativeIdentity"]["netId"]==71,"actual map/identity lost");
  Check((int)row["storageOwner"]["localInstanceId"]==333&&(int)row["parents"][0]["localInstanceId"]==333,"parent/storage owner lost");
  Check((int)row["cellChange"]["monitorCell"]==84738&&(int)row["cellChange"]["gridCell"]==84002,"monitor and grid rounding collapsed");
  Check(monitor.pendingDirtyTransforms.dict.Count==0&&((CellChangeMonitor.Entry)monitor.cellChangedHandlers[41]).lastCell==84737,"capture mutated monitor");
  Check((string)ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.Capture(999)["status"]=="unmapped","unmapped invented fallback");
  transfer.simHandle=-2;Check((string)ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.Capture(16777659)["status"]=="map_component_handle_mismatch","stale mapping hidden");transfer.simHandle=16777659;
  ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.Reset(true);UnityEngine.Time.frameCount=9;UnityEngine.Time.time=1;
  Before(game.transform,out bool active);monitor.MarkDirty(game.transform);After(game.transform,active);
  ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.BeginTick(2,77);var batch=ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.CaptureAndReset();
  Check((string)batch["events"][0]["window"]=="outsideExecution"&&(long)batch["events"][0]["tick"]==-1&&(int)batch["events"][0]["unityFrame"]==9,"outside stamp rewritten by next tick");
  Check(!(bool)batch["events"][0]["cellChange"]["pendingDirtyTransforms"]&&(bool)batch["events"][1]["cellChange"]["pendingDirtyTransforms"],"before/after dirty boundary missing");
  ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.BeginTick(2,78);
  ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.ObservePump("before");((CellChangeMonitor.Entry)monitor.cellChangedHandlers[41]).lastCell=84738;monitor.pendingDirtyTransforms.dict.Clear();ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.ObservePump("after");
  batch=ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.CaptureAndReset();
  Check((int)batch["pumps"][0]["targets"][0]["cellChange"]["lastCell"]==84737&&(int)batch["pumps"][1]["targets"][0]["cellChange"]["lastCell"]==84738,"pump before/after cache consumption lost");
  Check((bool)batch["pumps"][0]["targets"][0]["cellChange"]["pendingDirtyTransforms"]&&!(bool)batch["pumps"][1]["targets"][0]["cellChange"]["pendingDirtyTransforms"],"pump pending membership lost");
  ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.BeginTick(2,79);
  for(int i=0;i<60;i++){Before(game.transform,out active);After(game.transform,active);}batch=ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.CaptureAndReset();
  Check((long)batch["observed"]==120&&(long)batch["dropped"]>0&&(int)batch["bytes"]<=16384&&((JArray)batch["events"]).Count<=32,"bounds/drop evidence lost");
  for(int i=0;i<40;i++){var go=new UnityEngine.GameObject();go.transform.id=100+i;var st=new SimTemperatureTransfer{gameObject=go,simHandle=1000+i};go.components[typeof(SimTemperatureTransfer)]=st;SimTemperatureTransfer.handleInstanceMap[1000+i]=st;ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.Capture(1000+i);}
  for(int i=0;i<20;i++)ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.ObservePump("before");batch=ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.CaptureAndReset();
  Check((int)batch["trackedTargets"]==32&&(long)batch["trackedEvictions"]>0&&(long)batch["pumpDroppedTargets"]>0&&(int)batch["pumpBytes"]<=65536,"target/pump truncation hidden or unbounded");
  Check((int)batch["pumps"][0]["targets"][0]["rawHandle"]==1039,"new observed object excluded from bounded pump");
  ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.Reset(false);Before(game.transform,out active);Check(!active,"disabled observer armed");
  ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.Reset(true);game.ThrowOnRead=true;Before(game.transform,out active);monitor.MarkDirty(game.transform);After(game.transform,active);batch=ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.CaptureAndReset();
  Check((long)batch["errorCount"]==1&&((JArray)batch["errors"]).Count==1&&monitor.pendingDirtyTransforms.dict.ContainsKey(41),"read failure blocked native original or disappeared");game.ThrowOnRead=false;
  SimTemperatureTransfer.handleInstanceMap=null;Check((string)ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.Capture(16777659)["status"]=="unmapped","missing map blocks native caller");
 }
}
""";
}
