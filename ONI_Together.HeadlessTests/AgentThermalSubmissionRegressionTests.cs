using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;
internal static class AgentThermalSubmissionRegressionTests
{
    internal static void Verify()
    {
        string libs = ModAssemblyFixture.ResolveGameLibs();
        using var game = ModuleDefinition.ReadModule(Path.Combine(libs, "Assembly-CSharp.dll"));
        var method = game.Types.Single(t => t.Name == "StructureTemperatureComponents").Methods.Single(m => m.Name == "UpdateSimState");
        Check(method.IsStatic && method.IsPrivate && method.HasBody && !method.IsPInvokeImpl && !method.IsInternalCall
            && method.ReturnType.FullName == "System.Void" && method.Parameters.Single().ParameterType.FullName == "StructureTemperaturePayload&", "actual exact original target shape");
        var payload = game.Types.Single(t => t.Name == "StructureTemperaturePayload");
        Check(payload.IsValueType && new[] { "primaryElementBacking", "simHandleCopy", "enabled", "bypass", "overrideExtents", "overriddenExtents", "pendingEnergyModifications", "maxTemperature", "isActiveStatusItemSet", "building" }.All(n => payload.Fields.Any(f => f.Name == n)), "cached payload field ABI");
        Check(game.Types.Single(t => t.Name == "PrimaryElement").Fields.Any(f => f.Name == "_Temperature"), "cached primary temperature field");
        string source = File.ReadAllText(Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/DebugTools/AgentControl/AgentThermalSubmissionTrace.cs"));
        Check(!CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().Any(), "Release diagnostic leak");
        string json = Path.Combine(libs, "Newtonsoft.Json.dll"); Assembly.LoadFrom(json);
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Append(json).Distinct().Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("ThermalSubmission_" + Guid.NewGuid(), new[] { source, Fixture }.Select(s => CSharpSyntaxTree.ParseText(s, new CSharpParseOptions(preprocessorSymbols: new[] { "DEBUG" }))), refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var emitted = compilation.Emit(bytes);
        Check(emitted.Success, string.Join(";", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null) { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
    }
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private const string Fixture = """
using System; using System.Reflection; using Newtonsoft.Json.Linq;
namespace HarmonyLib { public class Harmony {public void Patch(MethodBase m,HarmonyMethod prefix=null,HarmonyMethod finalizer=null){}} public class HarmonyMethod {public HarmonyMethod(Type t,string n){}} public static class AccessTools {public static MethodInfo Method(Type t,string n,Type[] p)=>t.GetMethod(n,BindingFlags.NonPublic|BindingFlags.Static,null,p,null);} }
public class Building { public object gameObject=new object(); }
public class PrimaryElement { private float _Temperature=290f; public int ElementID=171; public float Temperature=>throw new Exception("thermal getter called"); }
public struct Extents {public int x,y,width,height;}
public struct StructureTemperaturePayload {public int simHandleCopy; public bool enabled,bypass,overrideExtents,isActiveStatusItemSet;public Extents overriddenExtents;public float pendingEnergyModifications,maxTemperature;public Building building; private PrimaryElement primaryElementBacking;public static StructureTemperaturePayload Make()=>new StructureTemperaturePayload{simHandleCopy=44,building=new Building(),enabled=true,maxTemperature=1000,primaryElementBacking=new PrimaryElement()}; }
public class StructureTemperatureComponents {private static void UpdateSimState(ref StructureTemperaturePayload payload){payload.pendingEnergyModifications+=1;}}
namespace ONI_Together.DebugTools.AgentControl {internal static class AgentElementChunkIdentity {internal static bool Fail;
 internal static JObject Identity(object obj,JArray unavailable){if(Fail)throw new Exception("read failure");return new JObject{["savedInstanceId"]=123,["prefabTag"]="Generator"};}
 internal static object Read(object obj,Type t,string n,JArray unavailable)=>t.GetField(n,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).GetValue(obj);
 internal static void Stamp(JObject row){row["generation"]=1;row["tick"]=20376;row["window"]="execution";}
}}
public static class Probe {
 static Type T=typeof(ONI_Together.DebugTools.AgentControl.AgentThermalSubmissionTrace);static MethodInfo P=T.GetMethod("Prefix",BindingFlags.Static|BindingFlags.NonPublic),F=T.GetMethod("Finalizer",BindingFlags.Static|BindingFlags.NonPublic);
 static void Check(bool ok,string why){if(!ok)throw new Exception(why);}static object Enter(StructureTemperaturePayload p){object[] args={p,null};P.Invoke(null,args);return args[1];}
 static long? Id=>ONI_Together.DebugTools.AgentControl.AgentThermalSubmissionTrace.ActiveContextId;
 public static void Run(){var h=ONI_Together.DebugTools.AgentControl.AgentThermalSubmissionTrace.CaptureAndReset();ONI_Together.DebugTools.AgentControl.AgentThermalSubmissionTrace.Install(new HarmonyLib.Harmony());
 var p=StructureTemperaturePayload.Make();ONI_Together.DebugTools.AgentControl.AgentThermalSubmissionTrace.Reset(false);var off=Enter(p);Check(off==null&&Id==null,"disabled scope active");
 ONI_Together.DebugTools.AgentControl.AgentThermalSubmissionTrace.Reset(true);var a=Enter(p);long? first=Id;Check(first.HasValue,"exact payload context missing");var b=Enter(p);Check(Id!=first,"nested invocation overwritten");
 var cause=new Exception("original failure");Check(ReferenceEquals(F.Invoke(null,new object[]{cause,b}),cause)&&Id==first,"nested original exception or previous context changed");F.Invoke(null,new object[]{null,a});Check(Id==null,"scope leaked");
 h=ONI_Together.DebugTools.AgentControl.AgentThermalSubmissionTrace.CaptureAndReset();Check((int)h["events"][0]["owner"]["savedInstanceId"]==123&&(int)h["events"][0]["rawSimHandle"]==44,"exact owner link lost");Check((string)h["events"][0]["primaryCachedTemperature"]["float32Bits"]=="43910000","cached temp read changed");Check(p.pendingEnergyModifications==0,"observer wrote original payload");
 ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.Fail=true;var failed=Enter(p);Check(Id==null,"read failure linked stale owner");var original=typeof(StructureTemperatureComponents).GetMethod("UpdateSimState",BindingFlags.NonPublic|BindingFlags.Static);object[] originalArgs={p};original.Invoke(null,originalArgs);Check(((StructureTemperaturePayload)originalArgs[0]).pendingEnergyModifications==1,"diagnostic failure blocked native original");Check(ReferenceEquals(F.Invoke(null,new object[]{cause,failed}),cause)&&Id==null,"failure cleanup changed exception");
 h=ONI_Together.DebugTools.AgentControl.AgentThermalSubmissionTrace.CaptureAndReset();Check((long)h["errorCount"]==1&&(long)h["dropped"]==1,"read error hidden");ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.Fail=false;
 for(int i=0;i<20;i++){var state=Enter(p);F.Invoke(null,new object[]{null,state});}h=ONI_Together.DebugTools.AgentControl.AgentThermalSubmissionTrace.CaptureAndReset();Check((long)h["observed"]==20&&(long)h["dropped"]==4&&(int)h["bytes"]<=16384,"bounded context overflow hidden");Check(Id==null,"overflow leaked context");
 }
}
""";
}
