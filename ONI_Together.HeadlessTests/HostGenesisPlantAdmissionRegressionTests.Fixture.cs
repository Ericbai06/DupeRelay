namespace ONI_Together.HeadlessTests;

internal static partial class HostGenesisPlantAdmissionRegressionTests
{
    private const string PlantFixture = """
using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using UnityEngine;
public sealed class EntityPreview {}
public sealed class KAnimGraphTileVisualizer {}
public sealed class Uprootable {public GameObject gameObject;public bool Can=false;public T GetComponent<T>()where T:class=>gameObject.GetComponent<T>();}
public sealed class BuildingDef {public bool isUtility;}
public sealed class BuildingComplete {public GameObject gameObject;public BuildingDef Def=new();public T GetComponent<T>()where T:class=>gameObject.GetComponent<T>();}
public static class Grid {public static int PosToCell(GameObject target)=>(int)Math.Floor(target.Y)*736+(int)Math.Floor(target.X);public static bool IsValidCell(int cell)=>cell>=0&&cell<736*304;}
public static class GenesisPlantProbe {
    sealed class Events:ILifecycleEventSink{public void Record(LifecycleEvent value){}}
    static void Check(bool value,string message){if(!value)throw new Exception(message);}
    static LifecycleRegistry Registry(long first=1)=>new LifecycleRegistry(new EntityIdAllocator(first),new Events());
    static NativeWorldLoadCompletion Completion(WorldLoadLifecycleRole role,NativeWorldLoadPurpose purpose=NativeWorldLoadPurpose.Genesis)=>new(){Purpose=purpose,Capability=new(){Role=role}};
    static Uprootable Plant(int saved,int hash=234,bool serialized=true){var game=new GameObject{World=0,PrefabHash=hash,LocalInstance=saved*17};
        var prefab=game.AddOrGet<KPrefabID>();prefab.InstanceID=saved;if(serialized)LoadedPrefabIdentity.Loaded[prefab]=saved;
        game.AddOrGet<NativeIdentity>();var plant=game.AddOrGet<Uprootable>();plant.gameObject=game;return plant;}
    static void Empty(){Components.LiveMinionIdentities.Items.Clear();Components.Uprootables.Items.Clear();Components.BuildingCompletes.Items.Clear();NativeLifecyclePatchAdapter.UtilityCount=0;}
    static void Refuse(Action operation){bool failed=false;try{operation();}catch(InvalidOperationException){failed=true;}catch(ArgumentException){failed=true;}catch(OverflowException){failed=true;}Check(failed,"invalid plant batch admitted");}
    public static void Run(){
        Empty();var life=Registry();var handles=new NativeTargetHandlePort();new NativeLifecyclePatchAdapter(life,handles);
        var host=Completion(WorldLoadLifecycleRole.HostCanonicalReload);var a=Plant(30);var b=Plant(10);
        Components.Uprootables.Items.AddRange(new[]{a,b});
        Check(a.gameObject.GetComponent<NativeIdentity>()!=null&&!handles.TryCapture(a.gameObject,CommandScope.Building,out _),"a component alone must not fabricate an exact live target");
        Check(Grid.PosToCell(a.gameObject)==91320,"fractional56.5/124.01 must resolve exactcell91320");
        Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host)==2,"host did not admit its two real loaded plants");
        Check(handles.TryCapture(a.gameObject,CommandScope.Building,out var at),"host a missing");Check(handles.TryCapture(b.gameObject,CommandScope.Building,out var bt)&&bt.NetId==1&&at.NetId==2,"saved ID ordering ignored or target unbound");
        Check(life.Lookup(at).Status==IdentityLookupStatus.Found&&life.Lookup(bt).Identity.Descriptor.Family==EntityFamily.GenericPrefab,"GenericPrefab plant must support exact BuildingConfig scope");
        var snapshot=life.CaptureSnapshot();Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host)==0&&life.CaptureSnapshot().Allocator.NextNetId==3,"repeated genesis minted duplicate plant identities");
        var client=Registry();client.RestoreSnapshot(snapshot);client.BeginSnapshotAuthority();var clientHandles=new NativeTargetHandlePort();new NativeLifecyclePatchAdapter(client,clientHandles);
        var peerA=Plant(30);var peerB=Plant(10);peerA.gameObject.LocalInstance=-122532;peerB.gameObject.LocalInstance=-999;
        Components.Uprootables.Items=new(){peerA,peerB};
        Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host)==0&&client.CaptureSnapshot().Allocator.NextNetId==3,"client snapshot authority minted plant IDs");
        foreach(var entry in snapshot.Entries){var peer=entry.Identity.NetId==at.NetId?peerA:peerB;peer.gameObject.GetComponent<NativeIdentity>().ObserveBinding(entry.Identity);clientHandles.Bind(entry.Identity,peer.gameObject);client.BindAfterNativeRestore(entry.Identity,entry.ExpectedBinding);}
        Check(clientHandles.TryCapture(peerA.gameObject,CommandScope.Building,out var restored)&&restored.Equals(at)&&client.Lookup(restored).Status==IdentityLookupStatus.Found,"client did not rebind host exact plant target independently of local instance IDs");
        foreach(var ignored in new[]{Completion(WorldLoadLifecycleRole.Standalone),Completion(WorldLoadLifecycleRole.ClientSnapshot),Completion(WorldLoadLifecycleRole.HostCanonicalReload,NativeWorldLoadPurpose.JoinPoint)})
            Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(ignored)==0,"non-genesis origin minted plants");
        Empty();life=Registry();handles=new();new NativeLifecyclePatchAdapter(life,handles);var good=Plant(6);var missing=Plant(7,serialized:false);Components.Uprootables.Items.AddRange(new[]{good,missing});
        Refuse(()=>NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host));Check(life.CaptureSnapshot().Entries.Count==0&&life.CaptureSnapshot().Allocator.NextNetId==1,"partial plant validation mutated registry");
        Components.Uprootables.Items=new(){Plant(8),Plant(8)};Refuse(()=>NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host));Check(life.CaptureSnapshot().Entries.Count==0,"duplicate saved IDs admitted");
        Components.Uprootables.Items=new(){Plant(9)};var actor=new MinionIdentity{gameObject=Plant(9).gameObject};Components.LiveMinionIdentities.Items.Add(actor);
        Refuse(()=>NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host));Check(life.CaptureSnapshot().Entries.Count==0,"cross-minion plant collision partially admitted");
        Empty();var preview=Plant(11);preview.gameObject.AddOrGet<EntityPreview>();var destroyed=Plant(12);destroyed.gameObject.Destroyed=true;Components.Uprootables.Items.AddRange(new[]{preview,destroyed});
        Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host)==0,"preview/destroyed plants minted live identities");
        Empty();life=Registry(long.MaxValue-2);handles=new();new NativeLifecyclePatchAdapter(life,handles);
        Components.Uprootables.Items.Add(Plant(21));Components.LiveMinionIdentities.Items.Add(new MinionIdentity{gameObject=Plant(20).gameObject});NativeLifecyclePatchAdapter.UtilityCount=1;
        Refuse(()=>NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(host));Check(life.CaptureSnapshot().Entries.Count==0&&life.CaptureSnapshot().Allocator.NextNetId==long.MaxValue-2,"joint actor/utility/plant capacity admitted a partial batch");
    }
}
""";
}
