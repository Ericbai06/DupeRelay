using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class DesyncMessagesRegressionTests
{
    internal static void Verify()
    {
        string source = File.ReadAllText(Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/DebugTools/AgentControl/AgentDesyncMessages.cs"));
        string fixture = """
            using System;
            using System.Reflection;
            using System.Runtime.InteropServices;
            using Newtonsoft.Json.Linq;
            namespace HarmonyLib {
                public class Harmony {public void Patch(MethodBase method,HarmonyMethod prefix=null,HarmonyMethod finalizer=null) {}}
                public class HarmonyMethod {public HarmonyMethod(Type type,string name) {}}
            }
            public static class SimMessages {
                public static void ModifyCell(int gameCell,float mass,int sim_handle) {}
                public static void SetElementChunkData(int sim_handle,float temperature,float heat_capacity) {}
                public static void Generic<T>(T item) {}
                [DllImport("nonexistent")] public static extern void Native(int value);
            }
            namespace ONI_Together.DebugTools.AgentControl {
                internal static class AgentThermalWriterTrace {
                    internal static void Install(HarmonyLib.Harmony harmony) {}
                    internal static void Reset(bool enabled) {}
                    internal static JObject CaptureAndReset()=>new JObject();
                }
                internal static class AgentThermalSubmissionTrace {
                    internal static long? ActiveContextId=>null;
                    internal static void Install(HarmonyLib.Harmony harmony) {}
                    internal static void Reset(bool enabled) {}
                    internal static JObject CaptureAndReset()=>new JObject();
                }
                internal static class AgentNavigationDecisionTrace {
                    internal static void Install(HarmonyLib.Harmony harmony) {}
                    internal static void Reset(bool enabled) {}
                    internal static JObject CaptureAndReset()=>new JObject();
                }
                internal static class AgentElementChunkIdentity {
                    internal static void Install(HarmonyLib.Harmony harmony) {}
                    internal static void Reset(bool enabled) {}
                    internal static void BeginTick(long generation,long tick) {}
                    internal static JObject CaptureAndReset()=>new JObject();
                    internal static JObject Capture(int handle)=>new JObject { ["largeDiagnosticView"]=new string('x',12000) };
                }
                public static class Probe {
                    static void Check(bool ok,string why) {if(!ok) throw new Exception(why);}
                    static MethodInfo target=typeof(SimMessages).GetMethod("ModifyCell");
                    static MethodInfo prefix=typeof(AgentDesyncMessages).GetMethod("ObservePrefix",BindingFlags.Static|BindingFlags.NonPublic);
                    static void Submit(float mass=1) {prefix.Invoke(null,new object[]{target,new object[]{17,mass,42}});}
                    public static void Run() {
                        Check(AgentDesyncMessages.CanObserve(target),"managed target rejected");
                        Check(!AgentDesyncMessages.CanObserve(typeof(SimMessages).GetMethod("Native")),"native target accepted");
                        Check(!AgentDesyncMessages.CanObserve(typeof(SimMessages).GetMethod("Generic")),"generic target accepted");
                        AgentDesyncMessages.Install(new HarmonyLib.Harmony());
                        AgentDesyncMessages.Reset(false); Submit();
                        Check((long)AgentDesyncMessages.CaptureAndReset()["observedCount"]==0,"disabled capture active");
                        AgentDesyncMessages.Reset(true); Submit();
                        AgentDesyncMessages.BeginTick(3,5);
                        Submit(BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)));
                        Submit(BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00001)));
                        var first=AgentDesyncMessages.CaptureAndReset();
                        Check((string)first["events"][0]["phase"]=="outsideExecution","outside events discarded or relabeled");
                        Check((long)first["events"][0]["tick"]==-1,"unstamped event given execution tick");
                        Check((long)first["events"][1]["tick"]==5,"execution coordinate lost");
                        Check((string)first["events"][1]["args"]["mass"]["float32Bits"]=="80000000","signed zero lost");
                        Check((string)first["events"][2]["args"]["mass"]["float32Bits"]=="7fc00001","NaN payload lost");
                        Check(!(bool)first["events"][1]["args"]["sim_handle"]["crossPeerComparable"],"local handle promoted to stable identity");
                        Check(first["events"][1]["stablePrefabId"].Type==JTokenType.Null,"invented stable identity");
                        Submit(); var outside=AgentDesyncMessages.CaptureAndReset();
                        Check((string)outside["events"][0]["phase"]=="outsideExecution","capture did not close window");
                        AgentDesyncMessages.BeginTick(3,6);
                        for(int i=0;i<AgentDesyncMessages.EventLimit+50;i++) Submit();
                        var capped=AgentDesyncMessages.CaptureAndReset();
                        Check((long)capped["observedCount"]==AgentDesyncMessages.EventLimit+50,"true input count lost");
                        Check((long)capped["dropped"]>0,"saturation hidden");
                        Check((int)capped["encodedEventAndSourceBytes"]<=AgentDesyncMessages.ByteLimit,"byte bound violated");
                        Check(((JArray)capped["sources"]).Count==1,"repeated stack not interned");
                        Check((long)capped["cellCounts"]["17"]==AgentDesyncMessages.EventLimit+50,"dropped call cell counts lost");
                        AgentDesyncMessages.BeginTick(3,7);
                        for(int i=0;i<AgentDesyncMessages.EventLimit+50;i++) Submit(i==AgentDesyncMessages.EventLimit+49 ? 2 : 1);
                        var altered=AgentDesyncMessages.CaptureAndReset();
                        Check((string)capped["inputProjectionSequenceHash"]!=(string)altered["inputProjectionSequenceHash"],"dropped argument invisible to sequence hash");
                        Check(((JArray)first["events"]).Count==3,"captured payload mutated after reset");
                        Check((string)first["compactInputs"]["events"][1]["args"]["mass"]["float32Bits"]=="80000000","compact bits differ");
                        Check((long)first["compactInputs"]["events"][0]["tick"]==-1 && (string)first["compactInputs"]["events"][0]["phase"]=="outsideExecution","compact restamped outside input");
                        Check((long)capped["compactInputs"]["dropped"]==50 && ((JArray)capped["compactInputs"]["events"]).Count==128,"compact count overflow hidden");
                        Check((int)capped["compactInputs"]["bytes"]<=AgentDesyncMessages.CompactByteLimit,"compact byte cap");
                        AgentDesyncMessages.BeginTick(3,8);
                        var chunk=typeof(SimMessages).GetMethod("SetElementChunkData");
                        for(int i=0;i<47;i++)prefix.Invoke(null,new object[]{chunk,new object[]{42,1f,2f}});
                        var heat=AgentDesyncMessages.CaptureAndReset();
                        Check((long)heat["dropped"]>0,"heavy row setup did not saturate old budget");
                        Check((long)heat["compactInputs"]["dropped"]==0 && ((JArray)heat["compactInputs"]["events"]).Count==47,"47-row critical heat stream lost to old budget");
                        Check((long)heat["compactInputs"]["events"][46]["ordinal"]==47,"original ordinal lost");
                        Check(!(bool)heat["compactInputs"]["events"][46]["args"]["sim_handle"]["crossPeerComparable"],"compact local id promoted");
                        Check((long)AgentDesyncMessages.CaptureAndReset()["observedCount"]==0,"batch reset failed");
                    }
                }
            }
            """;
        string json = Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Newtonsoft.Json.dll");
        Assembly.LoadFrom(json);
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Append(json).Distinct();
        var compilation = CSharpCompilation.Create("DesyncMessages_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(preprocessorSymbols: ["DEBUG"])), CSharpSyntaxTree.ParseText(fixture)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        Assembly compiled = Assembly.Load(bytes.ToArray());
        compiled.GetType("ONI_Together.DebugTools.AgentControl.Probe")!.GetMethod("Run")!.Invoke(null, null);
        var targets = (HashSet<string>)compiled.GetType("ONI_Together.DebugTools.AgentControl.AgentDesyncMessages")!
            .GetField("Targets", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        using var game = Mono.Cecil.AssemblyDefinition.ReadAssembly(Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        var methods = game.MainModule.Types.Single(type => type.Name == "SimMessages").Methods.Where(method => targets.Contains(method.Name)).ToArray();
        if (!targets.SetEquals(methods.Select(method => method.Name)) || methods.Any(method => !method.HasBody || method.HasGenericParameters
            || method.IsPInvokeImpl || method.IsInternalCall || method.Parameters.Any(parameter => parameter.ParameterType.IsPointer || parameter.ParameterType.IsByReference)))
            throw new InvalidOperationException("installed game SimMessages ABI has an unsafe or empty target set");
    }
}
