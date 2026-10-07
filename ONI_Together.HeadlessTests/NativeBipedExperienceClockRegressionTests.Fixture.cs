namespace ONI_Together.HeadlessTests;

internal static partial class NativeBipedExperienceClockRegressionTests
{
    private const string Fixture = """
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
public sealed class GameClock {
    public static GameClock Instance=new GameClock(); public float Time;
    public float GetTime()=>Time;
}
public sealed class BipedTransitionLayer {
    public float startTime;
    public void BeginTransition() {}
    public void EndTransition() {}
}
namespace UnityEngine { public static class Time {public static float Value;public static float time=>Value;public static float timeSinceLevelLoad=>Value;}}
namespace HarmonyLib {
    public sealed class CodeInstruction {
        public OpCode opcode;public object operand;
        public readonly List<Label> labels=new List<Label>(); public readonly List<int> blocks=new List<int>();
        public CodeInstruction(OpCode opcode,object operand=null) {this.opcode=opcode;this.operand=operand;}
    }
    public static class AccessTools {
        public static MethodInfo PropertyGetter(Type type,string name)=>type.GetProperty(name,BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).GetMethod;
        public static MethodInfo Method(Type type,string name)=>type.GetMethod(name,BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
        public static FieldInfo Field(Type type,string name)=>type.GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
    public static class DeterministicCritterWallClockPatch {
        static MethodInfo _time=typeof(UnityEngine.Time).GetProperty("time").GetMethod;
        static MethodInfo _timeSinceLevelLoad=typeof(UnityEngine.Time).GetProperty("timeSinceLevelLoad").GetMethod;
        static Dictionary<int,int> ExpectedReadsPerTarget=new Dictionary<int,int>();
        static bool IsClockRead(CodeInstruction value)=>value.opcode==OpCodes.Call
            && (Equals(value.operand,_time)||Equals(value.operand,_timeSinceLevelLoad));
        public static List<CodeInstruction> Rewrite(List<CodeInstruction> input,string name) {
            var method=typeof(BipedTransitionLayer).GetMethod(name);ExpectedReadsPerTarget[method.MetadataToken]=1;
            return Transpiler(input,method).ToList();
        }
        /* PRODUCTION_METHODS */
    }
}
public static class BipedClockProbe {
    static void Check(bool value,string message) {if(!value)throw new Exception(message);}
    static readonly Dictionary<short,OpCode> Codes=typeof(OpCodes).GetFields(BindingFlags.Static|BindingFlags.Public)
        .Where(f=>f.FieldType==typeof(OpCode)).Select(f=>(OpCode)f.GetValue(null)).ToDictionary(c=>c.Value);
    static List<CodeInstruction> Body(short[] codes) {
        var output=new List<CodeInstruction>();
        foreach(short value in codes) {
            OpCode opcode=Codes[value];object operand=null;
            if(opcode==OpCodes.Call)operand=typeof(UnityEngine.Time).GetProperty("time").GetMethod;
            if(opcode==OpCodes.Ldfld||opcode==OpCodes.Stfld)operand=typeof(BipedTransitionLayer).GetField("startTime");
            output.Add(new CodeInstruction(opcode,operand));
        }
        output.Add(new CodeInstruction(OpCodes.Ret));return output;
    }
    static Delegate Emit(List<CodeInstruction> body,bool writer) {
        var method=new DynamicMethod("BipedClock",writer?typeof(void):typeof(float),new[]{typeof(BipedTransitionLayer)},true);
        var il=method.GetILGenerator();
        foreach(var instruction in body) {
            if(instruction.operand is FieldInfo field)il.Emit(instruction.opcode,field);
            else if(instruction.operand is MethodInfo call)il.Emit(instruction.opcode,call);
            else il.Emit(instruction.opcode);
        }
        return method.CreateDelegate(writer?typeof(Action<BipedTransitionLayer>):typeof(Func<BipedTransitionLayer,float>));
    }
    public static void Run(short[] writerCodes,short[] readerCodes,short[] fullEndCodes,string[] fullEndOperands) {
        var rawWriterBody=Body(writerCodes);var rawReaderBody=Body(readerCodes);
        var rawWriter=(Action<BipedTransitionLayer>)Emit(rawWriterBody,true);
        var rawReader=(Func<BipedTransitionLayer,float>)Emit(rawReaderBody,false);
        var host=new BipedTransitionLayer();var client=new BipedTransitionLayer();
        UnityEngine.Time.Value=10;rawWriter(host);UnityEngine.Time.Value=1000;rawWriter(client);
        UnityEngine.Time.Value=16;float hostWall=rawReader(host);UnityEngine.Time.Value=1027;float clientWall=rawReader(client);
        Check(hostWall==6&&clientWall==27,"native negative baseline must credit different elapsed time from different wall clocks");
        var writerBody=DeterministicCritterWallClockPatch.Rewrite(rawWriterBody,"BeginTransition");
        var readerBody=DeterministicCritterWallClockPatch.Rewrite(rawReaderBody,"EndTransition");
        Check(writerBody.Count==rawWriterBody.Count&&ReferenceEquals(writerBody[0],rawWriterBody[0])
            &&ReferenceEquals(writerBody[2],rawWriterBody[2]),"Begin repair must preserve the native stamp store");
        Check(readerBody.Count==3&&readerBody[0].opcode==OpCodes.Ldarg_0
            &&((MethodInfo)readerBody[1].operand).Name=="ReadBipedExperienceDuration", "End repair must replace the whole native subtraction");
        var nativeEnd=new List<CodeInstruction>();
        for(int index=0;index<fullEndCodes.Length;index++) {
            OpCode opcode=Codes[fullEndCodes[index]];object operand=fullEndOperands[index];
            if(((string)operand).Contains("UnityEngine.Time::get_time("))operand=typeof(UnityEngine.Time).GetProperty("time").GetMethod;
            if(((opcode==OpCodes.Ldfld)||(opcode==OpCodes.Stfld))&&fullEndOperands[index].EndsWith("BipedTransitionLayer::startTime"))
                operand=typeof(BipedTransitionLayer).GetField("startTime");
            nativeEnd.Add(new CodeInstruction(opcode,operand));
        }
        int clockIndex=nativeEnd.FindIndex(i=>i.operand is MethodInfo call&&call.DeclaringType==typeof(UnityEngine.Time));
        var fullRewrite=DeterministicCritterWallClockPatch.Rewrite(nativeEnd,"EndTransition");
        Check(fullRewrite.Count==nativeEnd.Count-2,"only the exact native clock subtraction may change instruction count");
        for(int index=0;index<nativeEnd.Count;index++)
            if(index<clockIndex||index>clockIndex+3)Check(fullRewrite.Contains(nativeEnd[index]),"non-clock native End instruction was changed");
        Check(fullRewrite.Any(i=>i.operand is string value&&value.Contains("AddExperience("))
            &&fullRewrite.Any(i=>i.operand is string value&&value.Contains("ALL_DAY_EXPERIENCE")),
            "native Athletics credit and authored multiplier must survive the real full-method rewrite");
        var writer=(Action<BipedTransitionLayer>)Emit(writerBody,true);
        var reader=(Func<BipedTransitionLayer,float>)Emit(readerBody,false);
        GameClock.Instance.Time=100;UnityEngine.Time.Value=20;writer(host);UnityEngine.Time.Value=8000;writer(client);
        GameClock.Instance.Time=104;UnityEngine.Time.Value=21;float hostSim=reader(host);
        UnityEngine.Time.Value=9500;float clientSim=reader(client);
        Check(hostSim==4&&clientSim==4,"same simulation interval must credit the same Athletics duration");
        // Gameplay pause advances wall time but gives no movement experience.
        writer(host);UnityEngine.Time.Value=15000;Check(reader(host)==0,"paused simulation cannot grant experience");
        // A loaded driver's private stamp starts empty; Begin must overwrite it.
        var loaded=new BipedTransitionLayer{startTime=999999};GameClock.Instance.Time=1872;writer(loaded);
        GameClock.Instance.Time=1872.5f;Check(reader(loaded)==.5f,"loaded transition must adopt the simulation clock at Begin");
        foreach(float invalid in new[]{float.NegativeInfinity,float.PositiveInfinity,float.NaN}) {
            loaded.startTime=invalid;GameClock.Instance.Time=1900;Check(reader(loaded)==0,"invalid runtime stamp must not poison experience");
            loaded.startTime=1800;GameClock.Instance.Time=invalid;Check(reader(loaded)==0,"invalid current clock must not poison experience");
        }
        loaded.startTime=1900;GameClock.Instance.Time=1800;Check(reader(loaded)==0,"rewound clock cannot grant negative experience");
        GameClock.Instance=null;writer(loaded);Check(reader(loaded)==0,"unavailable clock pair cannot produce infinity minus infinity");
        GameClock.Instance=new GameClock {Time=2000};Check(reader(loaded)==0,"clock returning after invalid Begin cannot grant world-age experience");
        writer(loaded);GameClock.Instance.Time=2001;Check(reader(loaded)==1,"next valid Begin must restore normal experience");
        // Preserve control-flow metadata on the replaced reader entry.
        var labelled=Body(readerCodes);var generator=new DynamicMethod("Labels",typeof(void),Type.EmptyTypes).GetILGenerator();
        labelled[0].labels.Add(generator.DefineLabel());labelled[0].blocks.Add(7);
        var labels=DeterministicCritterWallClockPatch.Rewrite(labelled,"EndTransition");
        Check(labels[0].labels.Count==1&&labels[0].blocks.SequenceEqual(new[]{7}),"elapsed replacement must retain incoming labels and exception boundary");
        var changed=Body(readerCodes);changed[3].opcode=OpCodes.Add;
        try {DeterministicCritterWallClockPatch.Rewrite(changed,"EndTransition");throw new Exception("changed subtraction unexpectedly accepted");}
        catch(InvalidOperationException error) {Check(error.Message.Contains("expression changed"),"wrong changed-IL rejection");}
    }
}
""";
}
