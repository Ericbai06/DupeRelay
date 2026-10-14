using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;

internal static class NativeThermalObjectObservationTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS stable thermal identities, float bits, pure census and native writeback audit"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL thermal observation: " + error); return 1; }
    }

    internal static void Verify()
    {
        string source = File.ReadAllText(Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/NativeThermalObjectObservation.cs"));
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("ThermalCensus_" + Guid.NewGuid(),
            new[] { source, Fixture }.Select(text => CSharpSyntaxTree.ParseText(text)), refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        using var bytes = new MemoryStream();
        var emitted = compilation.Emit(bytes);
        Check(emitted.Success, string.Join(";", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }

        using var game = ModuleDefinition.ReadModule(Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        var transfer = game.Types.Single(type => type.Name == "SimTemperatureTransfer");
        var setter = transfer.Methods.Single(method => method.Name == "OnSetTemperature");
        var instructions = setter.Body.Instructions;
        Check(instructions.Any(i => i.Operand is MethodReference m && m.Name == "set_InternalTemperature"), "setter stopped updating managed temperature");
        Check(instructions.Any(i => i.Operand is MethodReference m && m.Name == "SetElementChunkData"), "setter stopped sending native chunk message");
        Check(instructions.Any(i => i.Operand is FieldReference f && f.Name == "temperature"), "setter stopped updating temperature readback");
        Check(!instructions.Any(i => i.Operand is FieldReference f && f.Name == "deltaKJ"), "native delta setter assumption must be re-audited");
        var getter = transfer.Methods.Single(method => method.Name == "OnGetTemperature");
        Check(getter.Body.Instructions.Any(i => i.OpCode.Code == Mono.Cecil.Cil.Code.Stfld
            && i.Operand is FieldReference f && f.Name == "deltaKJ"), "thermal getter side-effect changed; audit census contract");
    }
    private static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }

    private const string Fixture = """
using System; using System.Collections.Generic; using System.Linq; using System.Reflection; using System.IO;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
namespace HarmonyLib {
 public class Harmony { public void Patch(MethodBase method,HarmonyMethod prefix=null,HarmonyMethod postfix=null){} }
 public class HarmonyMethod { public HarmonyMethod(Type type,string method){} }
 public static class AccessTools {
  public static FieldInfo Field(Type type,string name)=>type.GetField(name,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static);
  public static MethodInfo DeclaredMethod(Type type,string name)=>type.GetMethod(name,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static);
  public static MethodInfo Method(Type type,string name,Type[] args=null)=>DeclaredMethod(type,name);
 }
}
namespace ONI_Together.Multiplayer.Common.Protocol { public class ImmutablePayload {public byte[] Bytes; public ImmutablePayload(byte[] bytes){Bytes=bytes;}} }
namespace ONI_Together.Multiplayer.GameBridge.Simulation { public interface IReadOnlyStateHashContributor {string ContributorId{get;} ONI_Together.Multiplayer.Common.Protocol.ImmutablePayload CaptureCanonicalState();} }
namespace ONI_Together.Multiplayer.GameBridge.Native {public class NativeIdentity {public long NetId,LifecycleRevision;} }
public class PrimaryElement {
 public NativeIdentity Identity; public SimTemperatureTransfer Transfer;
 public int ElementID=171; public float Mass=10,InternalTemperature=293;
 public float Temperature {get {throw new Exception("read side effect invoked");}}
 public T GetComponent<T>() where T:class => (typeof(T)==typeof(NativeIdentity)?(object)Identity:Transfer) as T;
 private void OnSpawn(){} private void OnCleanUp(){}
}
public class SimTemperatureTransfer { public float deltaKJ=5,SurfaceArea=1,Thickness=2,GroundTransferScale=3; public int SimHandle; public bool enabled=true; public static void ClearInstanceMap(){} }
public enum SimMessageHashes { PrepareGameData }
public unsafe static class Sim {
 public struct ElementChunkInfo {public float temperature,deltaKJ;}
 public struct GameDataUpdate {public ElementChunkInfo* elementChunkInfos; public int numElementChunkInfos;}
 public static bool IsValidHandle(int handle)=>handle>=0;
 public static int GetHandleIndex(int handle)=>handle;
 public static IntPtr HandleMessage(SimMessageHashes id,int n,byte[] data)=>IntPtr.Zero;
}
public unsafe class Game {public static Game Instance=new Game(); public Data simData;public struct Data {public Sim.ElementChunkInfo* elementChunks;} }
public unsafe static class Probe {
 static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
 static MethodInfo Method(string name)=>typeof(NativeThermalObjectObservation).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Static);
 static NativeThermalRow Row(long id,long revision,float t)=>new NativeThermalRow(id,revision,171,10,t,true,true,true,1,2,3,5,290,4);
 static byte[] Hash(params NativeThermalRow[] rows)=>new NativeThermalCensus(rows,0).Digest();
 public static void Run(){
  Check(Hash(Row(2,1,293),Row(1,1,290)).SequenceEqual(Hash(Row(1,1,290),Row(2,1,293))),"source enumeration changed thermal digest");
  Check(!Hash(Row(1,1,293)).SequenceEqual(Hash(Row(1,2,293))),"lifecycle revision ignored");
  float next=BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(293f)+1);
  Check(!Hash(Row(1,1,293)).SequenceEqual(Hash(Row(1,1,next))),"one ULP thermal change lost");
  Check(!Hash(Row(1,1,0f)).SequenceEqual(Hash(Row(1,1,BitConverter.Int32BitsToSingle(unchecked((int)0x80000000))))),"signed zero bits lost");
  bool duplicate=false;try{Hash(Row(1,1,293),Row(1,2,293));}catch(InvalidOperationException){duplicate=true;}Check(duplicate,"duplicate canonical identity accepted");
  Check(!NativeThermalCensus.SupportsVerifiedNativeCorrection && NativeThermalCensus.CorrectionFallbackReason.Contains("Full snapshot"),"unvalidated correction enabled");
  Method("Reset").Invoke(null,null);
  var p=new PrimaryElement{Identity=new NativeIdentity{NetId=42,LifecycleRevision=2},Transfer=new SimTemperatureTransfer{SimHandle=0}};
  Method("Spawned").Invoke(null,new object[]{p});
  bool unavailable=false;try{NativeThermalObjectObservation.Capture();}catch(InvalidOperationException){unavailable=true;}Check(unavailable,"unavailable readback became success");
  var report=new NativeThermalObjectObservation().CaptureCanonicalState();
  using(var reader=new BinaryReader(new MemoryStream(report.Bytes))){Check(reader.ReadInt32()==1&&!reader.ReadBoolean(),"failed observation lacks availability flag");Check(reader.ReadString().Contains("unavailable"),"failed observation lacks reason");Check(reader.ReadInt32()==1&&reader.ReadInt32()==-1,"failed observation coverage hidden");}
  Sim.ElementChunkInfo* native=stackalloc Sim.ElementChunkInfo[2]; native[0].temperature=290;native[0].deltaKJ=7;native[1]=native[0];
  Game.Instance.simData.elementChunks=native;
  Sim.GameDataUpdate update=new Sim.GameDataUpdate{elementChunkInfos=native,numElementChunkInfos=2};
  Method("Readback").Invoke(null,new object[]{SimMessageHashes.PrepareGameData,(IntPtr)(&update)});
  byte[] before=NativeThermalObjectObservation.Capture().Digest();
  Check(p.Transfer.deltaKJ==5&&native[0].deltaKJ==7&&p.InternalTemperature==293,"capture mutated thermal state");
  p.Transfer.SimHandle=1;Check(before.SequenceEqual(NativeThermalObjectObservation.Capture().Digest()),"local handle used as identity");
  native[1].deltaKJ=8;Check(!before.SequenceEqual(NativeThermalObjectObservation.Capture().Digest()),"readback delta ignored");
  var unkeyed=new PrimaryElement();Method("Spawned").Invoke(null,new object[]{unkeyed});Check(NativeThermalObjectObservation.Capture().UnkeyedCount==1,"unkeyed coverage hidden");
  Method("Removed").Invoke(null,new object[]{p});Check(NativeThermalObjectObservation.Capture().Rows.Count==0,"retired entity retained");
  Method("Reset").Invoke(null,null);
 }
}
""";
}
