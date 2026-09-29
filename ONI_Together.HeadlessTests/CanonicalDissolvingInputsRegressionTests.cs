using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalDissolvingInputsRegressionTests
{
    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        string fixture = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Reflection;
            using System.Reflection.Emit;
            using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
            using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
            namespace UnityEngine {public static class Time {public static float frameDt;public static float deltaTime=>frameDt;}}
            public class KPrefabID {public int InstanceID;public bool conflicted;}
            public class KPrefabIDTracker {
                static KPrefabIDTracker singleton=new();public static KPrefabIDTracker Get()=>singleton;
                public Dictionary<int,KPrefabID> entries=new();public KPrefabID GetInstance(int id)=>entries.TryGetValue(id,out var p)?p:null;
            }
            public class DissolvingElementDiseaseEmitter {
                public KPrefabID prefab;public bool isActiveAndEnabled=true;public float mass=300,accumulated;public int calls;
                public List<float> bubbles=new();public T GetComponent<T>()where T:class=>prefab as T;
                public void Update(){if(CanonicalDissolvingInputs.AllowRenderUpdate())MakeDiseaseAndBubbles();}
                public void MakeDiseaseAndBubbles(){
                    calls++;float dt=CanonicalDissolvingInputs.DeltaTime();if(dt==0)return;
                    float loss=.0001f*Math.Clamp(mass,200f,1000f)*dt;
                    accumulated+=loss;if(accumulated>=.1f){mass-=accumulated;bubbles.Add(accumulated*.5f);accumulated=0;}
                }
            }
            namespace HarmonyLib {
                public class CodeInstruction {
                    public OpCode opcode;public object operand;
                    public CodeInstruction(OpCode code,object arg=null){opcode=code;operand=arg;}
                    public bool Calls(MethodInfo m)=>opcode==OpCodes.Call && Equals(operand,m);
                }
                public static class AccessTools {
                    public static MethodInfo Method(Type t,string name)=>t.GetMethod(name,BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                    public static MethodInfo PropertyGetter(Type t,string name)=>t.GetProperty(name).GetMethod;
                }
                public static class PatchProcessor {
                    public static List<CodeInstruction> GetOriginalInstructions(MethodInfo method)=>new(){
                        new(OpCodes.Call,AccessTools.PropertyGetter(typeof(UnityEngine.Time),"deltaTime")),
                        new(OpCodes.Call,AccessTools.PropertyGetter(typeof(UnityEngine.Time),"deltaTime"))};
                }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
                public static class CanonicalSessionWindow {public static bool IsOpen;}
                public static class Probe {
                    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
                    static DissolvingElementDiseaseEmitter Make(int id){
                        var p=new KPrefabID{InstanceID=id};KPrefabIDTracker.Get().entries[id]=p;
                        var e=new DissolvingElementDiseaseEmitter{prefab=p};CanonicalDissolvingInputs.Register(e);return e;
                    }
                    static (int,float[]) Run(int renders,bool reverse){
                        CanonicalDissolvingInputs.ResetWorld();CanonicalSessionWindow.IsOpen=true;
                        DissolvingElementDiseaseEmitter a,b;
                        if(reverse){b=Make(200);a=Make(100);}else{a=Make(100);b=Make(200);}
                        var order=new List<int>();
                        for(int step=0;step<1500;step++){
                            UnityEngine.Time.frameDt=(step%5+1)*.013f;
                            for(int r=0;r<renders;r++){a.Update();b.Update();}
                            CanonicalDissolvingInputs.Drive(1f/60f,e=>{order.Add(e.prefab.InstanceID);e.MakeDiseaseAndBubbles();});
                        }
                        Check(a.calls==1500 && b.calls==1500,"render calls advanced dissolution");
                        Check(order.Take(4).SequenceEqual(new[]{100,200,100,200}),"spawn order leaked into driver order");
                        return(BitConverter.SingleToInt32Bits(a.mass),a.bubbles.ToArray());
                    }
                    public static void Run(){
                        var a=Run(0,false);foreach(int frames in new[]{1,7,19}){var b=Run(frames,true);
                            Check(a.Item1==b.Item1 && a.Item2.SequenceEqual(b.Item2),"mass or bubble emissions depend on render cadence");}
                        CanonicalDissolvingInputs.ResetWorld();var first=Make(1);var second=Make(2);var seen=new List<int>();
                        CanonicalDissolvingInputs.Drive(.1f,e=>{seen.Add(e.prefab.InstanceID);if(e==first){CanonicalDissolvingInputs.Remove(second);Make(3);}});
                        Check(seen.SequenceEqual(new[]{1}),"removed emitter ran or newborn entered a mid-pass roster");
                        seen.Clear();first.isActiveAndEnabled=false;
                        CanonicalDissolvingInputs.Drive(.1f,e=>seen.Add(e.prefab.InstanceID));Check(seen.SequenceEqual(new[]{3}),"disabled emitter ran or newborn was lost");
                        UnityEngine.Time.frameDt=.37f;
                        try{CanonicalDissolvingInputs.Drive(.1f,e=>throw new ApplicationException());}catch(ApplicationException){}
                        Check(CanonicalDissolvingInputs.DeltaTime()==.37f,"exception leaked the canonical delta");
                        CanonicalSessionWindow.IsOpen=false;Check(CanonicalDissolvingInputs.AllowRenderUpdate(),"single-player update blocked");
                        CanonicalDissolvingInputs.ResetWorld();seen.Clear();CanonicalDissolvingInputs.Drive(.1f,e=>seen.Add(1));Check(seen.Count==0,"old world emitter survived");
                        var target=typeof(DissolvingElementDiseaseEmitter).GetMethod("MakeDiseaseAndBubbles");
                        Check(NativeDissolvingDeltaPatch.TargetMethod(target)==target,"valid target rejected");
                        var original=HarmonyLib.AccessTools.PropertyGetter(typeof(UnityEngine.Time),"deltaTime");
                        var replacement=HarmonyLib.AccessTools.Method(typeof(CanonicalDissolvingInputs),"DeltaTime");
                        var source=HarmonyLib.PatchProcessor.GetOriginalInstructions(target);source.Insert(1,new HarmonyLib.CodeInstruction(OpCodes.Nop));
                        var rewritten=NativeDissolvingDeltaPatch.Transpiler(source).ToArray();
                        Check(rewritten.Count(i=>i.Calls(replacement))==2 && rewritten[1].opcode==OpCodes.Nop,"delta rewrite changed the wrong instructions");
                        bool failed=false;try{NativeDissolvingDeltaPatch.Transpiler(new[]{new HarmonyLib.CodeInstruction(OpCodes.Call,original)}).ToArray();}catch(InvalidOperationException){failed=true;}
                        Check(failed,"partial delta rewrite was accepted");
                    }
                }
            }
            """;
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("DissolvingInputs_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Simulation/CanonicalDissolvingInputs.cs"))),
             CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Harmony/NativeDissolvingDeltaPatch.cs"))),
             CSharpSyntaxTree.ParseText(fixture)], trusted.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("ONI_Together.Multiplayer.GameBridge.Native.Simulation.Probe")!
            .GetMethod("Run")!.Invoke(null,null);
    }
}
