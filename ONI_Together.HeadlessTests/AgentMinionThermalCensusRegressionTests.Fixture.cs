namespace ONI_Together.HeadlessTests;

internal static partial class AgentMinionThermalCensusRegressionTests
{
    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using Newtonsoft.Json.Linq;
        using ONI_Together.DebugTools.AgentControl;
        namespace UnityEngine {
            public struct Vector3 { public float x,y,z; }
            public class Transform { public Vector3 position = new Vector3 { x=89.5f,y=122.01f,z=-25.5f }; }
            public static class Time { public static float time=900f,deltaTime=.016f; }
            public static class Random { public static int state=72; public static float value {get {throw new Exception("random queried");}} }
        }
        public class MinionIdentity {
            public UnityEngine.Transform transform = new();
            public Dictionary<Type,object> Components = new();
            public T GetComponent<T>() where T:class => Components.TryGetValue(typeof(T),out var value)?value as T:null;
        }
        public class KPrefabID { public const int InvalidInstanceID=-1; public int InstanceID=121020; }
        public class OxygenBreather { public bool hasAir=true; public float accumulatedCO2=.0061f; public Timer hasAirTimer=new(); }
        public class Timer { public bool isStarted=false; public float startTime=500; public void Start(){throw new Exception("timer advanced");} }
        public class Navigator { public string CurrentNavType="Floor"; public int reservedCell=84736,cachedCell=89881; }
        public static class Grid { public static int PosToCell(UnityEngine.Vector3 p)=>(int)p.x+(int)p.y*736; }
        public static class Components {
            public static class LiveMinionIdentities { public static List<MinionIdentity> Items = new(); }
        }
        public class GameClock {
            public static GameClock Instance=new(); private int cycle=3; private float timeSinceStartOfCycle=108.82434f;
            public int GetCycle(){throw new Exception("game clock getter queried");}
        }
        public struct ArrayRef<T> {
            private T[] elements; private int sizeImpl;
            public ArrayRef(T[] entries){elements=entries;sizeImpl=entries.Length;}
            public int Count { get {throw new Exception("ArrayRef getter queried");} }
        }
        namespace Klei.AI {
            public class Attribute { public string Id; public float BaseValue; }
            public class AttributeModifier {
                public float Value {get;private set;} public bool IsMultiplier {get;private set;} public bool UIOnly {get;private set;}
                public string Description="static provenance"; public Func<string> DescriptionCB,NameCB;
                public AttributeModifier(float value,bool multiplier=false,bool ui=false) {Value=value;IsMultiplier=multiplier;UIOnly=ui;}
                public string GetDescription(){throw new Exception("description callback invoked");}
            }
            public class AttributeInstance {
                public Attribute Attribute; public ArrayRef<AttributeModifier> Modifiers;
                public float GetTotalValue(){throw new Exception("native attribute getter invoked");}
            }
            public class Attributes { public List<AttributeInstance> AttributeTable=new(); }
            public class Modifiers { public Attributes attributes=new(); }
            public class Effect { public string Id="ColdAir"; public List<AttributeModifier> SelfModifiers=new(); }
            public class EffectInstance { public Effect effect=new(); public bool shouldSave=true; public float timeRemaining=4.25f; }
            public class Effects {
                private List<EffectInstance> effects=new();
                public Effects(EffectInstance effect){effects.Add(effect);}
                public EffectInstance First=>effects[0];
                public bool HasEffect(string id){throw new Exception("effect getter invoked");}
            }
        }
        public class StateMachine {
            public class BaseState { public string longName; }
            public class Parameter { public string name; }
            public class Context { public Parameter parameter; public float value; }
            public class Instance {
                public struct StackEntry { public BaseState state; }
                protected int stackSize=1; private StackEntry[] stateStack;
                private float stateEnterTime=888f; protected Context[] parameterContexts;
                public Instance(string state,string parameter,float value) {
                    stateStack=new[]{new StackEntry{state=new BaseState{longName=state}}};
                    parameterContexts=new[]{new Context{parameter=new Parameter{name=parameter},value=value}};
                }
                public BaseState GetCurrentState()=>stateStack[stackSize-1].state;
                public float RawParameter=>parameterContexts[0].value;
            }
        }
        public class ColdImmunityMonitor { public class Instance:StateMachine.Instance {
            public Instance():base("root.idle.feelingFine","coldCountdown",1.25f){}
            public float ColdCountdown {get {throw new Exception("cold getter invoked");}}
        }}
        public class ExternalTemperatureMonitor { public class Instance:StateMachine.Instance {
            public Instance():base("root.alive.transitionToTooCool","_ColdResistanceDurationRemaining",3.5f){}
            public bool IsTooCold(){throw new Exception("state-changing thermal query invoked");}
        }}
        public class StateMachineController {
            private List<StateMachine.Instance> stateMachines = new(){new ColdImmunityMonitor.Instance(),new ExternalTemperatureMonitor.Instance()};
            public List<StateMachine.Instance> Raw=>stateMachines;
            public T GetSMI<T>(){throw new Exception("SM getter invoked");}
        }
        public struct ThermalEntry { public float time,value; }
        public class RingList<T> { private List<T> data; public RingList(List<T> rows){data=rows;} public List<T> Raw=>data; }
        public class RingBuffer<T> { private RingList<T> data; private int index=1; public RingBuffer(List<T> rows){data=new(rows);} public RingList<T> Raw=>data; }
        public class RunningWeightedAverage {
            private RingBuffer<ThermalEntry> samples; private float min=-10,max=10; private bool ignoreZero=false;
            public RunningWeightedAverage(List<ThermalEntry> rows){samples=new(rows);}
            public RingBuffer<ThermalEntry> Raw=>samples;
            public float GetUnweightedAverage {get {throw new Exception("history getter queried");}}
            public int ValidRecordsInLastSeconds(float dt){throw new Exception("reliability query invoked");}
        }
        public class SimTemperatureTransfer {
            protected int simHandle=257; public float deltaKJ=-.04f;
            protected float thickness=.01f,surfaceArea=10f,groundTransferScale=.0625f;
        }
        public class CreatureSimTemperatureTransfer:SimTemperatureTransfer {
            public RunningWeightedAverage average_kilowatts_exchanged;
            private float lastTemperatureRecordTime=1906.4f;
            public CreatureSimTemperatureTransfer(List<ThermalEntry> rows){average_kilowatts_exchanged=new(rows);}
            public bool LastTemperatureRecordIsReliable {get {throw new Exception("native reliable getter invoked");}}
        }
        namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
            public enum CanonicalDwellStamp {None,Entry,Lazy}
            public static class CanonicalWallClock {public static float Now=>1908.82434f;}
            public static class CanonicalStateDwell {
                public static float Observe(StateMachine.Instance smi,out CanonicalDwellStamp stamp){stamp=CanonicalDwellStamp.Entry;return 1.5f;}
                public static float TimeInState(StateMachine.Instance smi){throw new Exception("lazy dwell stamp created");}
            }
        }
        namespace ONI_Together.DebugTools.AgentControl {
            public static class AgentBucketLayoutQuery {
                public static int Calls;
                public static JObject CaptureForDesync(){Calls++;return new JObject{["truncated"]=false};}
            }
        }
        public static class Probe {
            static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
            static uint Bits(float value)=>BitConverter.ToUInt32(BitConverter.GetBytes(value),0);
            public static void Run(Func<float,float,float> nativeProjection) {
                var cold=new Klei.AI.AttributeModifier(-5); var bonus=new Klei.AI.AttributeModifier(.25f,true);
                var ui=new Klei.AI.AttributeModifier(100,false,true);
                cold.DescriptionCB=()=>throw new Exception("description evaluated");cold.NameCB=()=>throw new Exception("name evaluated");
                var attributes=new Klei.AI.Modifiers();
                attributes.attributes.AttributeTable.Add(new Klei.AI.AttributeInstance {
                    Attribute=new Klei.AI.Attribute{Id="Athletics",BaseValue=9},
                    Modifiers=new ArrayRef<Klei.AI.AttributeModifier>(new[]{cold,bonus,ui}) });
                // Full DLC tables can exceed the modifier/ring budget. Put
                // selected attributes after 300 unrelated native-shaped rows.
                for(int i=0;i<300;i++) attributes.attributes.AttributeTable.Insert(0,new Klei.AI.AttributeInstance {
                    Attribute=new Klei.AI.Attribute{Id="UnrelatedDlcAttribute"+i,BaseValue=1},
                    Modifiers=new ArrayRef<Klei.AI.AttributeModifier>(Array.Empty<Klei.AI.AttributeModifier>()) });
                foreach(string id in new[]{"MovementSpeed","ThermalConductivityBarrier"})
                    attributes.attributes.AttributeTable.Add(new Klei.AI.AttributeInstance {
                        Attribute=new Klei.AI.Attribute{Id=id,BaseValue=1},
                        Modifiers=new ArrayRef<Klei.AI.AttributeModifier>(Array.Empty<Klei.AI.AttributeModifier>()) });
                var instance=new Klei.AI.EffectInstance();instance.effect.SelfModifiers.Add(cold);
                var effects=new Klei.AI.Effects(instance);var controller=new StateMachineController();
                float nan=BitConverter.ToSingle(BitConverter.GetBytes(0x7fc00002),0);
                float negativeZero=BitConverter.ToSingle(BitConverter.GetBytes(0x80000000u),0);
                var thermalRows=new List<ThermalEntry>{new(){time=nan,value=negativeZero},new(){time=1906.4f,value=-.04f}};
                var thermal=new CreatureSimTemperatureTransfer(thermalRows);
                var minion=new MinionIdentity();minion.Components[typeof(KPrefabID)]=new KPrefabID();
                minion.Components[typeof(OxygenBreather)]=new OxygenBreather();minion.Components[typeof(Navigator)]=new Navigator();
                minion.Components[typeof(Klei.AI.Modifiers)]=attributes;minion.Components[typeof(Klei.AI.Effects)]=effects;
                minion.Components[typeof(StateMachineController)]=controller;minion.Components[typeof(CreatureSimTemperatureTransfer)]=thermal;
                Components.LiveMinionIdentities.Items.Add(minion);
                string previous=null;
                for(int repeat=0;repeat<10;repeat++) {
                    var unavailable=new JArray();JObject census=AgentMinionThermalCensus.Capture(minion,unavailable);
                    Check(unavailable.Count==0,"real field-shaped fixture was not completely observed: "+unavailable);
                    Check(census["attributeTable"]["nativeCount"].Value<int>()==303
                        && census["attributeTable"]["limit"].Value<int>()==1024
                        && census["attributes"].Count()==3,"large native attribute table was rejected before selected-id filtering");
                    Check(census["attributes"][0]["projectedTotal"]["value"].Value<float>()==5f,"attribute projection or UIOnly exclusion wrong");
                    Check(census["attributes"][0]["modifiers"][0]["effectSources"][0].Value<string>()=="ColdAir","effect modifier provenance lost");
                    Check(census["coldAir"]["exists"].Value<bool>() && census["coldAir"]["instances"][0]["shouldSave"].Value<bool>(),"cold effect fields lost");
                    Check(census["coldImmunity"]["parameterValue"]["value"].Value<float>()==1.25f
                        && census["externalTemperature"]["parameterValue"]["value"].Value<float>()==3.5f,"cached SM parameter value wrong");
                    Check(census["externalTemperature"]["state"].Value<string>()=="root.alive.transitionToTooCool","cached state stack wrong");
                    Check(census["creatureThermal"]["averageRing"]["samples"][0]["time"]["rawBits"].Value<string>()=="0x7fc00002"
                        && census["creatureThermal"]["averageRing"]["samples"][0]["value"]["rawBits"].Value<string>()=="0x80000000","thermal IEEE754 bits normalized");
                    string encoded=census.ToString();Check(previous==null||encoded==previous,"observation is history-dependent");previous=encoded;
                    Check(effects.First.timeRemaining==4.25f && effects.First.shouldSave && cold.Value==-5 && controller.Raw[0].RawParameter==1.25f
                        && controller.Raw[1].GetCurrentState().longName=="root.alive.transitionToTooCool","effect/attribute/SM state changed");
                    Check(thermalRows.Count==2 && Bits(thermalRows[0].time)==0x7fc00002 && Bits(thermalRows[0].value)==0x80000000
                        && thermalRows[1].time==1906.4f && UnityEngine.Random.state==72,"history or RNG changed");
                }
                int buckets=AgentBucketLayoutQuery.Calls;
                JObject light=AgentDesyncState.CaptureMinions();
                Check(AgentBucketLayoutQuery.Calls==buckets && light["minions"].Count()==1
                    && light["minions"][0]["thermalCensus"]!=null,"Pre/query census traversed buckets or omitted thermal fields: "+light);
                Check(light["clocks"]["gameCycle"].Value<int>()==3
                    && light["clocks"]["gameSecondsInCycle"]["value"].Value<float>()==108.82434f,"game clock fields lost");
                JObject full=AgentDesyncState.Capture();
                Check(AgentBucketLayoutQuery.Calls==buckets+1 && full["bucketOrder"]!=null,"Post census omitted bucket state");
                var missing=new JArray();var absent=AgentMinionThermalCensus.CaptureCached(null,null,null,null,missing);
                Check(missing.Count>0 && !absent["coldAir"]["available"].Value<bool>()
                    && absent["coldAir"]["exists"].Type==JTokenType.Null && !absent["creatureThermal"]["available"].Value<bool>(),"absence was reported as zero/false evidence");
                thermalRows.AddRange(Enumerable.Repeat(new ThermalEntry(),128));
                missing=new JArray();var truncated=AgentMinionThermalCensus.CaptureCached(attributes,effects,controller,thermal,missing);
                Check(missing.Count>0 && !truncated["creatureThermal"]["available"].Value<bool>(),"oversized history not explicitly unavailable");
                thermalRows.RemoveRange(2,128);
                foreach(float baseValue in new[]{negativeZero,float.PositiveInfinity,float.NegativeInfinity,-2.5f,8f})
                    foreach(float multiplier in new[]{0f,.25f,-.25f}) {
                        attributes.attributes.AttributeTable.Clear();
                        attributes.attributes.AttributeTable.Add(new Klei.AI.AttributeInstance {
                            Attribute=new Klei.AI.Attribute{Id="Athletics",BaseValue=baseValue},
                            Modifiers=new ArrayRef<Klei.AI.AttributeModifier>(new[]{new Klei.AI.AttributeModifier(multiplier,true)}) });
                        missing=new JArray();
                        var projection=AgentMinionThermalCensus.CaptureCached(attributes,effects,controller,thermal,missing);
                        string bits=projection["attributes"][0]["projectedTotal"]["rawBits"].Value<string>();
                        string expected="0x"+Bits(nativeProjection(baseValue,multiplier)).ToString("x8");
                        Check(missing.Count==0 && bits==expected,"projection differs from actual native IL tail at base="+baseValue+",mult="+multiplier+": "+bits+" vs "+expected);
                    }
                for(int i=0;i<1024;i++) attributes.attributes.AttributeTable.Add(new Klei.AI.AttributeInstance {
                    Attribute=new Klei.AI.Attribute{Id="DlcOverflow"+i,BaseValue=1} });
                missing=new JArray();
                var oversizedTable=AgentMinionThermalCensus.CaptureCached(attributes,effects,controller,thermal,missing);
                Check(!oversizedTable["attributeTable"]["available"].Value<bool>()
                    && oversizedTable["attributeTable"]["nativeCount"].Value<int>()==1025
                    && oversizedTable["attributes"].Count()==0
                    && missing.Any(field=>field.Value<string>().Contains("Attributes.AttributeTable count=1025 exceeds 1024")),
                    "attribute-table cap did not preserve its actual overflow count");
                attributes.attributes.AttributeTable.RemoveRange(1,1024);
                attributes.attributes.AttributeTable[0].Modifiers=new ArrayRef<Klei.AI.AttributeModifier>(
                    Enumerable.Range(0,129).Select(_=>new Klei.AI.AttributeModifier(0)).ToArray());
                missing=new JArray();
                var oversizedModifiers=AgentMinionThermalCensus.CaptureCached(attributes,effects,controller,thermal,missing);
                Check(oversizedModifiers["attributeTable"]["available"].Value<bool>()
                    && !oversizedModifiers["attributes"][0]["complete"].Value<bool>()
                    && oversizedModifiers["attributes"][0]["projectedTotal"].Type==JTokenType.Null
                    && missing.Any(field=>field.Value<string>().Contains("Modifiers shape/count unavailable")),
                    "attribute-table budget expansion also expanded the per-attribute modifier budget");
            }
        }
        """;
}
