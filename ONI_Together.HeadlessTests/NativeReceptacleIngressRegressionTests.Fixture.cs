namespace ONI_Together.HeadlessTests;
internal static partial class NativeReceptacleIngressRegressionTests
{
    private const string Fixture = """
using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.Host.Admission;
using Shared;
using UnityEngine;
public struct Tag { public string Name;public Tag(string name){Name=name;} public bool IsValid=>!string.IsNullOrEmpty(Name);public static Tag Invalid=>default;public static bool operator==(Tag a,Tag b)=>a.Name==b.Name;public static bool operator!=(Tag a,Tag b)=>!(a==b);public override bool Equals(object o)=>o is Tag t&&this==t;public override int GetHashCode()=>Name?.GetHashCode()??0; }
public static class GameTags { public static Tag Empty=new Tag("Empty"); }
namespace UnityEngine { public class GameObject { public object Component;public HashSet<Tag> Tags=new();public bool Valid=true;public bool activeInHierarchy=true;public T GetComponent<T>()where T:class=>Component as T;public bool HasTag(Tag t)=>Tags.Contains(t); } }
public class PlantableSeed { }
public static class Assets { public static Dictionary<string,UnityEngine.GameObject> Prefabs=new();public static UnityEngine.GameObject GetPrefab(Tag t)=>Prefabs.TryGetValue(t.Name??"",out var p)?p:null; }
public static class DlcManager { public static bool Mutations;public static bool FeaturePlantMutationsEnabled()=>Mutations; }
public class PlantSubSpeciesCatalog { public static PlantSubSpeciesCatalog Instance=new();public bool IsValidPlantableSeed(Tag s,Tag f)=>f.Name=="Original"||f.Name=="Mutated"; }
public static class Grid { public static int PosToCell(UnityEngine.GameObject o)=>123; }
public class SingleEntityReceptacle {
    public UnityEngine.GameObject gameObject; public Tag requestedEntityTag,requestedEntityAdditionalFilterTag;
    public object Occupant,GetActiveRequest; public int Chores,Needs,Preview,Cancelled;public string ChoreSeed;
    public IReadOnlyList<Tag> possibleDepositObjectTags=>new[]{new Tag("CropSeed")};
    public SingleEntityReceptacle(){gameObject=new UnityEngine.GameObject(){Component=this};}
    public bool IsValidEntity(UnityEngine.GameObject p)=>p.Valid;
    public bool HasDepositTag(Tag t)=>possibleDepositObjectTags.Contains(t);
    public void RawOrder(Tag t,Tag f){requestedEntityTag=t;requestedEntityAdditionalFilterTag=f;CreateFetchChore(t,f);SetPreview(t);}
    public void CreateFetchChore(Tag t,Tag f){if(GetActiveRequest==null){GetActiveRequest=new object();ChoreSeed=t.Name;Chores++;Needs++;}}
    public virtual void SetPreview(Tag t){Preview++;}
    public virtual void CreateOrder(Tag t,Tag f){if(NativeReceptacleProposalIngress.CreateOrderPrefix(this,t,f))RawOrder(t,f);}
    public void Cancel(){GetActiveRequest=null;Cancelled++;Needs--;}
    public void CancelActiveRequest(){if(!NativeReceptacleProposalIngress.CancelPrefix(this))return;if(GetActiveRequest!=null)Cancel();requestedEntityTag=Tag.Invalid;requestedEntityAdditionalFilterTag=Tag.Invalid;SetPreview(Tag.Invalid);}
    public void OnCleanUp(){} public void OnSpawn(){} public void OnOccupantDestroyed(object data){}
}
public class PlantablePlot:SingleEntityReceptacle {
    public bool ValidPlant=true;
    public override void CreateOrder(Tag t,Tag f){if(!NativeReceptacleProposalIngress.PlantableOrderPrefix(this,t,f))return;SetPreview(t);if(ValidPlant)base.CreateOrder(t,f);else SetPreview(Tag.Invalid);}
    public void OnCopySettings(object o){}public void OnValidChanged(object o){}
}
public class ReceptacleSideScreen { public UnityEngine.GameObject gameObject=new();public int Refreshed;protected virtual void UpdateState(object o){Refreshed++;}public void OnOccupantValidChanged(object o){}public void Render1000ms(float dt){} }
public class PlanterSideScreen:ReceptacleSideScreen { public void LoadTargetSubSpeciesRequest(){} }
namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation { public static class CanonicalSessionWindow { public static bool IsOpen; } }
namespace ONI_Together.Multiplayer.GameBridge.Native.World { public class WorldHarmonyIngressBindings { public HarmonyIngressBinding Require(string id)=>new HarmonyIngressBinding(id); } }
namespace ONI_Together.Multiplayer.GameBridge.Harmony {
    public class HarmonyIngressBinding { public string TargetId;public HarmonyIngressBinding(string id){TargetId=id;} }
    public class HarmonySyncBridge {
        public bool Multiplayer;public RegistryId Execution;public string Permit;public HashSet<string> Nested=new();public int Consumed;public List<NativeProposal> Proposals=new();
        public bool HasExecutionPermitForIngress(string id)=>Permit==id;
        public bool IsExecutingRegistration(RegistryId id)=>Execution?.Equals(id)==true;
        public HarmonyCallDisposition Enter(HarmonyIngressBinding binding,Func<NativeProposal> capture){
            if(Execution!=null){if(Permit==null)throw new Exception("no exact permit");if(Consumed==0){if(Permit!=binding.TargetId)throw new Exception("wrong root");Consumed++;}else if(!Nested.Contains(binding.TargetId))throw new Exception("wrong nested");return HarmonyCallDisposition.RunOriginal;}
            if(!Multiplayer)return HarmonyCallDisposition.RunOriginal;Proposals.Add(capture());return HarmonyCallDisposition.SkipOriginal;
        }
    }
    public interface IHarmonyExecutionPermitIssuer { IDisposable PermitExecution(HarmonyIngressBinding root);IDisposable PermitExecution(HarmonyIngressBinding root,IReadOnlyList<HarmonyIngressBinding> nested); }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
    public class NativeHarmonyTargetCatalog { public System.Reflection.MethodInfo Get(string id)=>null; }
    public static class NativeHarmonyIngressValidator { internal static void RecordProposalPrefix(HarmonyLib.Harmony h,System.Reflection.MethodBase t,System.Reflection.MethodInfo p){} }
    public static class NativeHarmonyBootstrap { public static bool Installed=true;public static bool IsExecutingCanonicalTick;public static HarmonySyncBridge Bridge=new();public static bool TryGetWorldIngressBindings(out WorldHarmonyIngressBindings b,out HarmonySyncBridge bridge){b=new();bridge=Bridge;return Installed;} }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.World {
    public static class NativeWorldProposalTargetCapture { public static readonly SyncTargetId Target=SyncTargetId.Building(0,17,1,123);public static bool TryCapture(UnityEngine.GameObject o,CommandScope scope,out SyncTargetId t){t=Target;return o!=null&&scope==CommandScope.Building;} }
    public static class NativeBuildingConfigurationHandlers { static bool Matches(int id,string s)=>id==NetworkingHash.ForConfigKey(s);static void RequireKind(BuildingConfigurationCommit c,BuildingConfigurationKind k){if(c.Kind!=k)throw new InvalidOperationException();}static void RequireTrueAction(BuildingConfigurationCommit c){RequireKind(c,BuildingConfigurationKind.Boolean);if(c.NumberValue!=1)throw new InvalidOperationException();}
        /* SUPPORTED */
        /* APPLY */
        public static void Execute(PlantablePlot p,BuildingConfigurationCommit c,IHarmonyExecutionPermitIssuer permits)=>ApplyConfirmedReceptacle(p.gameObject,c,permits,new());
    }
}
public class Permits:IHarmonyExecutionPermitIssuer { public int Created;public IDisposable PermitExecution(HarmonyIngressBinding r)=>PermitExecution(r,Array.Empty<HarmonyIngressBinding>());public IDisposable PermitExecution(HarmonyIngressBinding r,IReadOnlyList<HarmonyIngressBinding> nested){var b=NativeHarmonyBootstrap.Bridge;if(b.Permit!=null)throw new Exception("nested issuer");Created++;b.Permit=r.TargetId;b.Nested=new(nested.Select(n=>n.TargetId));b.Consumed=0;return new Scope(b);}class Scope:IDisposable { HarmonySyncBridge b;public Scope(HarmonySyncBridge v){b=v;}public void Dispose(){if(b.Consumed!=1)throw new Exception("unconsumed permit");b.Permit=null;} } }
public class Admission:IBuildingConfigurationAdmissionPort { public PlantablePlot Plot;public void RequireSupported(BuildingConfigurationProposal p){if(p.ConfigurationId==NetworkingHash.ForConfigKey("ReceptacleOrder")&&!NativeBuildingConfigurationHandlers.IsSupportedReceptacleOrder(Plot,new Tag(p.TextValue),new Tag(p.SecondaryTextValue)))throw new InvalidOperationException();} }
public class Revisions:IWorldRevisionPlanningPort { public StateRevisionTransition Reserve(string id,IAuthorityPlanReservationCollector r)=>new StateRevisionTransition(0,1); }
public class WorldStatePlannerCatalog {
    internal static HostCommandPlan Plan<T>(RegistryId id,SyncTargetId target,T payload)where T:ICommandPayload=>new(new[]{new PreparedCommand(id,target,payload)});
    /* PLANNER */
    public static BuildingConfigurationCommit Confirm(Admission a,BuildingConfigurationProposal p)=>(BuildingConfigurationCommit)new BuildingConfigPlanner(new Revisions(),a).Plan(null,p,null,null).Commands.Single().Payload;
}
namespace ONI_Together.Diagnostics { public static class ProductionLog { public static void WarnEverySeconds(string key,double interval,Func<string> message){throw new Exception("unexpected UI failure: "+message());} } }
public static class ReceptacleProbe {
    static BuildingConfigurationProposal Decode(WorldProposalCodec<BuildingConfigurationProposal> codec,ImmutablePayload data){if(!codec.TryDecode(data,out var p,out var error))throw new Exception(error);return p;}
    static void Check(bool yes,string m){if(!yes)throw new Exception(m);}
    static void Reject(Action action){try{action();}catch(InvalidOperationException){return;}throw new Exception("not rejected");}
    static void Execute(PlantablePlot p,BuildingConfigurationCommit c,Permits permits){var b=NativeHarmonyBootstrap.Bridge;b.Execution=WorldContractIds.BuildingConfigCommit;try{NativeBuildingConfigurationHandlers.Execute(p,c,permits);}finally{b.Execution=null;}}
    static void Effect(PlantablePlot p,string name,Action action){NativeReceptacleProposalIngress.NativeEffectPrefix(p,typeof(SingleEntityReceptacle).GetMethod(name)??typeof(PlantablePlot).GetMethod(name),out object scope);try{action();}finally{NativeReceptacleProposalIngress.NativeEffectFinalizer(null,scope);}}
    public static void Run(){
        foreach(string id in new[]{"MealwoodSeed","BristleSeed"})Assets.Prefabs[id]=new UnityEngine.GameObject(){Component=new PlantableSeed(),Tags=new(){new Tag("CropSeed")}};
        Assets.Prefabs["Dirt"]=new UnityEngine.GameObject();
        var raw=new PlantablePlot();raw.RawOrder(new Tag("MealwoodSeed"),Tag.Invalid);raw.RawOrder(new Tag("BristleSeed"),Tag.Invalid);Check(raw.requestedEntityTag.Name!=raw.ChoreSeed,"negative native duplicate mismatch missing");
        var host=new PlantablePlot();var client=new PlantablePlot();host.CreateOrder(new Tag("MealwoodSeed"),Tag.Invalid);Check(host.Chores==1,"solo broken");host.CancelActiveRequest();
        var b=NativeHarmonyBootstrap.Bridge;b.Multiplayer=true;CanonicalSessionWindow.IsOpen=true;host=new();client=new();
        Check(!host.HasDepositTag(new Tag("MealwoodSeed"))&&NativeBuildingConfigurationHandlers.IsSupportedReceptacleOrder(host,new Tag("MealwoodSeed"),Tag.Invalid),"category seed must be accepted");
        client.CreateOrder(new Tag("MealwoodSeed"),Tag.Invalid);Check(client.Chores==0&&client.Needs==0&&client.Preview==0,"local speculative effects");
        var codec=new WorldProposalCodec<BuildingConfigurationProposal>();var p=Decode(codec,b.Proposals.Single().Payload);var admission=new Admission(){Plot=host};var c=WorldStatePlannerCatalog.Confirm(admission,p);var permits=new Permits();
        client.CreateOrder(new Tag("BristleSeed"),Tag.Invalid);var race=WorldStatePlannerCatalog.Confirm(admission,Decode(codec,b.Proposals.Last().Payload));
        Execute(host,c,permits);Execute(client,c,permits);Execute(host,race,permits);Execute(client,race,permits);Check(host.Chores==1&&client.Chores==1&&host.ChoreSeed==client.ChoreSeed,"ordered root/base continuity");
        var placement=new PlantablePlot(){ValidPlant=false};Execute(placement,c,permits);Check(placement.Chores==0,"invalid placement consumed base mutation");
        int issued=permits.Created;Execute(host,c,permits);Check(host.Chores==1&&permits.Created==issued,"duplicate consumed unneeded permit");
        client.CancelActiveRequest();Check(client.Chores==1&&client.Cancelled==0,"local cancel leaked");var cancel=Decode(codec,b.Proposals.Last().Payload);var cc=WorldStatePlannerCatalog.Confirm(admission,cancel);Execute(host,cc,permits);Execute(client,cc,permits);Check(host.Needs==0&&client.Needs==0&&client.Cancelled==1,"cancel canonical effects");Execute(host,cc,permits);
        DlcManager.Mutations=true;client.CreateOrder(new Tag("MealwoodSeed"),new Tag("Mutated"));p=Decode(codec,b.Proposals.Last().Payload);c=WorldStatePlannerCatalog.Confirm(admission,p);Check(c.TextValue=="MealwoodSeed"&&c.SecondaryTextValue=="Mutated","secondary codec/planner lost");Execute(host,c,permits);Check(host.requestedEntityAdditionalFilterTag.Name=="Mutated","native filter lost");
        Reject(()=>WorldStatePlannerCatalog.Confirm(admission,new BuildingConfigurationProposal(p.Target,p.Cell,p.ConfigurationId,p.Kind,0,0,"Dirt","",null)));
        Reject(()=>WorldStatePlannerCatalog.Confirm(admission,new BuildingConfigurationProposal(p.Target,p.Cell,p.ConfigurationId,p.Kind,0,0,"MealwoodSeed","Bad",null)));
        Assets.Prefabs["MealwoodSeed"].Valid=false;client.GetActiveRequest=null;issued=permits.Created;Execute(client,c,permits);Check(permits.Created==issued,"stale invalid should no-op");Assets.Prefabs["MealwoodSeed"].Valid=true;
        client.Occupant=new object();Execute(client,c,permits);Check(permits.Created==issued,"occupied should no-op");client.Occupant=null;
        var loaded=new PlantablePlot();Effect(loaded,"OnSpawn",()=>loaded.CreateOrder(new Tag("MealwoodSeed"),new Tag("Original")));Check(loaded.Chores==1,"loaded request must reconstruct natively");
        Effect(loaded,"OnCleanUp",()=>loaded.CancelActiveRequest());Check(loaded.Needs==0&&loaded.Cancelled==1,"stock cleanup left need/chore");
        var automatic=new PlantablePlot();Effect(automatic,"OnOccupantDestroyed",()=>automatic.CreateOrder(new Tag("MealwoodSeed"),new Tag("Original")));Check(automatic.Chores==0,"noncanonical callback leaked");NativeHarmonyBootstrap.IsExecutingCanonicalTick=true;Effect(automatic,"OnOccupantDestroyed",()=>automatic.CreateOrder(new Tag("MealwoodSeed"),new Tag("Original")));Check(automatic.Chores==1,"canonical auto-replant blocked");NativeHarmonyBootstrap.IsExecutingCanonicalTick=false;
        var copy=new PlantablePlot();b.Execution=new RegistryId(ONI_Together.Multiplayer.GameBridge.Tools.ToolContractIds.CopySettingsCommit);Effect(copy,"OnCopySettings",()=>copy.CreateOrder(new Tag("MealwoodSeed"),new Tag("Original")));b.Execution=null;Check(copy.Chores==1,"exact copy effects attempted wrong permit");
        int proposals=b.Proposals.Count;
        NativeHarmonyBootstrap.IsExecutingCanonicalTick=true;Effect(copy,"OnValidChanged",()=>NativeReceptacleProposalIngress.CancelUiInvalidSelection(copy));NativeHarmonyBootstrap.IsExecutingCanonicalTick=false;Check(copy.Cancelled==0&&b.Proposals.Count==proposals,"asymmetric local UI cancellation inside native scope");
        b.Execution=WorldContractIds.BuildingConfigCommit;using(permits.PermitExecution(new("world.config.plantable-order"),new[]{new HarmonyIngressBinding("world.config.receptacle-cancel")})){NativeReceptacleProposalIngress.PlantableOrderPrefix(null,Tag.Invalid,Tag.Invalid);NativeReceptacleProposalIngress.CancelUiInvalidSelection(copy);}b.Execution=null;Check(copy.Cancelled==0,"local UI consumed nested cancel permit");
Effect(copy,"OnValidChanged",()=>copy.CancelActiveRequest());Check(copy.Cancelled==0&&b.Proposals.Count==proposals,"local preview validity cancelled gameplay");NativeHarmonyBootstrap.IsExecutingCanonicalTick=true;Effect(copy,"OnValidChanged",()=>copy.CancelActiveRequest());NativeHarmonyBootstrap.IsExecutingCanonicalTick=false;Check(copy.Cancelled==1,"canonical validity cancellation blocked");
        NativeReceptacleProposalIngress.SetUiSubspeciesRequest(copy,new Tag("Mutated"));Check(!copy.requestedEntityAdditionalFilterTag.IsValid,"local UI serialized write");CanonicalSessionWindow.IsOpen=false;NativeReceptacleProposalIngress.SetUiSubspeciesRequest(copy,new Tag("Original"));Check(copy.requestedEntityAdditionalFilterTag.Name=="Original","solo UI write removed");b.Multiplayer=false;NativeReceptacleProposalIngress.CancelUiInvalidSelection(copy);Check(!copy.requestedEntityAdditionalFilterTag.IsValid,"solo UI cancellation removed");b.Multiplayer=true;CanonicalSessionWindow.IsOpen=true;
        b.Execution=WorldContractIds.BuildingConfigCommit;using(permits.PermitExecution(new("world.config.plantable-order"))){Check(NativeReceptacleProposalIngress.PlantableOrderPrefix(null,Tag.Invalid,Tag.Invalid),"permit must precede capture");}b.Execution=null;
        var ui=new ReceptacleSideScreen();NativeReceptacleProposalIngress.MarkPresentationDirty(copy,false);NativeReceptacleProposalIngress.PresentationRenderPostfix(ui,copy);Check(ui.Refreshed==0,"skipped order dirtied UI");NativeReceptacleProposalIngress.MarkPresentationDirty(copy,true);ui.gameObject.activeInHierarchy=false;NativeReceptacleProposalIngress.PresentationRenderPostfix(ui,copy);Check(ui.Refreshed==0,"hidden UI rebuilt");ui.gameObject.activeInHierarchy=true;NativeReceptacleProposalIngress.PresentationRenderPostfix(ui,copy);NativeReceptacleProposalIngress.PresentationRenderPostfix(ui,copy);Check(ui.Refreshed==1,"confirmed UI did not refresh exactly once");
        object outer;NativeReceptacleProposalIngress.NativeEffectPrefix(copy,typeof(SingleEntityReceptacle).GetMethod("OnSpawn"),out outer);var failure=new Exception("native");Check(ReferenceEquals(NativeReceptacleProposalIngress.NativeEffectFinalizer(failure,outer),failure),"native error swallowed");copy.CreateOrder(new Tag("MealwoodSeed"),new Tag("Original"));Check(copy.Chores==1,"native effect not unwound");
    }
}
""";
}
