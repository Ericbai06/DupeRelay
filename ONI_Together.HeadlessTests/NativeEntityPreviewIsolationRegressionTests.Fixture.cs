namespace ONI_Together.HeadlessTests;

internal static partial class NativeEntityPreviewIsolationRegressionTests
{
    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Reflection;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
        namespace UnityEngine {
            public sealed class GameObject {
                public bool activeInHierarchy;
                public bool ReaddThermalDuringInstantiate;
                public string Name;
                readonly Dictionary<Type,object> components=new();
                public T GetComponent<T>() where T:class => components.TryGetValue(typeof(T),out var value)?(T)value:null;
                public T Add<T>(T component) where T:class {components[typeof(T)]=component;return component;}
                public void Remove<T>() where T:class => components.Remove(typeof(T));
                public void Activate() {
                    activeInHierarchy=true;
                    var thermal=GetComponent<SimTemperatureTransfer>();
                    if(thermal!=null)thermal.Spawn();
                    var storage=GetComponent<Storage>();
                    if(storage!=null&&storage.showUnreachableStatus)Probe.Reachability++;
                }
                public GameObject Clone() {
                    var clone=new GameObject {Name=Name};
                    var identity=GetComponent<KPrefabID>();
                    if(identity!=null)clone.Add(new KPrefabID {InstanceID=identity.InstanceID,PrefabTag=identity.PrefabTag});
                    if(GetComponent<EntityPreview>()!=null)clone.Add(new EntityPreview());
                    if(GetComponent<PrimaryElement>() is {} pe)clone.Add(new PrimaryElement {Mass=pe.Mass,Temperature=pe.Temperature});
                    if(GetComponent<SimTemperatureTransfer>()!=null)clone.Add(new SimTemperatureTransfer());
                    if(GetComponent<Storage>()!=null)clone.Add(new Storage());
                    return clone;
                }
            }
        }
        public sealed class EntityPreview { }
        public sealed class PrimaryElement {public float Mass=1;public float Temperature=293;}
        public sealed class Storage {public bool showUnreachableStatus;}
        public sealed class SimTemperatureTransfer {public bool isSpawned;public void Spawn(){isSpawned=true;Probe.Registers++;}}
        public sealed class KPrefabID {public const int InvalidInstanceID=-1;public static int NextUniqueID=100;public int InstanceID=-1;public string PrefabTag;}
        public static class Util {
            public static T UpdateComponentRequirement<T>(this UnityEngine.GameObject go,bool required=true) where T:class {if(!required)go.Remove<T>();return go.GetComponent<T>();}
            public static UnityEngine.GameObject Instantiate(UnityEngine.GameObject original,bool initialize_id=true) {
                NativeEntityPreviewIsolation.InstantiatePrefix(original,ref initialize_id,out bool isolated);
                var result=original.Clone();
                if(initialize_id){result.GetComponent<KPrefabID>().InstanceID=KPrefabID.NextUniqueID++;Probe.TrackerRegistrations++;}
                if(original.ReaddThermalDuringInstantiate)result.Add(new SimTemperatureTransfer());
                NativeEntityPreviewIsolation.InstantiatePostfix(result,isolated);
                return result;
            }
        }
        namespace HarmonyLib {
            public sealed class Harmony {public int Patches;public void Patch(MethodInfo method,HarmonyMethod prefix=null,HarmonyMethod postfix=null){Patches++;}}
            public sealed class HarmonyMethod {public HarmonyMethod(MethodInfo method){}}
            public static class AccessTools {public static MethodInfo Method(Type type,string name)=>type.GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);}
        }
        namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
            public sealed class NativeHarmonyTargetCatalog {public MethodInfo Get(string name)=>typeof(Probe).GetMethod(nameof(Probe.Run));}
        }
        public static class Probe {
            public static int Registers,TrackerRegistrations,Reachability;
            static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
            static UnityEngine.GameObject Prefab(string name,bool preview=true) {
                var go=new UnityEngine.GameObject {Name=name};
                go.Add(new KPrefabID {PrefabTag=name});go.Add(new PrimaryElement());go.Add(new SimTemperatureTransfer());go.Add(new Storage());
                if(preview)go.Add(new EntityPreview());return go;
            }
            static int Scenario(int previewSelections) {
                KPrefabID.NextUniqueID=100;Registers=0;TrackerRegistrations=0;Reachability=0;
                var preview=Prefab("opaque-native-factory-id");NativeEntityPreviewIsolation.FactoryPostfix(preview);
                Check(preview.GetComponent<SimTemperatureTransfer>()==null,"preview thermal component must be removed before instantiation");
                Check(preview.GetComponent<PrimaryElement>()!=null&&preview.GetComponent<EntityPreview>()!=null,"preview descriptor and validity components must remain");
                for(int i=0;i<previewSelections;i++){
                    var instance=Util.Instantiate(preview);instance.Activate();
                    Check(instance.GetComponent<KPrefabID>().InstanceID==-1,"preview cannot register a gameplay identity");
                    Check(instance.GetComponent<KPrefabID>().PrefabTag=="opaque-native-factory-id","preview tag used by SetPreview must be retained");
                }
                Check(Registers==0&&TrackerRegistrations==0&&Reachability==0,"preview selection must not add sim chunks, gameplay IDs or default reachability");
                var normal=Util.Instantiate(Prefab("real-crop" ,false));normal.Activate();
                Check(Registers==1&&TrackerRegistrations==1,"ordinary planted crop must retain native thermal/identity behavior");
                return normal.GetComponent<KPrefabID>().InstanceID;
            }
            public static void Run() {
                Check(Scenario(0)==Scenario(12),"asymmetric preview selection cannot shift subsequent normal prefab identity");
                foreach(string name in new[]{"normal_seed","normal_character","ends_in_preview"}) {
                    var go=Prefab(name,false);bool initialize=true;NativeEntityPreviewIsolation.InstantiatePrefix(go,ref initialize,out bool marked);
                    Check(!marked,"unregistered object marked as preview");
                    Check(initialize&&go.GetComponent<SimTemperatureTransfer>()!=null,"unregistered objects must retain original behavior even with preview-like names");
                }
                var preview=Prefab("FactoryPreview");NativeEntityPreviewIsolation.FactoryPostfix(preview);NativeEntityPreviewIsolation.FactoryPostfix(preview);
                bool disabled=false;NativeEntityPreviewIsolation.InstantiatePrefix(preview,ref disabled,out _);Check(!disabled,"explicit false initialize_id must remain false");
                preview.ReaddThermalDuringInstantiate=true;
                var readded=Util.Instantiate(preview);
                Check(readded.GetComponent<SimTemperatureTransfer>()==null&&!readded.activeInHierarchy,"instantiateFn thermal re-add must be removed before activation");
                readded.Activate();
                var active=Prefab("AlreadyActive");active.activeInHierarchy=true;
                try{NativeEntityPreviewIsolation.FactoryPostfix(active);throw new Exception("active prefab accepted");}catch(InvalidOperationException){}
                var spawned=Prefab("AlreadySpawned");spawned.GetComponent<SimTemperatureTransfer>().isSpawned=true;
                try{NativeEntityPreviewIsolation.FactoryPostfix(spawned);throw new Exception("spawned thermal prefab accepted");}catch(InvalidOperationException){}
                Check(active.GetComponent<SimTemperatureTransfer>()!=null&&spawned.GetComponent<SimTemperatureTransfer>()!=null,"invalid late isolation must fail before mutation");
            }
        }
        """;
}
