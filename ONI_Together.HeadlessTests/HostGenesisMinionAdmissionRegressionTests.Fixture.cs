namespace ONI_Together.HeadlessTests;

internal static partial class HostGenesisMinionAdmissionRegressionTests
{
    internal const string Fixture = """
using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Native;
using UnityEngine;
namespace UnityEngine {
    public sealed class GameObject {
        readonly Dictionary<Type,object> components=new Dictionary<Type,object>();
        public int World, PrefabHash; public bool Destroyed;
        public T GetComponent<T>() where T:class => components.TryGetValue(typeof(T),out var value)?value as T:null;
        public T AddOrGet<T>() where T:class,new() {var value=GetComponent<T>();if(value==null){value=new T();components.Add(typeof(T),value);}return value;}
        public bool IsNullOrDestroyed()=>Destroyed;
        public int GetMyWorldId()=>World;
        public HashTag PrefabID()=>new HashTag(PrefabHash);
    }
}
public sealed class HashTag {readonly int value;public HashTag(int hash){value=hash;}public override int GetHashCode()=>value;}
public sealed class KPrefabID {public int InstanceID;}
public sealed class MinionIdentity {public GameObject gameObject;public T GetComponent<T>() where T:class=>gameObject.GetComponent<T>();}
public static class Components {public sealed class Minions {public List<MinionIdentity> Items=new List<MinionIdentity>();}public static Minions LiveMinionIdentities=new Minions();}
namespace ONI_Together.Multiplayer.GameBridge.Loading {
    public sealed class TestCapability {public WorldLoadLifecycleRole Role;}
    public sealed class NativeWorldLoadCompletion {public NativeWorldLoadPurpose Purpose;public TestCapability Capability=new TestCapability();}
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
    public static class LoadedPrefabIdentity {
        public static readonly Dictionary<KPrefabID,int> Loaded=new Dictionary<KPrefabID,int>();
        public static bool TryGetSavedId(KPrefabID prefab,out int id){id=-1;return prefab!=null&&Loaded.TryGetValue(prefab,out id);}
        public static void Validate(KPrefabID prefab,int id){if(prefab==null||id<0||prefab.InstanceID!=id||!Loaded.ContainsKey(prefab))throw new InvalidOperationException("invalid saved identity");}
    }
}
namespace ONI_Together.Diagnostics {public static class ProductionLog {public static void Log(string value){}}}
namespace ONI_Together.Multiplayer.GameBridge.Native {
    public sealed class NativeIdentity {
        long _netId,_lifecycleRevision;int _family;
        public long NetId=>_netId;public long LifecycleRevision=>_lifecycleRevision;public int Family=>_family;
        /* OBSERVE_BINDING */
    }
    public sealed class NativeTargetHandlePort {
        sealed class NativeTargetHandle {
            public ExpectedBindingDescriptor Binding;public GameObject GameObject;
            public NativeTargetHandle(ExpectedBindingDescriptor binding,GameObject gameObject){Binding=binding;GameObject=gameObject;}
        }
        readonly Dictionary<long,NativeTargetHandle> _handles=new Dictionary<long,NativeTargetHandle>();
        static void PrepareConstructionIdentityPrefab(EntityLifecycleIdentity identity,GameObject gameObject){}
        /* NATIVE_BIND */
        /* NATIVE_CAPTURE */
        /* TO_TARGET */
    }
    public sealed class NativeLifecyclePatchAdapter {
        readonly LifecycleRegistry _lifecycles;readonly NativeTargetHandlePort _nativeTargets;
        public static NativeLifecyclePatchAdapter Current;
        public NativeLifecyclePatchAdapter(LifecycleRegistry life,NativeTargetHandlePort handles){_lifecycles=life;_nativeTargets=handles;Current=this;}
        static NativeLifecyclePatchAdapter Installed()=>Current??throw new Exception("no runtime");
        int AdmitHostGenesisCompletedUtilities(bool validateOnly=false)=>0;
        int AdmitHostGenesisLoadedPlants(bool validateOnly=false)=>0;
        /* PREPARE */
        /* ADMIT */
    }
}
public static class GenesisMinionProbe {
    sealed class Events:ILifecycleEventSink {public void Record(LifecycleEvent value){}}
    static void Check(bool value,string message){if(!value)throw new Exception(message);}
    static LifecycleRegistry Registry()=>new LifecycleRegistry(new EntityIdAllocator(),new Events());
    static NativeWorldLoadCompletion Completion(WorldLoadLifecycleRole role,NativeWorldLoadPurpose purpose=NativeWorldLoadPurpose.Genesis)
        =>new NativeWorldLoadCompletion{Purpose=purpose,Capability=new TestCapability{Role=role}};
    static MinionIdentity Minion(int savedId,int hash,bool serialized=true) {
        var obj=new GameObject{World=0,PrefabHash=hash};var prefab=obj.AddOrGet<KPrefabID>();prefab.InstanceID=savedId;
        obj.AddOrGet<NativeIdentity>();if(serialized)ONI_Together.Multiplayer.GameBridge.Native.Simulation.LoadedPrefabIdentity.Loaded[prefab]=savedId;
        return new MinionIdentity{gameObject=obj};
    }
    static SyncTargetId Target(NativeTargetHandlePort handles,MinionIdentity minion){Check(handles.TryCapture(minion.gameObject,CommandScope.Entity,out var target),"loaded minion has no native handle");return target;}
    public static void Run() {
        var life=Registry();var handles=new NativeTargetHandlePort();new NativeLifecyclePatchAdapter(life,handles);
        var a=Minion(30,101);var b=Minion(10,101);var c=Minion(20,102);
        Components.LiveMinionIdentities.Items=new List<MinionIdentity>{a,c,b};
        var prior=new EntityLifecycleIdentity(9,4,new EntityAllocationDescriptor(EntityFamily.Minion,102,0));
        life.Admit(prior);life.Bind(prior,new ExpectedBindingDescriptor(prior));handles.Bind(prior,c.gameObject);
        var host=Completion(WorldLoadLifecycleRole.HostCanonicalReload);
        Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host)==2,"host must admit only missing initial minions");
        Check(Target(handles,b).NetId==10&&Target(handles,a).NetId==11&&Target(handles,c).NetId==9,"stable saved ids must order allocation and preserve prior identity");
        var snapshot=life.CaptureSnapshot();Check(snapshot.Entries.Count==3&&snapshot.Allocator.NextNetId==12,"genesis snapshot must include all minions and exact advanced allocator");
        Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host)==0&&life.CaptureSnapshot().Allocator.NextNetId==12,"repeated genesis admission must be idempotent");
        var newMinion=Minion(40,101);Components.LiveMinionIdentities.Items.Add(newMinion);
        foreach(var ignored in new[]{Completion(WorldLoadLifecycleRole.Standalone),Completion(WorldLoadLifecycleRole.HostBootstrap),Completion(WorldLoadLifecycleRole.ClientSnapshot),Completion(WorldLoadLifecycleRole.ClientCanonicalReload),Completion(WorldLoadLifecycleRole.HostCanonicalReload,NativeWorldLoadPurpose.JoinPoint)})
            Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(ignored)==0,"non-genesis/client/single-player completion must not allocate");
        Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(null)==0&&life.CaptureSnapshot().Allocator.NextNetId==12,"unclaimed world completion must not assign identities");
        var clientLife=Registry();clientLife.RestoreSnapshot(snapshot);clientLife.BeginSnapshotAuthority();
        var clientHandles=new NativeTargetHandlePort();new NativeLifecyclePatchAdapter(clientLife,clientHandles);
        var peers=new[]{Minion(10,101),Minion(20,102),Minion(30,101)};Components.LiveMinionIdentities.Items=peers.ToList();
        Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host)==0,"snapshot authority must prevent local genesis numbering even for host-shaped completion");
        foreach(var entry in snapshot.Entries){var peer=peers.Single(minion=>minion.gameObject.GetComponent<KPrefabID>().InstanceID==(entry.Identity.NetId==9?20:entry.Identity.NetId==10?10:30));peer.gameObject.GetComponent<NativeIdentity>().ObserveBinding(entry.Identity);clientHandles.Bind(entry.Identity,peer.gameObject);clientLife.BindAfterNativeRestore(entry.Identity,entry.ExpectedBinding);}
        var restored=clientLife.CaptureSnapshot();Check(restored.Allocator.NextNetId==snapshot.Allocator.NextNetId&&restored.Entries.Count==snapshot.Entries.Count,"client restore must preserve allocator and identity count");
        foreach(var entry in restored.Entries){Check(entry.State==LifecycleState.Bound&&snapshot.Entries.Single(saved=>saved.Identity.NetId==entry.Identity.NetId).Identity.Equals(entry.Identity),"restored lifecycle identity must exactly match authority");}
        Check(Target(clientHandles,peers[0]).Equals(Target(handles,b))&&Target(clientHandles,peers[1]).Equals(Target(handles,c))&&Target(clientHandles,peers[2]).Equals(Target(handles,a)),"restored native handles must capture the same protocol targets");
        var invalidLife=Registry();var invalidHandles=new NativeTargetHandlePort();new NativeLifecyclePatchAdapter(invalidLife,invalidHandles);
        Components.LiveMinionIdentities.Items=new List<MinionIdentity>{Minion(1,101),Minion(1,102)};
        bool refused=false;try{NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host);}catch(InvalidOperationException){refused=true;}
        Check(refused&&invalidLife.CaptureSnapshot().Entries.Count==0&&invalidLife.CaptureSnapshot().Allocator.NextNetId==1,"duplicate saved identity must fail before any admission");
        Components.LiveMinionIdentities.Items=new List<MinionIdentity>{Minion(3,101,false)};
        refused=false;try{NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host);}catch(InvalidOperationException){refused=true;}
        Check(refused&&invalidLife.CaptureSnapshot().Entries.Count==0,"unserialized object must not acquire a fabricated target");
        var zero=Minion(0,101);Components.LiveMinionIdentities.Items=new List<MinionIdentity>{zero};
        Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host)==1&&Target(invalidHandles,zero).NetId==1&&invalidLife.CaptureSnapshot().Allocator.NextNetId==2,"saved native identity zero is valid and receives a positive protocol identity");
    }
}
""";
}
