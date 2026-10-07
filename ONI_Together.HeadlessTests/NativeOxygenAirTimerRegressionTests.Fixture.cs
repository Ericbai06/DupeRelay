namespace ONI_Together.HeadlessTests;

internal static partial class NativeOxygenAirTimerRegressionTests
{
    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Reflection;
        using System.Reflection.Emit;
        using HarmonyLib;
        using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
        namespace UnityEngine { public static class Time { public static float time; } }
        public sealed class GameClock {
            public static GameClock Instance=new GameClock();public float Time;
            public float GetTime()=>Time;
        }
        public sealed class Timer {
            private float startTime;private bool isStarted;
            public void Start(){if(!isStarted){startTime=UnityEngine.Time.time;isStarted=true;}}
            public void Stop(){isStarted=false;}
            public float GetElapsed()=>UnityEngine.Time.time-startTime;
            public bool TryStop(float elapsed_time){if(isStarted&&GetElapsed()>=elapsed_time){Stop();return true;}return false;}
            public float Stamp=>startTime;public bool Started=>isStarted;
        }
        public sealed class OxygenBreather {
            private bool hasAir=true;private Timer hasAirTimer=new Timer();
            public bool Gas=true;public int Events,GasConsumes,CO2;public bool HasAir=>hasAir;public Timer AirTimer=>hasAirTimer;
            public void Sim200ms(float dt){
                GasConsumes++;if(Gas)CO2++;
                if(Gas!=hasAir){hasAirTimer.Start();if(hasAirTimer.TryStop(2f)){hasAir=Gas;Events++;}}
                else hasAirTimer.Stop();
            }
        }
        public static class Probe {
            static void Check(bool ok,string reason){if(!ok)throw new Exception(reason);}
            static Delegate Emit(MethodInfo original,IEnumerable<CodeInstruction> instructions) {
                var dynamic=new DynamicMethod("canonical_air_timer",typeof(void),new[]{typeof(OxygenBreather),typeof(float)},typeof(OxygenBreather).Module,true);
                var il=dynamic.GetILGenerator();var locals=original.GetMethodBody().LocalVariables.Select(v=>il.DeclareLocal(v.LocalType,v.IsPinned)).ToArray();
                var labels=new Dictionary<Label,Label>();Label Map(Label label){if(!labels.TryGetValue(label,out var target)){target=il.DefineLabel();labels[label]=target;}return target;}
                foreach(var instruction in instructions){
                    foreach(var label in instruction.labels)il.MarkLabel(Map(label));
                    var op=instruction.opcode;var operand=instruction.operand;
                    if(operand==null)il.Emit(op);
                    else if(operand is Label label)il.Emit(op,Map(label));
                    else if(operand is Label[] many)il.Emit(op,many.Select(Map).ToArray());
                    else if(operand is FieldInfo field)il.Emit(op,field);
                    else if(operand is MethodInfo method)il.Emit(op,method);
                    else if(operand is ConstructorInfo ctor)il.Emit(op,ctor);
                    else if(operand is LocalBuilder local)il.Emit(op,locals[local.LocalIndex]);
                    else if(operand is float f)il.Emit(op,f);
                    else if(operand is int i){if(op.OperandType==OperandType.ShortInlineVar)il.Emit(op,(byte)i);else if(op.OperandType==OperandType.InlineVar)il.Emit(op,(short)i);else il.Emit(op,i);}
                    else if(operand is byte b)il.Emit(op,b);
                    else if(operand is sbyte signed)il.Emit(op,signed);
                    else if(operand is short s)il.Emit(op,s);
                    else throw new Exception("unsupported IL operand "+operand.GetType());
                }
                return dynamic.CreateDelegate(typeof(Action<OxygenBreather,float>));
            }
            public static void Run(){
                var target=AccessTools.DeclaredMethod(typeof(OxygenBreather),nameof(OxygenBreather.Sim200ms),new[]{typeof(float)});
                var original=PatchProcessor.GetOriginalInstructions(target).ToArray();
                var patched=NativeOxygenAirTimerPatch.Transpiler(original,target).ToArray();
                Check(original.Length==patched.Length,"only three stack-compatible calls may change");
                Check(patched.Where((instruction,index)=>instruction.opcode!=original[index].opcode||!Equals(instruction.operand,original[index].operand)).Count()==3,"non-timer native work must remain unchanged");
                var drive=(Action<OxygenBreather,float>)Emit(target,patched);
                var host=new OxygenBreather {Gas=false};var client=new OxygenBreather {Gas=false};
                for(int frame=0;frame<=12;frame++){
                    GameClock.Instance.Time=100f+frame*.2f;
                    UnityEngine.Time.time=10f+frame*.01f;drive(host,.2f);
                    UnityEngine.Time.time=900f+frame*3f;drive(client,.2f);
                    Check(host.HasAir==client.HasAir&&host.AirTimer.Started==client.AirTimer.Started&&host.Events==client.Events,"different wall clocks changed availability");
                    Check(host.AirTimer.Stamp==client.AirTimer.Stamp,"paired air timestamps differ");
                    Check(host.HasAir==(frame<10),"native two simulation-second threshold changed");
                }
                Check(host.Events==1&&host.GasConsumes==13&&host.CO2==0,"native consumption or single change event altered");
                host.Gas=true;client.Gas=true;
                for(int frame=0;frame<=10;frame++){GameClock.Instance.Time=104f+frame*.2f;drive(host,.2f);drive(client,.2f);}
                Check(host.HasAir&&client.HasAir&&host.Events==2&&host.CO2==11,"air recovery and CO2 work changed");
                var paused=new OxygenBreather {Gas=false};GameClock.Instance.Time=200;drive(paused,.2f);
                for(int frame=0;frame<50;frame++){UnityEngine.Time.time+=100;drive(paused,.2f);}
                Check(paused.HasAir&&paused.AirTimer.Stamp==200,"paused GameClock spent the delay through wall time");
                GameClock.Instance.Time=201.9f;drive(paused,.2f);Check(paused.HasAir,"delay stopped before threshold");
                GameClock.Instance.Time=202;drive(paused,.2f);Check(!paused.HasAir,"delay did not stop at threshold");
                var unavailable=new OxygenBreather {Gas=false};GameClock.Instance=null;drive(unavailable,.2f);
                Check(unavailable.HasAir&&unavailable.AirTimer.Started&&float.IsNegativeInfinity(unavailable.AirTimer.Stamp),"missing clock must defer, not use Unity time");
                CanonicalOxygenAirTimer.Stop(unavailable.AirTimer);Check(!unavailable.AirTimer.Started,"Stop must work without a clock");
                drive(unavailable,.2f);GameClock.Instance=new GameClock {Time=700};drive(unavailable,.2f);
                Check(unavailable.HasAir&&unavailable.AirTimer.Stamp==700,"first restored clock must arm full delay");
                GameClock.Instance.Time=701.9f;drive(unavailable,.2f);Check(unavailable.HasAir,"restored delay shortened");
                GameClock.Instance.Time=702;drive(unavailable,.2f);Check(!unavailable.HasAir,"restored delay did not finish");
                var rewind=new OxygenBreather {Gas=false};GameClock.Instance.Time=800;drive(rewind,.2f);GameClock.Instance.Time=50;drive(rewind,.2f);
                Check(rewind.HasAir&&rewind.AirTimer.Stamp==50,"rewound game clock must rearm, not mix old epoch");
                GameClock.Instance.Time=52;drive(rewind,.2f);Check(!rewind.HasAir,"rewound delay changed threshold");
                var fresh=new OxygenBreather {Gas=false};GameClock.Instance=new GameClock {Time=1000};drive(fresh,.2f);
                Check(fresh.HasAir&&fresh.AirTimer.Stamp==1000,"load-created breather must have a fresh unserialized timer");
                var noChange=new OxygenBreather {Gas=false};GameClock.Instance.Time=1100;drive(noChange,.2f);noChange.Gas=true;drive(noChange,.2f);
                Check(!noChange.AirTimer.Started&&noChange.Events==0,"native else Stop did not clear a pending timer");
                var native=new Timer();UnityEngine.Time.time=9;native.Start();UnityEngine.Time.time=11;
                Check(native.TryStop(2),"unrelated native/UI Timer must retain its clock");
                foreach(float invalid in new[]{float.NaN,float.PositiveInfinity,-1f}){GameClock.Instance.Time=invalid;bool refused=false;try{drive(new OxygenBreather {Gas=false},.2f);}catch(InvalidOperationException){refused=true;}Check(refused,"invalid game clock accepted");}
                var malformed=original.Select(instruction=>new CodeInstruction(instruction)).ToArray();
                var threshold=Array.FindIndex(malformed,instruction=>instruction.opcode==OpCodes.Ldc_R4&&instruction.operand is float value&&value==2f);malformed[threshold].operand=3f;
                bool failed=false;try{NativeOxygenAirTimerPatch.Transpiler(malformed,target).ToArray();}catch(InvalidOperationException){failed=true;}Check(failed,"native threshold drift must fail closed");
            }
        }
        """;
}
