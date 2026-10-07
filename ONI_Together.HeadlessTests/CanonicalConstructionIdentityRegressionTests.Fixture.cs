namespace ONI_Together.HeadlessTests;

internal static partial class CanonicalConstructionIdentityRegressionTests
{
    private const string NativeTypes = """
public class KMonoBehaviour {public GameObject gameObject;public virtual void OnPrefabInit(){}public void Subscribe(int id,System.Action<object> handler)=>gameObject.Subscribe(id,handler);}
public enum GameHashes {NewConstruction=2121280625}
public class Building {public GameObject gameObject; public BuildingDef Def; public T GetComponent<T>() where T:class=>gameObject.GetComponent<T>();}
public sealed class BuildingComplete:Building {}
public sealed class Constructable {public GameObject gameObject;}
public sealed class KAnimGraphTileVisualizer {}
public sealed class BuildingDef {public bool isUtility=true;public GameObject BuildingComplete,BuildingUnderConstruction;}
public static class Grid {public static int PosToCell(GameObject target)=>target.Cell;}
""";

    private const string EventDispatcher = """
readonly Dictionary<int,System.Action<object>> subscriptions=new Dictionary<int,System.Action<object>>();
public void Subscribe(int id,System.Action<object> handler){subscriptions.TryGetValue(id,out var previous);subscriptions[id]=previous+handler;}
public void Trigger(int id,object data){if(subscriptions.TryGetValue(id,out var handler))handler(data);}
public void RemoveIdentity(){components.Remove(typeof(NativeIdentity));subscriptions.Clear();}
""";

    private const string Probe = """
public static class ConstructionIdentityProbe {
    sealed class Reservations:ONI_Together.Multiplayer.Common.Syncing.IAuthorityPlanReservationCollector {
        public T ReserveAndRegister<T>(Func<T> factory) where T:ONI_Together.Multiplayer.Common.Syncing.IAuthorityPlanReservationResult=>factory();
    }
    static void Check(bool value,string message){if(!value)throw new Exception(message);}
    static void Reject(Action action){bool failed=false;try{action();}catch(InvalidOperationException){failed=true;}Check(failed,"invalid construction identity was accepted");}
    static LifecycleRegistry Registry()=>new LifecycleRegistry(new EntityIdAllocator(),new ONI_Together.Multiplayer.Integration.Bootstrap.ProductionLifecycleEventLedger());
    static NativeWorldLoadCompletion Host()=>new NativeWorldLoadCompletion{Purpose=NativeWorldLoadPurpose.Genesis,Capability=new TestCapability{Role=WorldLoadLifecycleRole.HostCanonicalReload}};
    static BuildingDef Def(){var def=new BuildingDef{BuildingUnderConstruction=new GameObject{PrefabHash=101},BuildingComplete=new GameObject{PrefabHash=102}};
        var building=def.BuildingComplete.AddOrGet<BuildingComplete>();building.gameObject=def.BuildingComplete;building.Def=def;return def;}
    static GameObject Object(BuildingDef def,int cell,int saved,bool complete,bool serialized=true) {
        var go=new GameObject{World=0,Cell=cell,PrefabHash=complete?102:101};
        // The native Instantiate only carries components present on its source prefab.
        if(!complete||def.BuildingComplete.GetComponent<NativeIdentity>()!=null)go.AddOrGet<NativeIdentity>();
        var prefab=go.AddOrGet<KPrefabID>();prefab.InstanceID=saved;
        if(serialized)ONI_Together.Multiplayer.GameBridge.Native.Simulation.LoadedPrefabIdentity.Loaded[prefab]=saved;
        var building=go.AddOrGet<Building>();building.gameObject=go;building.Def=def;
        if(complete){var done=go.AddOrGet<BuildingComplete>();done.gameObject=go;done.Def=def;go.AddOrGet<KAnimGraphTileVisualizer>();}
        else go.AddOrGet<Constructable>().gameObject=go;
        return go;
    }
    static EntityLifecycleIdentity Bind(LifecycleRegistry life,NativeTargetHandlePort handles,GameObject go,long id,long revision=1) {
        var identity=new EntityLifecycleIdentity(id,revision,new EntityAllocationDescriptor(EntityFamily.Building,go.PrefabHash,go.World));
        life.Admit(identity);life.Bind(identity,new ExpectedBindingDescriptor(identity));handles.Bind(identity,go);return identity;
    }
    static SyncTargetId Target(NativeTargetHandlePort handles,GameObject go){Check(handles.TryCapture(go,CommandScope.Building,out var target),"building has no exact native handle");return target;}
    static void Restore(LifecycleRegistry life,NativeTargetHandlePort handles,LifecycleRegistrySnapshot snapshot,params GameObject[] objects) {
        life.RestoreSnapshot(snapshot);life.BeginSnapshotAuthority();
        for(int i=0;i<objects.Length;i++){var entry=snapshot.Entries[i];handles.Bind(entry.Identity,objects[i]);life.BindAfterNativeRestore(entry.Identity,entry.ExpectedBinding);}
    }
    static void Complete(LifecycleRegistry life,NativeTargetHandlePort handles,GameObject completed,GameObject blueprint){
        completed.Trigger((int)GameHashes.NewConstruction,blueprint.GetComponent<Constructable>());
        // Native DeleteObject eventually cleans up any identity the event did not transfer.
        if(handles.TryCapture(blueprint,CommandScope.Building,out var old)){
            var prior=new EntityLifecycleIdentity(old.NetId,old.LifecycleRevision,new EntityAllocationDescriptor(EntityFamily.Building,old.PrefabHash,old.WorldId));
            life.BeginNativeCleanup(prior);handles.Forget(prior);life.CompleteNativeCleanup(prior);
        }
    }
    static byte[] Seal(LifecycleRegistry life)=>new ONI_Together.Multiplayer.GameBridge.Simulation.LifecycleStateHashContributor(life).CaptureCanonicalState().ToArray();
    public static void Run() {
        Components.LiveMinionIdentities.Items.Clear();Components.BuildingCompletes.Items.Clear();
        var def=Def();def.BuildingComplete.AddOrGet<NativeIdentity>(); // fresh host carries all prefabs
        var host=Registry();var hostHandles=new NativeTargetHandlePort();new NativeLifecyclePatchAdapter(host,hostHandles);
        var blueprint=Object(def,14,7,false);var prior=Bind(host,hostHandles,blueprint,10,4);var completed=Object(def,14,8,true,false);
        // A host may already reserve a future command number while the client has not received it.
        var future=new EntityLifecycleIdentity(999,1,new EntityAllocationDescriptor(EntityFamily.Building,101,0));host.Admit(future);
        long frontier=host.CaptureSnapshot().Allocator.NextNetId;
        Complete(host,hostHandles,completed,blueprint);
        var next=Target(hostHandles,completed);
        Check(next.NetId==10&&next.LifecycleRevision==5&&next.PrefabHash==102,"completion lost exact number, revision or prefab");
        Check(host.CaptureSnapshot().Allocator.NextNetId==frontier,"natural construction consumed a host reservation frontier");
        Check(!hostHandles.TryCapture(blueprint,CommandScope.Building,out _)&&blueprint.GetComponent<NativeIdentity>().NetId==0,"old blueprint remained addressable through cleanup");
        Check(host.Lookup(prior.ToTarget(CommandScope.Building)).Status==IdentityLookupStatus.RevisionMismatch,"stale blueprint target must fail closed");
        Complete(host,hostHandles,completed,blueprint);
        Check(Target(hostHandles,completed).Equals(next),"duplicate native completion changed the revision twice");
        var client=Registry();var clientHandles=new NativeTargetHandlePort();new NativeLifecyclePatchAdapter(client,clientHandles);
        var clientDef=Def();Check(clientDef.BuildingComplete.GetComponent<NativeIdentity>()==null,"client completed prefab must start outside snapshot identity coverage");
        var clientBlueprint=Object(clientDef,14,7,false);Bind(client,clientHandles,clientBlueprint,10,4);
        Check(clientDef.BuildingComplete.GetComponent<NativeIdentity>()!=null,"fresh blueprint binding did not prepare the completed prefab subscriber");
        var clientCompleted=Object(clientDef,14,8,true,false);Complete(client,clientHandles,clientCompleted,clientBlueprint);
        Check(Target(clientHandles,clientCompleted).Equals(next)&&client.CaptureSnapshot().Allocator.NextNetId==11,"completion depended on peer allocator frontier");
        client.Admit(future);
        Check(client.CaptureSnapshot().Entries.Select(entry=>entry.Identity).SequenceEqual(host.CaptureSnapshot().Entries.Select(entry=>entry.Identity)),"peer completion produced different canonical identities");
        Check(Seal(client).SequenceEqual(Seal(host)),"host-wide/client-narrow prefab coverage changed the completion lifecycle seal");
        var uncovered=Registry();var uncoveredHandles=new NativeTargetHandlePort();new NativeLifecyclePatchAdapter(uncovered,uncoveredHandles);var uncoveredDef=Def();
        var uncoveredBlueprint=Object(uncoveredDef,14,7,false);Bind(uncovered,uncoveredHandles,uncoveredBlueprint,10,4);
        uncoveredDef.BuildingComplete.RemoveIdentity();var uncoveredCompleted=Object(uncoveredDef,14,8,true,false);
        Complete(uncovered,uncoveredHandles,uncoveredCompleted,uncoveredBlueprint);uncovered.Admit(future);
        Check(uncovered.CaptureSnapshot().Entries.Single(entry=>entry.Identity.NetId==10).State==LifecycleState.Tombstoned
            && !Seal(uncovered).SequenceEqual(Seal(host)),"missing completed subscriber did not reproduce the production lifecycle-only divergence");
        var savedLife=Registry();var savedHandles=new NativeTargetHandlePort();var savedDef=Def();savedDef.isUtility=false;
        var savedBlueprint=Object(savedDef,16,70,false);Bind(savedLife,savedHandles,savedBlueprint,1);var savedSnapshot=savedLife.CaptureSnapshot();
        var loadLife=Registry();var loadHandles=new NativeTargetHandlePort();var loadDef=Def();loadDef.isUtility=false;
        Check(loadDef.BuildingComplete.GetComponent<NativeIdentity>()==null,"native snapshot must not pre-cover the future complete prefab");
        var loadedBlueprint=Object(loadDef,16,70,false);Restore(loadLife,loadHandles,savedSnapshot,loadedBlueprint);
        Check(loadDef.BuildingComplete.GetComponent<NativeIdentity>()!=null,"native snapshot blueprint rebind did not prepare the future complete prefab");
        new NativeLifecyclePatchAdapter(loadLife,loadHandles);var loadedCompleted=Object(loadDef,16,71,true,false);Complete(loadLife,loadHandles,loadedCompleted,loadedBlueprint);
        new NativeLifecyclePatchAdapter(savedLife,savedHandles);var savedCompleted=Object(savedDef,16,71,true,false);Complete(savedLife,savedHandles,savedCompleted,savedBlueprint);
        Check(Target(loadHandles,loadedCompleted).Equals(Target(savedHandles,savedCompleted))&&Seal(loadLife).SequenceEqual(Seal(savedLife)),
            "restored non-utility construction did not retain its exact event subscriber and lifecycle seal");
        // Restore an actual completed revision, then complete another blueprint after that restore.
        var snapshot=client.CaptureSnapshot();var restored=Registry();var restoredHandles=new NativeTargetHandlePort();
        restored.RestoreSnapshot(snapshot);restored.BeginSnapshotAuthority();
        var restoredComplete=Object(def,14,8,true);var completeEntry=snapshot.Entries.Single(entry=>entry.Identity.NetId==10);
        restoredHandles.Bind(completeEntry.Identity,restoredComplete);restored.BindAfterNativeRestore(completeEntry.Identity,completeEntry.ExpectedBinding);
        new NativeLifecyclePatchAdapter(restored,restoredHandles);
        Check(Target(restoredHandles,restoredComplete).Equals(next)&&restored.CaptureSnapshot().Allocator.NextNetId==frontier,"completed snapshot lost identity or allocator");
        var restoredDef=Def();Check(restoredDef.BuildingComplete.GetComponent<NativeIdentity>()==null,"restored blueprint scenario must begin without completed identity component");
        var restoredBlueprint=Object(restoredDef,15,9,false);restoredHandles.Bind(future,restoredBlueprint);restored.Bind(future,new ExpectedBindingDescriptor(future));
        var restoredNext=Object(restoredDef,15,10,true,false);Complete(restored,restoredHandles,restoredNext,restoredBlueprint);
        Check(Target(restoredHandles,restoredNext).NetId==999&&Target(restoredHandles,restoredNext).LifecycleRevision==2,"snapshot authority prevented normal native completion");
        var bad=Registry();var badHandles=new NativeTargetHandlePort();new NativeLifecyclePatchAdapter(bad,badHandles);
        var original=Object(def,20,11,false);var originalId=Bind(bad,badHandles,original,1);var foreign=Object(Def(),20,12,true,false);
        Reject(()=>NativeLifecyclePatchAdapter.OnConstructionCompleted(foreign,new Constructable{gameObject=original}));
        Check(bad.Lookup(originalId.ToTarget(CommandScope.Building)).Status==IdentityLookupStatus.Found,"invalid completion retired the live blueprint");
        var wrongCell=Object(def,21,13,true,false);Reject(()=>NativeLifecyclePatchAdapter.OnConstructionCompleted(wrongCell,new Constructable{gameObject=original}));
        var solo=Object(def,22,14,false);var soloComplete=Object(def,22,15,true,false);NativeLifecyclePatchAdapter.OnConstructionCompleted(soloComplete,new Constructable{gameObject=solo});
        Check(!badHandles.TryCapture(soloComplete,CommandScope.Building,out _),"solo completion fabricated a canonical identity");
        var ledger=new ONI_Together.Multiplayer.Integration.Bootstrap.ProductionLifecycleEventLedger();
        ledger.Record(new LifecycleEvent(LifecycleEventKind.Admitted,originalId));
        var changed=new EntityLifecycleIdentity(1,2,new EntityAllocationDescriptor(EntityFamily.Building,102,0));
        Reject(()=>ledger.Record(new LifecycleEvent(LifecycleEventKind.Bound,changed)));
        Reject(()=>ledger.Record(new LifecycleEvent(LifecycleEventKind.Admitted,changed)));
        var reservedLife=Registry();var reservedHandles=new NativeTargetHandlePort();new NativeLifecyclePatchAdapter(reservedLife,reservedHandles);
        var reservedBlueprint=Object(def,24,50,false);Bind(reservedLife,reservedHandles,reservedBlueprint,1);
        var pending=reservedLife.CreateIdentityReservationPort().Reserve(new[]{new EntityAllocationDescriptor(EntityFamily.Building,101,0)},new Reservations());
        var reservedComplete=Object(def,24,51,true,false);NativeLifecyclePatchAdapter.OnConstructionCompleted(reservedComplete,new Constructable{gameObject=reservedBlueprint});
        Check(Target(reservedHandles,reservedComplete).NetId==1&&pending.Identities[0].NetId==2,"completion touched an unpublished identity reservation");
        pending.Reservation.GetType().GetMethods(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)
            .Single(method=>method.Name.EndsWith(".AbortBeforePublication",StringComparison.Ordinal)).Invoke(pending.Reservation,null);
        Check(reservedLife.CaptureSnapshot().Allocator.NextNetId==2,"completion changed the allocator during an active reservation");
        var brokenLife=Registry();var brokenHandles=new NativeTargetHandlePort();var brokenBlueprint=Object(def,25,52,false);var brokenId=Bind(brokenLife,brokenHandles,brokenBlueprint,1);
        var brokenNext=new EntityLifecycleIdentity(1,2,new EntityAllocationDescriptor(EntityFamily.Building,102,0));
        Reject(()=>brokenLife.CompleteBuildingConstruction(brokenId,brokenNext,()=>throw new InvalidOperationException("injected native binding failure")));
        Reject(()=>brokenLife.CaptureSnapshot());Reject(()=>brokenLife.Lookup(brokenNext.ToTarget(CommandScope.Building)));

        // Loaded completed utility admission uses unique serialized ids, with zero legal.
        var genesis=Registry();var genesisHandles=new NativeTargetHandlePort();new NativeLifecyclePatchAdapter(genesis,genesisHandles);
        var zero=Object(def,30,0,true);var later=Object(def,31,20,true);var retained=Object(def,32,10,true);Bind(genesis,genesisHandles,retained,8,3);
        Components.BuildingCompletes.Items=new List<BuildingComplete>{later.GetComponent<BuildingComplete>(),retained.GetComponent<BuildingComplete>(),zero.GetComponent<BuildingComplete>()};
        var hostLoad=Host();Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(hostLoad)==2,"genesis did not admit only missing completed utilities");
        Check(Target(genesisHandles,zero).NetId==9&&Target(genesisHandles,later).NetId==10&&Target(genesisHandles,retained).LifecycleRevision==3,"genesis utilities were not assigned in exact saved-id order");
        var utilitySnapshot=genesis.CaptureSnapshot();Check(utilitySnapshot.Allocator.NextNetId==11,"genesis utility frontier is wrong");
        Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(hostLoad)==0,"genesis utility admission is not idempotent");
        foreach(var role in new[]{WorldLoadLifecycleRole.Standalone,WorldLoadLifecycleRole.HostBootstrap,WorldLoadLifecycleRole.ClientSnapshot,WorldLoadLifecycleRole.ClientCanonicalReload}){
            var ignored=Host();ignored.Capability.Role=role;Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(ignored)==0,"non-host genesis assigned utilities");}
        var join=Host();join.Purpose=NativeWorldLoadPurpose.JoinPoint;Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(join)==0,"join point locally assigned utilities");
        var peer=Registry();var peerHandles=new NativeTargetHandlePort();var peerRetained=Object(def,32,10,true);var peerZero=Object(def,30,0,true);var peerLater=Object(def,31,20,true);
        Restore(peer,peerHandles,utilitySnapshot,peerRetained,peerZero,peerLater);new NativeLifecyclePatchAdapter(peer,peerHandles);
        Check(NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(hostLoad)==0,"snapshot authority locally allocated utilities");
        Check(Target(peerHandles,peerZero).Equals(Target(genesisHandles,zero))&&Target(peerHandles,peerLater).Equals(Target(genesisHandles,later))&&Target(peerHandles,peerRetained).Equals(Target(genesisHandles,retained)),"restored utility handles differ from authority");
        Check(peer.CaptureSnapshot().Allocator.NextNetId==11,"restored utility allocator differs from authority");
        var invalid=Registry();var invalidHandles=new NativeTargetHandlePort();new NativeLifecyclePatchAdapter(invalid,invalidHandles);
        var duplicate1=Object(def,40,16,true);var duplicate2=Object(def,41,16,true);
        Components.BuildingCompletes.Items=new List<BuildingComplete>{duplicate1.GetComponent<BuildingComplete>(),duplicate2.GetComponent<BuildingComplete>()};
        Reject(()=>NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(hostLoad));Check(invalid.CaptureSnapshot().Entries.Count==0,"duplicate utility ids partially allocated");
        var unSaved=Object(def,42,17,true,false);Components.BuildingCompletes.Items=new List<BuildingComplete>{duplicate1.GetComponent<BuildingComplete>(),unSaved.GetComponent<BuildingComplete>()};
        Reject(()=>NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(hostLoad));Check(invalid.CaptureSnapshot().Entries.Count==0,"unserialized utility partially allocated");
        var actor=new MinionIdentity{gameObject=new GameObject{World=0,PrefabHash=301}};actor.gameObject.AddOrGet<KPrefabID>().InstanceID=16;
        ONI_Together.Multiplayer.GameBridge.Native.Simulation.LoadedPrefabIdentity.Loaded[actor.GetComponent<KPrefabID>()]=16;
        Components.LiveMinionIdentities.Items.Add(actor);Components.BuildingCompletes.Items=new List<BuildingComplete>{duplicate1.GetComponent<BuildingComplete>()};
        Reject(()=>NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(hostLoad));
        Check(invalid.CaptureSnapshot().Entries.Count==0&&!invalidHandles.TryCapture(duplicate1,CommandScope.Building,out _),"utility/actor collision partially admitted the host genesis");
        var exhausted=new LifecycleRegistry(new EntityIdAllocator(long.MaxValue-1),new ONI_Together.Multiplayer.Integration.Bootstrap.ProductionLifecycleEventLedger());
        var exhaustedHandles=new NativeTargetHandlePort();new NativeLifecyclePatchAdapter(exhausted,exhaustedHandles);
        var finalUtility=Object(def,43,18,true);Components.BuildingCompletes.Items=new List<BuildingComplete>{finalUtility.GetComponent<BuildingComplete>()};
        bool capacityRejected=false;try{NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(hostLoad);}catch(OverflowException){capacityRejected=true;}
        Check(capacityRejected&&exhausted.CaptureSnapshot().Entries.Count==0&&exhausted.CaptureSnapshot().Allocator.NextNetId==long.MaxValue-1,
            "combined actor and utility capacity was not checked before any genesis admission");
    }
}
""";
}
