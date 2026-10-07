namespace ONI_Together.HeadlessTests;

internal static partial class NativeUprootProposalIngressRegressionTests
{
    private const string Fixture = """
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Host.Admission;
using UnityEngine;
using Shared;
namespace UnityEngine {
    public sealed class GameObject {
        public int Cell=14;public SyncTargetId Target=SyncTargetId.Building(0,4,2,999);public bool Live=true,Preview;public Uprootable Plant;
        public ONI_Together.Multiplayer.GameBridge.Native.NativeIdentity View=new();
        public T GetComponent<T>() where T:class=>typeof(T)==typeof(EntityPreview)?(Preview?new EntityPreview() as T:null):typeof(T)==typeof(ONI_Together.Multiplayer.GameBridge.Native.NativeIdentity)?View as T:Plant as T;
        public T AddOrGet<T>() where T:class,new()=>GetComponent<T>()??new T();
        public bool IsNullOrDestroyed()=>!Live;public int GetMyWorldId()=>Target.WorldId;public HashTag PrefabID()=>new HashTag(Target.PrefabHash);
    }
}
public sealed class HashTag{readonly int value;public HashTag(int hash){value=hash;}public override int GetHashCode()=>value;}
public sealed class EntityPreview {}
public sealed class Constructable {public GameObject gameObject=new GameObject();public int BeforeMarkWrites;
    public void PlaceDiggables(Uprootable plant){if(!NativeUprootProposalIngress.ConstructionEffectPrefix(this))return;
        BeforeMarkWrites++;plant.choreTypeIdHash="BuildUproot";NativeUprootProposalIngress.RunConstructionMark(plant,true,this);}}
public static class DebugHandler {public static bool InstantBuildMode;}
public static class Grid {public static int PosToCell(GameObject target)=>target.Cell;
    public static Dictionary<int,GameObject>[] ObjectLayers=Enumerable.Range(0,6).Select(_=>new Dictionary<int,GameObject>()).ToArray();}
public interface IDigActionEntity {void MarkForDig(bool instantOnDebug=true);}
public class Uprootable:IDigActionEntity {
    public GameObject gameObject=new GameObject();public bool Marked,Chore,Can=true,LastInstant;public int Marks,Cancels;public object choreTypeIdHash;public Action DuringMark;public bool FailMark;
    public Uprootable(){gameObject.Plant=this;}
    public bool CanUproot()=>Can;
    public void MarkForUproot(bool instantOnDebug=true){if(!NativeUprootProposalIngress.MarkPrefix(this,instantOnDebug))return;
        LastInstant=instantOnDebug;Marks++;DuringMark?.Invoke();if(FailMark)throw new ApplicationException("native mark failed");if(Can){Marked=true;Chore=true;}}
    public void MarkForDig(bool instantOnDebug=true){/* MARK_FOR_DIG */}
    public void ClickMark(){MarkForUproot();}
    protected void OnClickCancelUproot(){if(!NativeUprootProposalIngress.CancelPrefix(this))return;OnCancel(null);}
    private void OnCancel(object ignored){Cancels++;Marked=false;Chore=false;}
    public void ClickCancel()=>OnClickCancelUproot();
    public void ForceCancelUproot()=>OnCancel(null);
    public void RestoreSavedMark(){NativeUprootProposalIngress.RunNativeMark(this,true);}
}
public static class ToolParameterMenu {public static class FILTERLAYERS {public const string UPROOTPLANTS="UPROOTPLANTS";}}
public static class InterfaceTool {public static Config ActiveConfig=new Config();public class Config{public Klei.Input.DigAction DigAction=new Klei.Input.MarkCellDigAction();}}
public static class ToolMenu {public static ToolMenuValue Instance=new();public class ToolMenuValue{public PriorityValue PriorityScreen=new();}public class PriorityValue{public object GetLastSelectedPriority()=>null;}}
public class Prioritizable{public void SetMasterPriority(object value){}}
public class DragTool {protected virtual void OnDragTool(int cell,int distance){}}
public class DigTool:DragTool {
    public bool IsActiveLayer(string filter)=>filter=="UPROOTPLANTS";
    /* DIG_DRAG */
    public void PaintCell(int cell)=>OnDragTool(cell,0);
    public static GameObject PlaceDig(int cell,int delay){return null;}
}
namespace Klei.Actions {public class ActionAttribute:Attribute{public ActionAttribute(string name){}}public class ActionTypeAttribute:Attribute{public ActionTypeAttribute(string a,string b,bool c){}}}
namespace ONI_Together.Multiplayer.GameBridge.Native.World {
    public sealed class WorldHarmonyIngressBindings {
        public readonly Dictionary<string,HarmonyIngressBinding> Values=new Dictionary<string,HarmonyIngressBinding>();
        public HarmonyIngressBinding Require(string id)=>Values[id];
    }
    public static class NativeWorldProposalTargetCapture {
        public static NativeTargetHandlePort Handles;public static bool TryCapture(GameObject target,CommandScope scope,out SyncTargetId id)=>Handles.TryCapture(target,scope,out id);
    }
    internal static class NativeBuildingConfigurationHandlers {
        internal static void RequireSupportedExactTarget(GameObject target,BuildingConfigurationProposal proposal)=>NativeUprootProposalIngress.RequireSupported(target,proposal);
        internal static void Apply(GameObject target,BuildingConfigurationCommit commit,IHarmonyExecutionPermitIssuer permitIssuer,WorldHarmonyIngressBindings ingress){
            /* UPROOT_BRANCH */
            throw new InvalidOperationException("unexpected generic configuration");
        }
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Native {
    public sealed class NativeIdentity {long _netId,_lifecycleRevision;int _family;/* OBSERVE_BINDING */}
    public sealed class NativeTargetHandlePort {
        sealed class NativeTargetHandle {public ExpectedBindingDescriptor Binding;public GameObject GameObject;public NativeTargetHandle(ExpectedBindingDescriptor b,GameObject g){Binding=b;GameObject=g;}}
        readonly Dictionary<long,NativeTargetHandle> _handles=new();public GameObject Target;
        static void PrepareConstructionIdentityPrefab(EntityLifecycleIdentity i,GameObject target){}
        public void ForgetHandles()=>_handles.Clear();
        /* NATIVE_BIND */
        /* NATIVE_CAPTURE */
        /* TO_TARGET */
        public GameObject Require(ResolvedEntityTarget target){if(!Target.Live||!Target.Target.Equals(target.TargetId))throw new InvalidOperationException("stale native target");return Target;}
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
    public class NativeHarmonyTargetCatalog {public MethodInfo Get(string id)=>null;}
    public static class NativeHarmonyIngressValidator {internal static void RecordProposalPrefix(HarmonyLib.Harmony h,MethodBase t,MethodInfo p){}}
    public static class NativeHarmonyBootstrap {
        public static bool Installed=true;public static WorldHarmonyIngressBindings Bindings;public static HarmonySyncBridge Bridge;
        public static bool TryGetWorldIngressBindings(out WorldHarmonyIngressBindings bindings,out HarmonySyncBridge bridge){bindings=Bindings;bridge=Bridge;return Installed;}
    }
}
public static class UprootIngressProbe {
    static T Construct<T>(params object[] args)=>(T)Activator.CreateInstance(typeof(T),BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,args,null);
    static object Construct(Type type,params object[] args)=>Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,args,null);
    static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    static void Reject(Action operation){try{operation();}catch(InvalidOperationException){return;}catch(ArgumentException){return;}throw new Exception("invalid fabricator operation accepted");}
    sealed class Sink:INativeProposalSink {public readonly List<NativeProposal> Values=new List<NativeProposal>();public void Submit(IProposalRegistration registration,NativeProposal proposal)=>Values.Add(proposal);}
    sealed class Policy:IProductionNativeProposalIngressPolicy {
        public int Mode;readonly NativeMutationGate gate;public Policy(NativeMutationGate gate){this.gate=gate;}
        public ProductionNativeProposalIngressDisposition Resolve()=>gate.Current!=null?ProductionNativeProposalIngressDisposition.CommandExecutionRunOriginal:
            Mode==0?ProductionNativeProposalIngressDisposition.NoInstalledSessionRunOriginal:
            Mode==1?ProductionNativeProposalIngressDisposition.ActiveSubmitAndSkip:ProductionNativeProposalIngressDisposition.SkipOriginal;
    }
    sealed class RandomScope:ICommandRandomScope {
        public RandomStreamId StreamId=>RandomStreamId.Command(new CanonicalEpochGeneration(1),10,1);
        public ulong NextUInt64()=>throw new Exception("fabricator operation consumed randomness");
    }
    sealed class Collector:IAuthorityPlanReservationCollector {
        readonly List<IAuthorityPlanReservationHandle> values=new List<IAuthorityPlanReservationHandle>();
        public T ReserveAndRegister<T>(Func<T> factory) where T:IAuthorityPlanReservationResult{var result=factory();values.Add(result.Reservation);return result;}
        public void Commit(){foreach(var value in values)value.GetType().GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)
            .Single(method=>method.Name.EndsWith("CommitAfterJournalAppend",StringComparison.Ordinal)).Invoke(value,null);}
    }
    sealed class TargetPort:IWorldStateTargetPort {
        readonly GameObject target;public TargetPort(GameObject target){this.target=target;}
        public bool TryResolve(SyncTargetId id,out ResolvedEntityTarget resolved,out TargetResolutionFailure failure){
            bool valid=target.Live&&target.Target.Equals(id);resolved=valid?new ResolvedEntityTarget(id,new EntityLifecycleIdentity(id.NetId,id.LifecycleRevision,
                new EntityAllocationDescriptor(EntityFamily.Building,id.PrefabHash,id.WorldId))):null;failure=valid?TargetResolutionFailure.None:TargetResolutionFailure.Missing;return valid;
        }
    }
    sealed class NativePort:IBuildingConfigurationNativePort {
        readonly Harness host;public NativePort(Harness host){this.host=host;}
        public void Apply(BuildingConfigurationCommit command,ResolvedEntityTarget target)=>NativeBuildingConfigurationHandlers.Apply(host.Handles.Require(target),command,host.Issuer,host.Bindings);
    }
    sealed class Harness {
        public readonly NativeMutationGate Gate=new NativeMutationGate();public readonly Sink Sink=new Sink();
        public readonly WorldHarmonyIngressBindings Bindings=new WorldHarmonyIngressBindings();public readonly HarmonyExecutionPermitIssuer Issuer;
        public readonly HarmonySyncBridge Bridge;public readonly Policy Policy;public readonly Uprootable Plant=new Uprootable();
        public readonly NativeTargetHandlePort Handles;readonly TargetPort targets;
        readonly IHostCommandPlanner<BuildingConfigurationProposal> planner;
        readonly NativeMutationCommandExecutor<BuildingConfigurationCommit,ResolvedEntityTarget> executor;
        long nextSequence=1;
        public Harness(){
            foreach(string id in new[]{NativeUprootProposalIngress.MarkTarget,NativeUprootProposalIngress.CancelTarget}){
                var descriptor=new SyncMethodDescriptor("FabricatorProbe",id,new string[0],"System.Void",ProposalReturnPolicy.Void,"",id+".binding");
                Bindings.Values[id]=Construct<HarmonyIngressBinding>(id,descriptor,new[]{new HarmonyIngressRoute(WorldContractIds.BuildingConfigProposal,WorldContractIds.BuildingConfigCommit)});
            }
            Issuer=new HarmonyExecutionPermitIssuer(Bindings.Values.Values,Gate);Policy=new Policy(Gate);
            var patches=new SyncPatchRegistryBuilder();foreach(var binding in Bindings.Values.Values)
                patches.AddMethod(new SyncMethodRegistration(binding.Descriptor,new SyncMethodRegistrationMode.ClientProposal(WorldContractIds.BuildingConfigProposal,new[]{WorldContractIds.BuildingConfigCommit})));
            var registration=new ProposalRegistration<BuildingConfigurationProposal>(WorldContractIds.BuildingConfigProposal,CommandScope.Building,AuthorityPolicy.AnyReadyPeer,
                new ProposalCodecBinding<BuildingConfigurationProposal>("fabricator-probe.v1",1,65536,new WorldProposalCodec<BuildingConfigurationProposal>()),new[]{WorldContractIds.BuildingConfigCommit});
            var registry=Construct<ProposalRegistry>(new IProposalRegistration[]{registration},new SyncRegistryFingerprint(new ImmutableDigest(new byte[32])));
            Bridge=new HarmonySyncBridge(registry,patches.Freeze(),Issuer,Sink,Policy);
            Handles=new NativeTargetHandlePort{Target=Plant.gameObject};
            Handles.Bind(new EntityLifecycleIdentity(Plant.gameObject.Target.NetId,Plant.gameObject.Target.LifecycleRevision,new EntityAllocationDescriptor(EntityFamily.GenericPrefab,Plant.gameObject.Target.PrefabHash,Plant.gameObject.Target.WorldId)),Plant.gameObject);
            targets=new TargetPort(Plant.gameObject);
            var admission=new NativeBuildingConfigurationAdmissionPort(targets,Handles);
            planner=(IHostCommandPlanner<BuildingConfigurationProposal>)Construct(typeof(WorldStatePlannerCatalog).GetNestedType("BuildingConfigPlanner",BindingFlags.NonPublic),
                new AuthoritativeWorldRevisionPlanningPort(),admission);
            var inner=(ITypedCommandExecutor<BuildingConfigurationCommit,ResolvedEntityTarget>)Construct(typeof(WorldExecutionCatalog).GetNestedType("BuildingConfigExecutor",BindingFlags.NonPublic),new NativePort(this));
            executor=new NativeMutationCommandExecutor<BuildingConfigurationCommit,ResolvedEntityTarget>(Gate,inner);Activate();
        }
        public void Activate(){NativeHarmonyBootstrap.Bridge=Bridge;NativeHarmonyBootstrap.Bindings=Bindings;NativeHarmonyBootstrap.Installed=true;NativeWorldProposalTargetCapture.Handles=Handles;}
        public BuildingConfigurationProposal Decode(NativeProposal value){Check(new WorldProposalCodec<BuildingConfigurationProposal>().TryDecode(value.Payload,out var proposal,out var error),error);return proposal;}
        public BuildingConfigurationCommit Plan(BuildingConfigurationProposal proposal){var reservations=new Collector();
            var plan=planner.Plan(null,proposal,null,reservations);reservations.Commit();return (BuildingConfigurationCommit)plan.Commands.Single().Payload;}
        public CommandExecutionContext Context(BuildingConfigurationCommit command)=>new CommandExecutionContext(new ONIScheduledCommand(ProtocolCompatibility.Current,
            new CanonicalEpochGeneration(1),10,nextSequence++,new CommandKind(2102),CommandScope.Building,command.Target,LogicalPeerId.HostSystem,"fabricator-execute",
            new WorldCommandCodec<BuildingConfigurationCommit>().Encode(command),WorldContractIds.BuildingConfigCommit),new RandomScope(),CommandExecutionMode.Live);
        public void Apply(BuildingConfigurationCommit command){Activate();Check(targets.TryResolve(command.Target,out var target,out _),"invalid command target");executor.Execute(command,target,Context(command));}
        public BuildingConfigurationCommit ApplyLast(){var command=Plan(Decode(Sink.Values.Last()));Apply(command);return command;}
        public BuildingConfigurationProposal Proposal(bool cancel=false,int slider=0,int cell=14)=>new BuildingConfigurationProposal(Plant.gameObject.Target,cell,
            NetworkingHash.ForConfigKey(cancel?NativeUprootProposalIngress.CancelConfiguration:NativeUprootProposalIngress.MarkConfiguration),
            BuildingConfigurationKind.Boolean,slider,1,"","",null);
    }
    public static void Run(){
        var host=new Harness();host.Policy.Mode=0;host.Plant.ClickMark();host.Plant.ClickCancel();
        Check(!host.Plant.Marked&&host.Sink.Values.Count==0,"single player behavior changed");
        host.Policy.Mode=1;host.Handles.ForgetHandles();int beforeMissing=host.Sink.Values.Count;host.Plant.ClickMark();
        Check(!host.Plant.Marked&&host.Sink.Values.Count==beforeMissing,"an existing native identity view with no bound handle must reject capture");
        host.Handles.Bind(new EntityLifecycleIdentity(host.Plant.gameObject.Target.NetId,host.Plant.gameObject.Target.LifecycleRevision,new EntityAllocationDescriptor(EntityFamily.GenericPrefab,host.Plant.gameObject.Target.PrefabHash,host.Plant.gameObject.Target.WorldId)),host.Plant.gameObject);
        int priorMarks=host.Plant.Marks;host.Plant.ClickMark();
        Check(!host.Plant.Marked&&host.Plant.Marks==priorMarks&&host.Sink.Values.Count==1,"ordinary UI mark speculatively changed native state");
        var marked=host.Plan(host.Decode(host.Sink.Values.Last()));host.Apply(marked);Check(host.Plant.Marked&&host.Plant.LastInstant,"canonical mark lost true native argument");
        host.Plant.ClickCancel();Check(host.Plant.Marked,"ordinary UI cancel speculatively changed native state");
        var cancelled=host.Plan(host.Decode(host.Sink.Values.Last()));host.Apply(cancelled);Check(!host.Plant.Marked&&!host.Plant.Chore,"canonical cancel did not execute exact native UI callback");
        var peer=new Harness();peer.Policy.Mode=1;peer.Apply(marked);peer.Apply(cancelled);
        Check(!peer.Plant.Marked&&peer.Sink.Values.Count==0,"peer canonical replay recursively captured");host.Activate();
        host.Plant.MarkForUproot(false);var falseMark=host.Plan(host.Decode(host.Sink.Values.Last()));
        Check(falseMark.SliderIndex==1,"false Mark argument was not retained in v1 fields");host.Apply(falseMark);Check(!host.Plant.LastInstant,"false native argument became true");
        host.Plant.ForceCancelUproot();int beforeDig=host.Sink.Values.Count;
        Grid.ObjectLayers[1].Clear();Grid.ObjectLayers[5].Clear();Grid.ObjectLayers[5][14]=host.Plant.gameObject;
        new DigTool().PaintCell(14);
        Check(!host.Plant.Marked&&host.Sink.Values.Count==beforeDig+1,"normal MCP dig UPROOTPLANTS in air must capture one uproot before native PlaceDig");
        var dig=host.Plan(host.Decode(host.Sink.Values.Last()));host.Apply(dig);peer.Activate();peer.Apply(dig);
        Check(host.Plant.Marked&&peer.Plant.Marked&&host.Plant.Chore&&peer.Plant.Chore,"MCP dig uproot commit did not agree on both peers");host.Activate();
        Check(new WorldProposalCodec<BuildingConfigurationProposal>().Encode(host.Proposal()).ToArray()[0]==1&&new WorldCommandCodec<BuildingConfigurationCommit>().SchemaVersion==1,"uproot changed wire schema");
        int submissions=host.Sink.Values.Count;host.Plant.RestoreSavedMark();
        var owner=new Constructable();owner.PlaceDiggables(host.Plant);
        Check(owner.BeforeMarkWrites==1,"normal automatic construction stopped its native effects");
        Check(host.Sink.Values.Count==submissions,"native saved/automatic build mark became a player proposal");
        host.Plant.ForceCancelUproot();Check(!host.Plant.Marked&&host.Sink.Values.Count==submissions,"native Cancel event emitted a UI proposal");
        owner.gameObject.Preview=true;Check(!NativeUprootProposalIngress.ConstructionEffectPrefix(owner),"preview construction still entered native PlaceDiggables");owner.PlaceDiggables(host.Plant);
        Check(owner.BeforeMarkWrites==1&&!host.Plant.Marked,"preview performed native effects before mark or uprooted a real plant");
        host.Plant.gameObject.Preview=true;NativeUprootProposalIngress.RunNativeMark(host.Plant,true);Check(!host.Plant.Marked,"native preview acquired mark effect");host.Plant.gameObject.Preview=false;
        var other=new Uprootable();other.gameObject.Live=false;host.Plant.DuringMark=()=>other.ClickMark();
        NativeUprootProposalIngress.RunNativeMark(host.Plant,true);Check(!other.Marked,"exact receiver scope leaked to another plant");host.Plant.DuringMark=null;
        host.Plant.FailMark=true;bool thrown=false;try{NativeUprootProposalIngress.RunNativeMark(host.Plant,true);}catch(ApplicationException){thrown=true;}
        Check(thrown,"native exception was swallowed");host.Plant.FailMark=false;host.Plant.ForceCancelUproot();host.Plant.ClickMark();
        Check(!host.Plant.Marked&&host.Sink.Values.Count==submissions+1,"native exception leaked scoped receiver permission");
        foreach(int badSlider in new[]{2,3})Reject(()=>host.Plan(host.Proposal(false,badSlider)));
        Reject(()=>host.Plan(new BuildingConfigurationProposal(host.Plant.gameObject.Target,14,NetworkingHash.ForConfigKey(NativeUprootProposalIngress.MarkConfiguration),BuildingConfigurationKind.Boolean,0,0,"","",null)));
        Reject(()=>host.Plan(new BuildingConfigurationProposal(host.Plant.gameObject.Target,14,NetworkingHash.ForConfigKey(NativeUprootProposalIngress.MarkConfiguration),BuildingConfigurationKind.Boolean,0,1,"","",host.Plant.gameObject.Target)));
        Reject(()=>host.Plan(host.Proposal(true,1)));Reject(()=>host.Plan(host.Proposal(false,0,15)));
        host.Plant.Can=false;Reject(()=>host.Plan(host.Proposal()));host.Plant.Can=true;host.Plant.gameObject.Live=false;Reject(()=>host.Plan(host.Proposal()));host.Plant.gameObject.Live=true;
        var valid=host.Plan(host.Proposal());
        Reject(()=>{using(host.Gate.EnterExecution(host.Context(valid)))host.Plant.ClickMark();});
        Reject(()=>{using(host.Gate.EnterExecution(host.Context(valid)))using(host.Issuer.PermitExecution(host.Bindings.Require(NativeUprootProposalIngress.CancelTarget)))host.Plant.ClickMark();});
        host.Apply(valid);Check(host.Plant.Marked,"exact permit rejection did not unwind");
        NativeHarmonyBootstrap.Installed=false;host.Plant.ClickCancel();Check(!host.Plant.Marked,"absent runtime changed ordinary cancel");
    }
}
""";
}
