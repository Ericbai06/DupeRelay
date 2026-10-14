using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
namespace ONI_Together.HeadlessTests;
internal static class NativeSerializationTemperatureCacheRegressionTests
{
    internal static int RunCli(){try{Verify();Console.WriteLine("PASS native serialization keeps fresh saved bytes and original query counts while restoring live MP cache; snapshot, SP, nested and exception boundaries");return 0;}catch(Exception error){Console.Error.WriteLine(error);return 1;}}
    internal static void Verify()
    {
        using var resolver=GameAssemblyResolver.Install();string libs=ModAssemblyFixture.ResolveGameLibs();
        using var game=ModuleDefinition.ReadModule(Path.Combine(libs,"Assembly-CSharp.dll"));
        var primary=game.Types.Single(t=>t.Name=="PrimaryElement");
        var callback=primary.Methods.Single(m=>m.Name=="OnSerializing");
        Check(callback.Body.Instructions.Count(i=>i.Operand is MethodReference m&&m.Name=="get_Temperature")==1,"native serialization getter count changed");
        var setter=primary.Methods.Single(m=>m.Name=="set_InternalTemperature");
        Check(setter.Body.Instructions.Count(i=>i.Operand is FieldReference f&&f.Name=="_Temperature")==1&&!setter.Body.Instructions.Any(i=>i.OpCode.Code is Mono.Cecil.Cil.Code.Call or Mono.Cecil.Cil.Code.Callvirt),"raw cache setter has effects");
        Type template=Type.GetType("KSerialization.SerializationTemplate, Assembly-CSharp-firstpass",true)!;
        var method=template.GetMethod("SerializeData",new[]{typeof(object),typeof(BinaryWriter)})!;
        Check(!method.IsStatic&&method.ReturnType==typeof(void)&&method.GetMethodBody()!=null,"actual outer serialization ABI changed");
        using var fp=ModuleDefinition.ReadModule(Path.Combine(libs,"Assembly-CSharp-firstpass.dll"));
        var body=fp.Types.Single(t=>t.FullName=="KSerialization.SerializationTemplate").Methods.Single(m=>m.Name=="SerializeData").Body.Instructions;
        int callbackAt=body.ToList().FindIndex(i=>i.Operand is FieldReference f&&f.Name=="onSerializing"),fieldsAt=body.ToList().FindIndex(i=>i.Operand is FieldReference f&&f.Name=="serializableFields");
        Check(callbackAt>=0&&fieldsAt>callbackAt,"native callback no longer precedes field writes");
        string root=ModAssemblyFixture.RepositoryRoot();string source=File.ReadAllText(Path.Combine(root,"ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeSerializationTemperatureCachePatch.cs"));
        string adapter=File.ReadAllText(Path.Combine(root,"ONI_Together/Multiplayer/GameBridge/Native/NativeSnapshotArtifactAdapter.cs"));
        Check(adapter.Contains("using (Harmony.NativeSerializationTemperatureCachePatch.EnterSnapshotCapture())\n                    SaveLoader.Instance.Save(temporaryPath);"),"authoritative snapshot no longer brackets original native save");
        var paths=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(p=>Path.GetFileName(p)!="ONI_Together.dll").Append(Path.Combine(libs,"Assembly-CSharp-firstpass.dll")).Append(Path.Combine(libs,"UnityEngine.CoreModule.dll")).Distinct();
        var refs=paths.Select(p=>MetadataReference.CreateFromFile(p));
        var comp=CSharpCompilation.Create("NativeCacheSave_"+Guid.NewGuid(),new[]{source,Fixture}.Select(x=>CSharpSyntaxTree.ParseText(x)),refs,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes=new MemoryStream();var result=comp.Emit(bytes);Check(result.Success,string.Join(";",result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)));
        try{Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null,null);}catch(TargetInvocationException e)when(e.InnerException!=null){throw new InvalidOperationException(e.InnerException.Message,e.InnerException);}
    }
    private static void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
    private const string Fixture="""
using System;using System.IO;using System.Reflection;using System.Linq;using System.Runtime.Serialization;using KSerialization;
namespace HarmonyLib{public class Harmony{public void Patch(MethodBase target,HarmonyMethod prefix=null,HarmonyMethod finalizer=null){}}public class HarmonyMethod{public HarmonyMethod(MethodInfo m){}}public static class AccessTools{public static FieldInfo Field(Type type,string name)=>type.GetField(name,BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);public static MethodInfo Method(Type type,string name)=>type.GetMethod(name,BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);}}
public class Building{}public class EntityPreview{}public class SimTemperatureTransfer{public float deltaKJ;}
public class FakeObject{public bool Admitted=true;}
[SerializationConfig(MemberSerialization.OptIn)]public class PrimaryElement{
 [Serialize]private float _Temperature;private float _units=1;private int diseaseID=17;private int diseaseCount=23;public static float MAX_MASS=100000;public float Mass{get=>_units;set=>_units=value;}public SimTemperatureTransfer sttOptimizationHook=new SimTemperatureTransfer{deltaKJ=19};public bool CacheUnchanged=>_units==1&&diseaseID==17&&diseaseCount==23&&sttOptimizationHook.deltaKJ==19;public FakeObject gameObject=new FakeObject();public bool Preview,Building=true;public float Fresh=310;public int Queries;public System.Action Nested;public Exception Failure;
 public float InternalTemperature{get=>_Temperature;set=>_Temperature=value;}
 public T GetComponent<T>() where T:class=>typeof(T)==typeof(global::Building)&&Building?new Building() as T:typeof(T)==typeof(EntityPreview)&&Preview?new EntityPreview() as T:null;
 [OnSerializing]private void OnSerializing(){Queries++;_Temperature=Fresh;diseaseID=0;diseaseCount=0;sttOptimizationHook.deltaKJ=42;Nested?.Invoke();if(Failure!=null)throw Failure;}
}
namespace ONI_Together.Multiplayer.Common.Protocol{public enum CommandScope{Building}}
namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation{public static class CanonicalSessionWindow{public static bool IsOpen=true;}}
namespace ONI_Together.Multiplayer.GameBridge.Native{public static class NativeWorldReloadWindow{public static bool IsOpen;}}
namespace ONI_Together.Multiplayer.GameBridge.Native.World{public static class NativeWorldProposalTargetCapture{public static bool IsInstalled=true;public static bool TryCapture(FakeObject obj,ONI_Together.Multiplayer.Common.Protocol.CommandScope scope,out object target){target=null;return obj.Admitted;}}}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony{public static class NativeHarmonyBootstrap{public static bool Terminal;public static bool TerminalWorldBlocksSimulation()=>Terminal;}public class NativeHarmonyTargetCatalog{public MethodInfo Get(string key)=>typeof(SerializationTemplate).GetMethod("SerializeData");}}
public static class Probe{
 static void Check(bool value,string message){if(!value)throw new Exception(message);}
 static byte[] Save(PrimaryElement p,bool protect=true){
  var template=new SerializationTemplate(typeof(PrimaryElement));ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeSerializationTemperatureCachePatch.CacheState state=null;
  if(protect)ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeSerializationTemperatureCachePatch.Prefix(p,out state);
  Exception error=null;using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
  try{template.SerializeData(p,writer);}catch(Exception cause){error=cause;}
  finally{if(protect){var returned=ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeSerializationTemperatureCachePatch.Finalizer(error,state);Check(ReferenceEquals(returned,error),"serialization exception identity changed");}}
  if(error!=null)throw error;return stream.ToArray();
 }
 public static void Run(){
  var host=new PrimaryElement{InternalTemperature=271.620605f,Fresh=271.726624f};var client=new PrimaryElement{InternalTemperature=host.InternalTemperature,Fresh=host.Fresh};
  var item=new PrimaryElement{InternalTemperature=280,Building=false};using(ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeSerializationTemperatureCachePatch.EnterSnapshotCapture()){Save(item);Check(item.InternalTemperature==280&&item.CacheUnchanged,"snapshot mutated a nonbuilding thermal object");}
  var native=new PrimaryElement{InternalTemperature=host.InternalTemperature,Fresh=host.Fresh};var bytes=Save(host);var original=Save(native,false);
  Check(bytes.SequenceEqual(original)&&bytes.Length==4&&BitConverter.ToSingle(bytes,0)==host.Fresh,"saved bytes lost the original fresh native temperature");
  Check(host.CacheUnchanged,"save changed live disease or energy cache");Check(host.InternalTemperature==client.InternalTemperature&&host.Queries==1&&native.Queries==1,"ordinary Host save changed live peer cache or query count");
  Save(host);Check(host.Queries==2&&host.InternalTemperature==client.InternalTemperature,"autosave-equivalent repeated outer call drifted cache");
  // The original subsequent thermal submission sees the synchronized cache without an extra query.
  Check(BitConverter.SingleToInt32Bits(host.InternalTemperature)==BitConverter.SingleToInt32Bits(client.InternalTemperature),"deferred dirty thermal input differs");
  host.Nested=()=>{host.Nested=null;var inside=Save(host);Check(BitConverter.ToSingle(inside,0)==host.Fresh&&host.InternalTemperature==host.Fresh,"inner serialization failed to restore its own entry cache");};Save(host);Check(host.InternalTemperature==client.InternalTemperature,"nested same-target outer cache not restored");
  var cause=new ApplicationException("native callback failure");host.Failure=cause;try{Save(host);throw new Exception("expected callback exception");}catch(TargetInvocationException e){Check(ReferenceEquals(e.InnerException,cause),"native callback cause changed");}host.Failure=null;Check(host.InternalTemperature==client.InternalTemperature,"exception left refreshed live cache");
  using(ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeSerializationTemperatureCachePatch.EnterSnapshotCapture()){
   Save(host);Check(host.CacheUnchanged,"snapshot changed live disease or energy cache");Check(host.InternalTemperature==client.InternalTemperature,"authoritative snapshot changed live Host cache");
   var loadedClient=new PrimaryElement{InternalTemperature=BitConverter.ToSingle(Save(host),0)};Check(loadedClient.InternalTemperature==host.Fresh&&host.InternalTemperature==client.InternalTemperature,"snapshot lost fresh save bytes or mutated live Host cache");
   using(ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeSerializationTemperatureCachePatch.EnterSnapshotCapture()){host.InternalTemperature=290;Save(host);Check(host.InternalTemperature==290,"nested snapshot changed live cache");}host.InternalTemperature=291;Save(host);Check(host.InternalTemperature==291,"outer snapshot changed live cache");
  }
  var invalid=new PrimaryElement{Mass=PrimaryElement.MAX_MASS+1};using(ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeSerializationTemperatureCachePatch.EnterSnapshotCapture()){try{Save(invalid);throw new Exception("invalid snapshot mass accepted");}catch(InvalidOperationException){Check(invalid.Queries==0,"mass rejected after native serialization effects");}}
  host.InternalTemperature=292;Save(host);Check(host.InternalTemperature==292,"snapshot exclusion leaked into normal save");
  foreach(string gate in new[]{"sp","load","terminal","unadmitted","preview","nonbuilding","uninstalled"}){
   host.InternalTemperature=293;ONI_Together.Multiplayer.GameBridge.Native.Simulation.CanonicalSessionWindow.IsOpen=gate!="sp";ONI_Together.Multiplayer.GameBridge.Native.NativeWorldReloadWindow.IsOpen=gate=="load";ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyBootstrap.Terminal=gate=="terminal";host.gameObject.Admitted=gate!="unadmitted";host.Preview=gate=="preview";host.Building=gate!="nonbuilding";ONI_Together.Multiplayer.GameBridge.Native.World.NativeWorldProposalTargetCapture.IsInstalled=gate!="uninstalled";Save(host);Check(host.InternalTemperature==host.Fresh,"native passthrough changed for "+gate);
  }
  ONI_Together.Multiplayer.GameBridge.Native.World.NativeWorldProposalTargetCapture.IsInstalled=true;ONI_Together.Multiplayer.GameBridge.Native.Simulation.CanonicalSessionWindow.IsOpen=true;ONI_Together.Multiplayer.GameBridge.Native.NativeWorldReloadWindow.IsOpen=false;ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyBootstrap.Terminal=false;host.Building=true;host.Preview=false;host.gameObject.Admitted=true;
  using(ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeSerializationTemperatureCachePatch.EnterSnapshotCapture()){host.Failure=cause;try{Save(host);}catch(TargetInvocationException){}host.Failure=null;}
  host.InternalTemperature=294;Save(host);Check(host.InternalTemperature==294,"exceptional snapshot capture leaked its thread scope");
 }
}
""";
}
