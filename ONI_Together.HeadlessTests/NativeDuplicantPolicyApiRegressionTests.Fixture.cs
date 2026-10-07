namespace ONI_Together.HeadlessTests;
internal static partial class NativeDuplicantPolicyApiRegressionTests {private const string Fixture = """
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Social;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Admission;
using UnityEngine;
namespace UnityEngine {public class GameObject {public SyncTargetId Target=SyncTargetId.Entity(0,27,1,999);public bool Live=true;public Schedulable Schedulable;public T GetComponent<T>()where T:class=>Schedulable as T;}}
public class Schedulable {public GameObject gameObject=new GameObject();public Schedulable(){gameObject.Schedulable=this;}}
public class ScheduleGroup {public string Id;public ScheduleGroup(string id){Id=id;}}
public class ScheduleBlock {public string name,GroupId;public ScheduleBlock(string name,string id){this.name=name;GroupId=id;}}
public class Schedule {public string name="Default";public bool alarmActivated=true;public int progressTimetableIdx;public List<ScheduleBlock> blocks=Enumerable.Range(0,24).Select(_=>new ScheduleBlock("Work","Worktime")).ToList();public int Writes;public void SetBlockGroup(int i,ScheduleGroup g){Writes++;blocks[i]=new ScheduleBlock(g.Id,g.Id);}public bool ShiftTimetable(bool up,int row)=>true;public void RotateBlocks(bool left,int row){}public void SetBlocksToGroupDefaults(List<ScheduleGroup>g){}public void InsertTimetable(int row,List<ScheduleBlock>b){blocks.InsertRange(row*24,b);}public void Changed(){}public void Unassign(Schedulable s){}public void Assign(Schedulable s){}}
public class ScheduleManager {public static ScheduleManager Instance=new ScheduleManager();public List<Schedule>schedules=new List<Schedule>();public Schedule GetSchedule(Schedulable s)=>schedules[0];public void AddSchedule(List<ScheduleGroup>g,string name,bool alarm){schedules.Add(new Schedule{name=name,alarmActivated=alarm});}public void DuplicateSchedule(Schedule s){schedules.Add(new Schedule{name=s.name,alarmActivated=s.alarmActivated});}public void DeleteSchedule(Schedule s){schedules.Remove(s);}}
public class Db {static Db db=new Db();public static Db Get()=>db;public Groups ScheduleGroups=new Groups();public class Groups {public List<ScheduleGroup>resources=new List<ScheduleGroup>{new ScheduleGroup("Worktime"),new ScheduleGroup("Recreation")};public List<ScheduleGroup>allGroups=>resources;public ScheduleGroup Get(string id)=>resources.Find(g=>g.Id==id);}}
namespace STRINGS {public static class UI {public static class SCHEDULESCREEN {public static string SCHEDULE_NAME_NEW="New";}}}
namespace ONI_Together.Multiplayer.GameBridge.Native {public class NativeTargetHandlePort {public GameObject Require(ResolvedEntityTarget t)=>new GameObject();}}
namespace ONI_Together.Multiplayer.GameBridge.Native.World {public static class NativeWorldProposalTargetCapture {public static bool TryCapture(GameObject o,CommandScope scope,out SyncTargetId t){t=o?.Target;return o!=null&&o.Live&&scope==CommandScope.Entity;}}}
namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {internal static class CanonicalSessionWindow {internal static bool IsOpen;}}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
 public static class NativeHarmonyBootstrap {public static bool Installed=true,Terminal,IsExecutingCanonicalTick;public static HarmonySyncBridge Bridge;public static SocialHarmonyIngressBindings Bindings;internal static bool TerminalWorldBlocksSimulation()=>Terminal;internal static bool TryGetSocialIngressBindings(out SocialHarmonyIngressBindings b,out HarmonySyncBridge h){b=Bindings;h=Bridge;return Installed;}}
 internal static partial class NativeSocialProposalIngress {/* HELPERS */}
}
public static class DupePolicyProbe {
 static void Check(bool v,string m){if(!v)throw new InvalidOperationException(m);}
 static void Reject(Action a){try{a();}catch(ArgumentException){return;}catch(InvalidOperationException){return;}throw new Exception("expected rejection");}
 static T Construct<T>(params object[] args)=>(T)Activator.CreateInstance(typeof(T),BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,args,null);
 sealed class Sink:INativeProposalSink {public List<NativeProposal>Values=new List<NativeProposal>();public void Submit(IProposalRegistration r,NativeProposal p){Values.Add(p);}}
 sealed class Policy:IProductionNativeProposalIngressPolicy {public bool Skip;public ProductionNativeProposalIngressDisposition Resolve()=>Skip?ProductionNativeProposalIngressDisposition.SkipOriginal:ProductionNativeProposalIngressDisposition.ActiveSubmitAndSkip;}
 sealed class Collector:IAuthorityPlanReservationCollector {List<IAuthorityPlanReservationHandle>v=new List<IAuthorityPlanReservationHandle>();public T ReserveAndRegister<T>(Func<T>f)where T:IAuthorityPlanReservationResult{var r=f();v.Add(r.Reservation);return r;}public void Commit(){foreach(var r in v)r.GetType().GetMethods(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public).Single(m=>m.Name.EndsWith("CommitAfterJournalAppend",StringComparison.Ordinal)).Invoke(r,null);}}
 public static void Run(){
  string[] ids={"social.schedule.add","social.schedule.duplicate","social.schedule.delete","social.schedule.name","social.schedule.alarm","social.schedule.paint","social.schedule.assignment","social.schedule.rotate","social.schedule.shift","social.policy.consumable"};
  var routes=new Dictionary<string,(ProposalRegistryId,RegistryId)>{{ids[0],(SocialContractIds.ScheduleAddProposal,SocialContractIds.ScheduleAddCommit)},{ids[1],(SocialContractIds.ScheduleAddProposal,SocialContractIds.ScheduleAddCommit)},{ids[2],(SocialContractIds.ScheduleDeleteProposal,SocialContractIds.ScheduleDeleteCommit)},{ids[3],(SocialContractIds.ScheduleDetailsProposal,SocialContractIds.ScheduleDetailsCommit)},{ids[4],(SocialContractIds.ScheduleDetailsProposal,SocialContractIds.ScheduleDetailsCommit)},{ids[5],(SocialContractIds.ScheduleBlockProposal,SocialContractIds.ScheduleBlockCommit)},{ids[6],(SocialContractIds.ScheduleAssignmentProposal,SocialContractIds.ScheduleAssignmentCommit)},{ids[7],(SocialContractIds.ScheduleRowProposal,SocialContractIds.ScheduleRowCommit)},{ids[8],(SocialContractIds.ScheduleRowProposal,SocialContractIds.ScheduleRowCommit)},{ids[9],(SocialContractIds.ConsumableMinionProposal,SocialContractIds.ConsumableMinionCommit)}};
  var bindings=new List<HarmonyIngressBinding>();var patches=new SyncPatchRegistryBuilder();
  foreach(var id in ids){var d=new SyncMethodDescriptor("Probe",id,Array.Empty<string>(),"System.Void",ProposalReturnPolicy.Void,"",id+".binding");var pair=routes[id];bindings.Add(Construct<HarmonyIngressBinding>(id,d,new[]{new HarmonyIngressRoute(pair.Item1,pair.Item2)}));patches.AddMethod(new SyncMethodRegistration(d,new SyncMethodRegistrationMode.ClientProposal(pair.Item1,new[]{pair.Item2})));}
  var registrations=new List<IProposalRegistration>();
  void Register<T>(ProposalRegistryId id,RegistryId output,CommandScope scope)where T:ICommandProposal {registrations.Add(new ProposalRegistration<T>(id,scope,AuthorityPolicy.AnyReadyPeer,new ProposalCodecBinding<T>("probe",1,65536,new SocialProposalCodec<T>()),new[]{output}));}
  Register<ScheduleAddProposal>(SocialContractIds.ScheduleAddProposal,SocialContractIds.ScheduleAddCommit,CommandScope.Global);Register<ScheduleDeleteProposal>(SocialContractIds.ScheduleDeleteProposal,SocialContractIds.ScheduleDeleteCommit,CommandScope.Global);Register<ScheduleBlockProposal>(SocialContractIds.ScheduleBlockProposal,SocialContractIds.ScheduleBlockCommit,CommandScope.Global);Register<ScheduleDetailsProposal>(SocialContractIds.ScheduleDetailsProposal,SocialContractIds.ScheduleDetailsCommit,CommandScope.Global);Register<ScheduleRowProposal>(SocialContractIds.ScheduleRowProposal,SocialContractIds.ScheduleRowCommit,CommandScope.Global);Register<ScheduleAssignmentProposal>(SocialContractIds.ScheduleAssignmentProposal,SocialContractIds.ScheduleAssignmentCommit,CommandScope.Entity);Register<ConsumableMinionProposal>(SocialContractIds.ConsumableMinionProposal,SocialContractIds.ConsumableMinionCommit,CommandScope.Entity);
  var gate=new NativeMutationGate();var sink=new Sink();var policy=new Policy();var ingress=new SocialHarmonyIngressBindings(bindings);var issuer=new HarmonyExecutionPermitIssuer(bindings,gate);var registry=Construct<ProposalRegistry>(registrations,new SyncRegistryFingerprint(new ImmutableDigest(new byte[32])));NativeHarmonyBootstrap.Bindings=ingress;NativeHarmonyBootstrap.Bridge=new HarmonySyncBridge(registry,patches.Freeze(),issuer,sink,policy);
  var host=new Schedule();var client=new Schedule();ScheduleManager.Instance.schedules.Add(host);
  Check(!NativeDuplicantPolicyApi.DispatchSchedule("setBlock",host,17,"Recreation",false,null)&&sink.Values.Count==0,"singleplayer API did not leave native behavior to MCP");
  CanonicalSessionWindow.IsOpen=true;Check(NativeDuplicantPolicyApi.DispatchSchedule("setBlock",host,17,"Recreation",false,null),"multiplayer API fell through");Check(host.blocks[17].GroupId=="Worktime"&&host.Writes==0,"proposal mutated locally");
  var codec=new SocialProposalCodec<ScheduleBlockProposal>();Check(codec.TryDecode(sink.Values.Last().Payload,out var p,out var error),error);
  var planner=(IHostCommandPlanner<ScheduleBlockProposal>)Activator.CreateInstance(typeof(SchedulePlannerCatalog).GetNestedType("BlockPlanner",BindingFlags.NonPublic),BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public,null,new object[]{new AuthoritativePolicyRevisionPlanningPort()},null);var collector=new Collector();var command=(ScheduleBlockCommit)planner.Plan(null,p,null,collector).Commands.Single().Payload;collector.Commit();
  var native=new NativeScheduleNativePort(new NativeTargetHandlePort(),issuer,ingress);native.SetBlock(command);ScheduleManager.Instance.schedules[0]=client;native.SetBlock(command);Check(host.blocks[17].GroupId==client.blocks[17].GroupId&&host.blocks[17].GroupId=="Recreation","actual native replay not equal");ScheduleManager.Instance.schedules[0]=host;
  NativeDuplicantPolicyApi.DispatchSchedule("alarm",host,0,null,false,null);Check(host.alarmActivated,"pending alarm mutated");var details=new SocialProposalCodec<ScheduleDetailsProposal>();Check(details.TryDecode(sink.Values.Last().Payload,out var detail,out error),error);Check(!detail.AlarmActivated&&detail.Kind==ScheduleDetailsKind.AlarmState,"exact alarm request lost");
  var minion=new Schedulable();NativeDuplicantPolicyApi.DispatchConsumable(minion.gameObject,"MushBar",false);Check(new SocialProposalCodec<ConsumableMinionProposal>().TryDecode(sink.Values.Last().Payload,out var food,out error)&&food.MinionTarget.Equals(minion.gameObject.Target),"consumable route lost target");
  int count=sink.Values.Count;policy.Skip=true;Check(NativeDuplicantPolicyApi.DispatchSchedule("setBlock",host,18,"Recreation",false,null)&&sink.Values.Count==count&&host.blocks[18].GroupId=="Worktime","fenced request fell through");policy.Skip=false;
  Reject(()=>NativeDuplicantPolicyApi.DispatchSchedule("create",null,0,"Custom",false,null));Reject(()=>NativeDuplicantPolicyApi.DispatchSchedule("setBlock",new Schedule(),17,"Recreation",false,null));Reject(()=>NativeDuplicantPolicyApi.DispatchSchedule("setBlock",host,24,"Recreation",false,null));minion.gameObject.Live=false;Reject(()=>NativeDuplicantPolicyApi.DispatchConsumable(minion.gameObject,"MushBar",false));
  NativeHarmonyBootstrap.Installed=false;Reject(()=>NativeDuplicantPolicyApi.DispatchSchedule("setBlock",host,17,"Recreation",false,null));NativeHarmonyBootstrap.Installed=true;CanonicalSessionWindow.IsOpen=false;NativeHarmonyBootstrap.Terminal=true;Reject(()=>NativeDuplicantPolicyApi.DispatchSchedule("setBlock",host,17,"Recreation",false,null));NativeHarmonyBootstrap.Terminal=false;
  Check(host.Writes==1&&client.Writes==1,"rejected paths performed writes");
 }
}

""";}
