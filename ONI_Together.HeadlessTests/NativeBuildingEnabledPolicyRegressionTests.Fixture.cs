namespace ONI_Together.HeadlessTests;
internal static partial class NativeBuildingEnabledPolicyRegressionTests {private const string Fixture="""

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
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
namespace UnityEngine {public class GameObject {public int Cell=14;public SyncTargetId Target=SyncTargetId.Building(0,4,2,999);public BuildingEnabledButton Button;public bool Live=true,Preview;public T GetComponent<T>()where T:class=>typeof(T)==typeof(EntityPreview)?(Preview?new EntityPreview() as T:null):Button as T??Button?.ToggleForTest as T;}}
public class EntityPreview{} public static class Grid{public static int PosToCell(GameObject target)=>target.Cell;}public static class DebugHandler{public static bool InstantBuildMode;}
public interface IToggleHandler{} public class Chore{}public class FakeBase{public UnityEngine.GameObject gameObject;public int Events;public System.Action OnTrigger;public Exception EventFailure;protected void Trigger(int id,object value){Events++;OnTrigger?.Invoke();if(EventFailure!=null)throw EventFailure;}}
public static class Prioritizable{public static void AddRef(UnityEngine.GameObject go){go.Button.Refs++;}public static void RemoveRef(UnityEngine.GameObject go){go.Button.Refs--;}}
public class Menu{public int Refreshes;public void Refresh(UnityEngine.GameObject go){Refreshes++;}} public class Game{public static Game Instance=new Game();public Menu userMenu=new Menu();}
public class Toggleable {private List<KeyValuePair<IToggleHandler,Chore>> targets=new List<KeyValuePair<IToggleHandler,Chore>>();public int Writes;public Toggleable(IToggleHandler button){targets.Add(new KeyValuePair<IToggleHandler,Chore>(button,null));}public bool IsToggleQueued(int index)=>targets[index].Value!=null;public void Toggle(int index){Writes++;targets[index]=new KeyValuePair<IToggleHandler,Chore>(targets[index].Key,IsToggleQueued(index)?null:new Chore());}public void WrongHandler(){targets[0]=new KeyValuePair<IToggleHandler,Chore>(null,null);}public void Completed(){targets[0]=new KeyValuePair<IToggleHandler,Chore>(targets[0].Key,null);}}
public class BuildingEnabledButton:FakeBase,IToggleHandler {
 private Toggleable Toggleable;private int ToggleIdx;private bool queuedToggle;public bool IsEnabled=true;public int Refs;public bool Pending=>queuedToggle;public Toggleable ToggleForTest=>Toggleable;
 public BuildingEnabledButton(){gameObject=new UnityEngine.GameObject{Button=this};Toggleable=new Toggleable(this);}public T GetComponent<T>()where T:class=>gameObject.GetComponent<T>();
 /* NATIVE_MENU */
 /* NATIVE_ON_TOGGLE */
 /* NATIVE_HANDLE */
 public void Click()=>OnMenuToggle();public void Complete(){Toggleable.Completed();HandleToggle();}public void PrepareRestore(){Toggleable.Completed();queuedToggle=false;Refs=0;IsEnabled=true;}
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {public static class CanonicalSessionWindow{public static bool IsOpen=true;}}
namespace ONI_Together.Multiplayer.GameBridge.Native {public static class NativeWorldReloadWindow{public static bool IsOpen;}}
namespace ONI_Together.Multiplayer.GameBridge.Harmony {public static class StrictBridgeForProbe {public static HarmonyCallDisposition EnterStrict(this HarmonySyncBridge bridge,HarmonyIngressBinding binding,Func<NativeProposal> capture){try{return (HarmonyCallDisposition)typeof(HarmonySyncBridge).GetMethod("EnterStrict",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(bridge,new object[]{binding,capture});}catch(TargetInvocationException e)when(e.InnerException!=null){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();throw;}}}}
namespace ONI_Together.Multiplayer.GameBridge.Native.World {
    public sealed class WorldHarmonyIngressBindings {
        public readonly Dictionary<string,HarmonyIngressBinding> Values=new Dictionary<string,HarmonyIngressBinding>();
        public HarmonyIngressBinding Require(string id)=>Values[id];
    }
    public static class NativeWorldProposalTargetCapture {
        public static int DiagnosticReads;public static bool DiagnosticFail;
        internal static string DescribeCaptureForDiagnostics(GameObject target){DiagnosticReads++;if(DiagnosticFail)throw new ApplicationException("diagnostic read failed");return "exactReferenceBound=false;niNet=192";}
        public static bool TryCapture(GameObject target,CommandScope scope,out SyncTargetId id){id=target.Target;return target.Live&&scope==CommandScope.Building;}
    }
    internal static class NativeBuildingConfigurationHandlers {
        static bool Matches(int value,string key)=>value==NetworkingHash.ForConfigKey(key);
        internal static void RequireSupportedExactTarget(GameObject target,BuildingConfigurationProposal proposal)=>NativeBuildingEnabledPolicyApi.RequireSupported(target,proposal);
        internal static void Apply(GameObject target,BuildingConfigurationCommit commit,IHarmonyExecutionPermitIssuer permitIssuer,WorldHarmonyIngressBindings ingress){
            /* ACTUAL_APPLY_ROUTE */
            throw new InvalidOperationException("unsupported configuration");
        }

    }
}
namespace ONI_Together.Diagnostics {public static class ProductionLog{public static string Last;public static bool Fail;public static void LogWarning(string line){Last=line;if(Fail)throw new ApplicationException("diagnostic log failed");}}}
namespace ONI_Together.Multiplayer.GameBridge.Native {
    public sealed class NativeTargetHandlePort {
        public GameObject Target;
        public GameObject Require(ResolvedEntityTarget target){if(!Target.Live||!Target.Target.Equals(target.TargetId))throw new InvalidOperationException("stale native target");return Target;}
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
    public static class NativeHarmonyIngressValidator {public static void RecordProposalPrefix(HarmonyLib.Harmony harmony,MethodInfo target,MethodInfo prefix){}}
    public static class NativeHarmonyBootstrap {
        public static bool Installed=true;public static bool Terminal;public static NativeMutationGate Gate;public static bool IsExecutingCanonicalTick=>Gate?.Current!=null;public static bool TerminalWorldBlocksSimulation()=>Terminal;public static WorldHarmonyIngressBindings Bindings;public static HarmonySyncBridge Bridge;
        public static bool TryGetWorldIngressBindings(out WorldHarmonyIngressBindings bindings,out HarmonySyncBridge bridge){bindings=Bindings;bridge=Bridge;return Installed;}
    }
}
public static class BuildingEnabledProbe {
    static T Construct<T>(params object[] args)=>(T)Activator.CreateInstance(typeof(T),BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,args,null);
    static object Construct(Type type,params object[] args)=>Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,args,null);
    static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    static void Reject(Action operation){try{operation();}catch(InvalidOperationException){return;}catch(ArgumentException){return;}throw new Exception("invalid fabricator operation accepted");}
    sealed class Sink:INativeProposalSink {public bool Fail;public readonly List<NativeProposal> Values=new List<NativeProposal>();public void Submit(IProposalRegistration registration,NativeProposal proposal){if(Fail)throw new InvalidOperationException("submission refused");Values.Add(proposal);}}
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
        public readonly HarmonySyncBridge Bridge;public readonly Policy Policy;public readonly BuildingEnabledButton Button=new BuildingEnabledButton();
        public readonly NativeTargetHandlePort Handles;readonly TargetPort targets;
        readonly IHostCommandPlanner<BuildingConfigurationProposal> planner;
        readonly NativeMutationCommandExecutor<BuildingConfigurationCommit,ResolvedEntityTarget> executor;
        long nextSequence=1;
        public Harness(){
            foreach(string id in new[]{"world.config.queue-toggle"}){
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
            Handles=new NativeTargetHandlePort{Target=Button.gameObject};targets=new TargetPort(Button.gameObject);
            var admission=new NativeBuildingConfigurationAdmissionPort(targets,Handles);
            planner=(IHostCommandPlanner<BuildingConfigurationProposal>)Construct(typeof(WorldStatePlannerCatalog).GetNestedType("BuildingConfigPlanner",BindingFlags.NonPublic),
                new AuthoritativeWorldRevisionPlanningPort(),admission);
            var inner=(ITypedCommandExecutor<BuildingConfigurationCommit,ResolvedEntityTarget>)Construct(typeof(WorldExecutionCatalog).GetNestedType("BuildingConfigExecutor",BindingFlags.NonPublic),new NativePort(this));
            executor=new NativeMutationCommandExecutor<BuildingConfigurationCommit,ResolvedEntityTarget>(Gate,inner);Activate();
        }
        public void Activate(){NativeHarmonyBootstrap.Bridge=Bridge;NativeHarmonyBootstrap.Bindings=Bindings;NativeHarmonyBootstrap.Installed=true;NativeHarmonyBootstrap.Gate=Gate;}

        public BuildingConfigurationProposal Decode(NativeProposal value){Check(new WorldProposalCodec<BuildingConfigurationProposal>().TryDecode(value.Payload,out var proposal,out var error),error);return proposal;}
        public BuildingConfigurationCommit Plan(BuildingConfigurationProposal proposal){var reservations=new Collector();
            var plan=planner.Plan(null,proposal,null,reservations);reservations.Commit();return (BuildingConfigurationCommit)plan.Commands.Single().Payload;}
        public CommandExecutionContext Context(BuildingConfigurationCommit command)=>new CommandExecutionContext(new ONIScheduledCommand(ProtocolCompatibility.Current,
            new CanonicalEpochGeneration(1),10,nextSequence++,new CommandKind(2102),CommandScope.Building,command.Target,LogicalPeerId.HostSystem,"fabricator-execute",
            new WorldCommandCodec<BuildingConfigurationCommit>().Encode(command),WorldContractIds.BuildingConfigCommit),new RandomScope(),CommandExecutionMode.Live);
        public void Apply(BuildingConfigurationCommit command){Activate();Check(targets.TryResolve(command.Target,out var target,out _),"invalid command target");executor.Execute(command,target,Context(command));}
        public BuildingConfigurationCommit ApplyLast(){var command=Plan(Decode(Sink.Values.Last()));Apply(command);return command;}
        public BuildingConfigurationProposal Proposal(float value,string action=NativeBuildingEnabledPolicyApi.AbsoluteEnabled,int index=0,int cell=14)=>new BuildingConfigurationProposal(Button.gameObject.Target,cell,
            NetworkingHash.ForConfigKey("QueueToggleable"),BuildingConfigurationKind.Boolean,index,value,"",action,null);
    }
    public static void Run(){
      var host=new Harness();var client=new Harness();host.Policy.Mode=client.Policy.Mode=1;host.Activate();
      host.Button.Click();Check(!host.Button.Pending&&host.Button.Refs==0&&host.Button.Events==0&&host.Button.ToggleForTest.Writes==0,"UI wrote before shared execution");
      var click=host.Plan(host.Decode(host.Sink.Values.Last()));host.Apply(click);client.Apply(click);Check(host.Button.Pending&&client.Button.Pending&&host.Button.Refs==1&&client.Button.Refs==1,"two peers did not queue full native button effects");
      host.Activate();host.Button.Click();host.Button.Click();var two=host.Sink.Values.TakeLast(2).Select(host.Decode).ToArray();Check(two[0].SecondaryTextValue==NativeBuildingEnabledPolicyApi.MenuClick&&two[0].NumberValue==0&&host.Button.Pending,"UI deltas became stale absolute queue state");foreach(var p in two){var c=host.Plan(p);host.Apply(c);client.Apply(c);}Check(host.Button.Pending&&client.Button.Pending&&host.Button.Refs==1&&client.Button.Refs==1,"two ordered clicks lost cancellation/requeue");
      host.Activate();NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,false);NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,false);NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,true);var absolute=host.Sink.Values.TakeLast(3).ToArray();Check(absolute.Select(p=>p.CausalKey).Distinct().Count()==3&&host.Button.Pending,"new absolute intents changed local state/identity");foreach(var p in absolute){var c=host.Plan(host.Decode(p));host.Apply(c);client.Apply(c);}Check(!host.Button.Pending&&!client.Button.Pending&&host.Button.IsEnabled&&client.Button.IsEnabled&&host.Button.Refs==0&&client.Button.Refs==0,"same absolute false cancelled errand or opposite true lost cancellation");
      host.Activate();NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,false);var command=host.ApplyLast();client.Apply(command);host.Button.Complete();client.Button.Complete();Check(!host.Button.IsEnabled&&!client.Button.IsEnabled&&!host.Button.Pending&&host.Button.Refs==0&&client.Button.Refs==0,"production completion did not change both actual enabled states");
      host.Activate();int submitted=host.Sink.Values.Count;host.Button.Click();var cancel=host.ApplyLast();client.Apply(cancel);Check(host.Sink.Values.Count==submitted+1,"canonical execution re-emitted a proposal");
      host.Activate();NativeWorldReloadWindow.IsOpen=true;host.Button.Click();Reject(()=>NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,true));Check(host.Sink.Values.Count==submitted+1,"unready load emitted player intent");NativeBuildingEnabledPolicyApi.RestoreQueuedToggle(host.Button);Check(host.Sink.Values.Count==submitted+1,"exact native restore was captured as user intent");NativeWorldReloadWindow.IsOpen=false;
      NativeHarmonyBootstrap.Terminal=true;int writes=host.Button.ToggleForTest.Writes;host.Button.Click();Reject(()=>NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,true));Check(host.Button.ToggleForTest.Writes==writes,"terminal menu mutated locally");NativeHarmonyBootstrap.Terminal=false;
      host.Sink.Fail=true;Reject(()=>NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,true));host.Sink.Fail=false;
      host.Policy.Mode=2;Reject(()=>NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,true));host.Policy.Mode=1;
      host.Button.gameObject.Live=false;Reject(()=>NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,true));Check(ONI_Together.Diagnostics.ProductionLog.Last.Contains("reason=no_exact_handle")&&NativeWorldProposalTargetCapture.DiagnosticReads==1,"exact capture refusal diagnostic missing");NativeWorldProposalTargetCapture.DiagnosticFail=true;ONI_Together.Diagnostics.ProductionLog.Fail=true;Exception rejectedFailure=null;try{NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,true);}catch(Exception error){rejectedFailure=error;}Check(rejectedFailure is InvalidOperationException&&rejectedFailure.Message=="Building enabled intent has no exact normal live target.","diagnostic replaced original rejection");NativeWorldProposalTargetCapture.DiagnosticFail=false;ONI_Together.Diagnostics.ProductionLog.Fail=false;host.Button.gameObject.Live=true;
      host.Button.gameObject.Preview=true;Reject(()=>NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,true));Check(ONI_Together.Diagnostics.ProductionLog.Last.Contains("reason=entity_preview"),"preview reason lost");host.Button.gameObject.Preview=false;DebugHandler.InstantBuildMode=true;Reject(()=>NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,true));Check(ONI_Together.Diagnostics.ProductionLog.Last.Contains("reason=instant_build"),"instant reason lost");DebugHandler.InstantBuildMode=false;Reject(()=>NativeBuildingEnabledPolicyApi.DispatchAbsolute(null,true));Check(ONI_Together.Diagnostics.ProductionLog.Last.Contains("reason=control_null"),"null reason lost");
      Reject(()=>host.Plan(host.Proposal(2)));Reject(()=>host.Plan(host.Proposal(1,NativeBuildingEnabledPolicyApi.MenuClick)));Reject(()=>host.Plan(host.Proposal(1,"unknown")));Reject(()=>host.Plan(host.Proposal(1,index:1)));Reject(()=>host.Plan(host.Proposal(1,cell:99)));
      host.Button.gameObject.Button=null;Reject(()=>host.Plan(host.Proposal(1,string.Empty)));host.Button.gameObject.Button=host.Button;
      NativeHarmonyBootstrap.Installed=false;int oldWrites=host.Button.ToggleForTest.Writes;host.Button.Click();Reject(()=>NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,true));Check(host.Button.ToggleForTest.Writes==oldWrites,"missing runtime fell back to local menu");NativeHarmonyBootstrap.Installed=true;
      NativeWorldReloadWindow.IsOpen=true;var unrelated=new BuildingEnabledButton();host.Button.PrepareRestore();bool callbackInvoked=false;host.Button.OnTrigger=()=>{callbackInvoked=true;unrelated.Click();};NativeBuildingEnabledPolicyApi.RestoreQueuedToggle(host.Button);Check(callbackInvoked,"restore reentrant callback did not run");Check(unrelated.ToggleForTest.Writes==0&&unrelated.Events==0&&unrelated.Refs==0,"restore scope permitted another target");
      host.Button.PrepareRestore();callbackInvoked=false;host.Button.OnTrigger=()=>callbackInvoked=true;var originalFailure=new ApplicationException("native event failure");host.Button.EventFailure=originalFailure;Exception observedFailure=null;try{NativeBuildingEnabledPolicyApi.RestoreQueuedToggle(host.Button);}catch(Exception error){observedFailure=error;}Check(callbackInvoked&&ReferenceEquals(observedFailure,originalFailure),"restore did not preserve the actual native callback exception");host.Button.OnTrigger=null;host.Button.EventFailure=null;oldWrites=host.Button.ToggleForTest.Writes;int oldEvents=host.Button.Events;host.Button.Click();Check(host.Button.ToggleForTest.Writes==oldWrites&&host.Button.Events==oldEvents,"restore exception leaked effect scope");NativeWorldReloadWindow.IsOpen=false;
      host.Button.ToggleForTest.WrongHandler();Reject(()=>NativeBuildingEnabledPolicyApi.DispatchAbsolute(host.Button,true));
      var sp=new Harness();NativeHarmonyBootstrap.Terminal=false;CanonicalSessionWindow.IsOpen=false;sp.Activate();Check(!NativeBuildingEnabledPolicyApi.DispatchAbsolute(sp.Button,false),"SP did not return native control ownership");sp.Button.Click();Check(sp.Button.Pending&&sp.Button.Refs==1&&sp.Sink.Values.Count==0,"SP native button effects changed");
    }
}

""";
}
