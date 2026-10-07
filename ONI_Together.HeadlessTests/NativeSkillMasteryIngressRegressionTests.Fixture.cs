namespace ONI_Together.HeadlessTests;

internal static partial class NativeSkillMasteryIngressRegressionTests
{
    private const string Fixture = """
using System;
using System.Linq;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Social;
using ONI_Together.Multiplayer.Host.Admission;
namespace UnityEngine {
    public class GameObject { }
    public class Object { public static T FindAnyObjectByType<T>() where T:class => SkillsScreen.Screen as T; }
}
public class SkillsScreen {
    public static SkillsScreen Screen=new SkillsScreen(); private bool dirty;
    public bool Active=true; public bool IsActive()=>Active; public bool Dirty=>dirty;
}
namespace Database { public class Skill { public string Id; public bool deprecated; public string requiredDuplicantModel; public bool Dlc=true; public Skill(string id){Id=id;} } }
public class Skills {
    public readonly Dictionary<string,Database.Skill> All=new Dictionary<string,Database.Skill>();
    public Database.Skill TryGet(string id)=>All.TryGetValue(id,out var s)?s:null;
}
public class Db { public Skills Skills=new Skills(); static Db db=new Db(); public static Db Get()=>db; }
public class Game { public static bool IsCorrectDlcActiveForCurrentSave(Database.Skill s)=>s.Dlc; }
public class Identity { public string model="Minion"; }
public class MinionResume {
    public enum SkillMasteryConditions { NeedsSkillPoints,MissingPreviousSkill,UnableToLearn,StressWarning,SkillAptitude }
    public int Points=1,Writes,Perks,Events; public bool MissingPrerequisite,Disabled,Stress,Aptitude;
    public Identity GetIdentity=new Identity(); public FakeObject gameObject;
    public readonly Dictionary<string,bool> MasteryBySkillID=new Dictionary<string,bool>();
    public MinionResume(){gameObject=new FakeObject(this);}
    public bool HasMasteredSkill(string id)=>MasteryBySkillID.TryGetValue(id,out var mastered)&&mastered;
    public SkillMasteryConditions[] GetSkillMasteryConditions(string id) {
        var r=new List<SkillMasteryConditions>();if(Points<1)r.Add(SkillMasteryConditions.NeedsSkillPoints);
        if(MissingPrerequisite)r.Add(SkillMasteryConditions.MissingPreviousSkill);
        if(Disabled)r.Add(SkillMasteryConditions.UnableToLearn);if(Aptitude)r.Add(SkillMasteryConditions.SkillAptitude);if(Stress)r.Add(SkillMasteryConditions.StressWarning);return r.ToArray();
    }
    public bool CanMasterSkill(SkillMasteryConditions[] conditions)=>!conditions.Any(c=>c==SkillMasteryConditions.UnableToLearn||c==SkillMasteryConditions.NeedsSkillPoints||c==SkillMasteryConditions.MissingPreviousSkill);
    public void ApplySkillPerksForSkill(string id){Perks++;}
    public void TriggerMasterSkillEvents(){Events++;}
    public void RawMasterSkill(string id){if(!HasMasteredSkill(id))Points--;MasteryBySkillID[id]=true;Writes++;ApplySkillPerksForSkill(id);TriggerMasterSkillEvents();}
    public void MasterSkill(string id){bool run=NativeSkillMasteryProposalIngress.MasterSkillPrefix(this,id);if(run)RawMasterSkill(id);NativeSkillMasteryProposalIngress.MasterSkillPostfix(run);}
}
public class FakeObject:UnityEngine.GameObject { readonly MinionResume resume; public FakeObject(MinionResume r){resume=r;} public T GetComponent<T>()where T:class=>resume as T; }
public class ResolvedEntityTarget { public FakeObject Object; public ResolvedEntityTarget(MinionResume r){Object=r.gameObject;} }
namespace ONI_Together.Multiplayer.GameBridge.Native { public class NativeTargetHandlePort { public FakeObject Require(ResolvedEntityTarget target)=>target.Object; } }
namespace ONI_Together.Multiplayer.GameBridge.Social {
    public interface ISocialEntityTargetPort { bool TryResolve(SyncTargetId id,out ResolvedEntityTarget target,out string failure); }
    public class Binding { public string Id; public Binding(string id){Id=id;} }
    public class SocialHarmonyIngressBindings { public Binding SkillMastery=>new Binding("social.policy.skill-mastery"); }
}
namespace ONI_Together.Multiplayer.GameBridge.Harmony {
    public class HarmonySyncBridge {
        public bool Multiplayer; public string Permit; public int Consumed;
        public List<NativeProposal> Proposals=new List<NativeProposal>();
        public HarmonyCallDisposition Enter(Binding binding,Func<NativeProposal> capture) {
            if(Permit!=null){if(Permit!=binding.Id||Consumed!=0)throw new Exception("wrong or reused permit");Consumed++;return HarmonyCallDisposition.RunOriginal;}
            if(!Multiplayer)return HarmonyCallDisposition.RunOriginal;
            Proposals.Add(capture());return HarmonyCallDisposition.SkipOriginal;
        }
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
    public static class NativeHarmonyIngressValidator { internal static void RecordProposalPrefix(HarmonyLib.Harmony h,System.Reflection.MethodBase t,System.Reflection.MethodInfo p){} }
    public static class NativeHarmonyBootstrap {
        public static bool Installed=true;public static HarmonySyncBridge Bridge=new HarmonySyncBridge();
        public static bool TryGetSocialIngressBindings(out SocialHarmonyIngressBindings b,out HarmonySyncBridge bridge){b=new SocialHarmonyIngressBindings();bridge=Bridge;return Installed;}
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.World {
    public static class NativeWorldProposalTargetCapture {
        public static readonly SyncTargetId Target=SyncTargetId.Entity(0,17,1,123);
        public static bool TryCapture(FakeObject obj,CommandScope scope,out SyncTargetId target){target=Target;return obj!=null&&scope==CommandScope.Entity;}
    }
}
namespace ONI_Together.Diagnostics { public static class ProductionLog { public static void WarnEverySeconds(string key,double time,Func<string> message){throw new Exception("unexpected presentation fault: "+message());} } }
public class Entities:ISocialEntityTargetPort {
    public MinionResume Resume; public bool Available=true; public bool TryResolve(SyncTargetId id,out ResolvedEntityTarget target,out string failure){target=Available?new ResolvedEntityTarget(Resume):null;failure=Available?null:"missing";return Available;}
}
public class Permits {
    public int Created; public IDisposable PermitExecution(Binding binding){Created++;var b=NativeHarmonyBootstrap.Bridge;if(b.Permit!=null)throw new Exception("nested permit");b.Permit=binding.Id;b.Consumed=0;return new Scope(b);}
    class Scope:IDisposable { HarmonySyncBridge b;public Scope(HarmonySyncBridge bridge){b=bridge;}public void Dispose(){if(b.Consumed!=1)throw new Exception("unconsumed permit");b.Permit=null;} }
}
public class NativePorts {
    readonly NativeTargetHandlePort _targets=new NativeTargetHandlePort();public readonly Permits _permits=new Permits();readonly SocialHarmonyIngressBindings _ingress=new SocialHarmonyIngressBindings();
    MinionResume RequireResume(ResolvedEntityTarget target)=>_targets.Require(target).GetComponent<MinionResume>();
    /* APPLY */
}
public class PolicyPlannerCatalog {
    static HostCommandPlan Plan(RegistryId id,SyncTargetId target,ICommandPayload payload)=>new HostCommandPlan(new[]{new PreparedCommand(id,target,payload)});
    /* PLANNER */
    public static HostCommandPlan Purchase(ISkillMasteryPlanningPort port,SkillMasteryProposal p)=>new MasteryPlanner(port).Plan(null,p,null,null);
}
public static class SkillMasteryProbe {
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static void Refused(Action action,string message){try{action();}catch(InvalidOperationException){return;}throw new Exception(message);}
    public static void Run() {
        foreach(string id in new[]{"Mining1","Building1","Research1"})Db.Get().Skills.All.Add(id,new Database.Skill(id));
        var raw=new MinionResume(){Points=0};raw.RawMasterSkill("Mining1");raw.RawMasterSkill("Mining1");
        Check(raw.Points==-1&&raw.Perks==2,"negative old direct method must reproduce point bypass and duplicate perks");
        var solo=new MinionResume();solo.MasterSkill("Mining1");Check(solo.Perks==1,"single player must retain original");
        var bridge=NativeHarmonyBootstrap.Bridge;bridge.Multiplayer=true;
        var host=new MinionResume();var client=new MinionResume();var entities=new Entities(){Resume=host};var port=new NativeSkillMasteryPlanningPort(entities,new NativeTargetHandlePort());
        host.MasterSkill("Mining1");Check(host.Points==1&&host.Writes==0&&bridge.Proposals.Count==1,"submit before mutation");
        var capture=bridge.Proposals[0];Check(capture.ProposalId.Equals(SocialContractIds.SkillMasteryProposal),"route identity");
        Check(new SocialProposalCodec<SkillMasteryProposal>().TryDecode(capture.Payload,out var proposal,out var error),error);
        var target=ONI_Together.Multiplayer.GameBridge.Native.World.NativeWorldProposalTargetCapture.Target;
        Check(proposal.MinionTarget.Equals(target)&&proposal.SkillId=="Mining1","typed wire preserves target and skill");
        var plan=PolicyPlannerCatalog.Purchase(port,proposal);var commit=(SkillMasteryCommit)plan.Commands[0].Payload;
        var codec=new SocialCommandCodec<SkillMasteryCommit>();Check(codec.TryDecode(codec.Encode(commit),out commit,out error),error);
        var ports=new NativePorts();ports.SetSkillMastery(commit,new ResolvedEntityTarget(host));ports.SetSkillMastery(commit,new ResolvedEntityTarget(client));
        Check(host.Points==0&&client.Points==0&&host.Perks==1&&client.Perks==1&&host.Events==1&&client.Events==1,"paired canonical effects");
        Check(bridge.Proposals.Count==1&&bridge.Permit==null&&ports._permits.Created==2&&SkillsScreen.Screen.Dirty,"permit consumed without recursive proposal; UI dirty only after actual native execution");
        ports.SetSkillMastery(commit,new ResolvedEntityTarget(host));ports.SetSkillMastery(commit,new ResolvedEntityTarget(client));
        Check(host.Perks==1&&client.Perks==1&&ports._permits.Created==2,"duplicate does not apply perks or issue unused permit");
        var invalid=new MinionResume(){Points=0};entities.Resume=invalid;
        Refused(()=>PolicyPlannerCatalog.Purchase(port,new SkillMasteryProposal(target,"Mining1")),"points must refuse at planning");
        invalid.Points=1;invalid.MissingPrerequisite=true;
        Refused(()=>PolicyPlannerCatalog.Purchase(port,new SkillMasteryProposal(target,"Mining1")),"prerequisites must refuse");
        invalid.MissingPrerequisite=false;invalid.Disabled=true;
        Refused(()=>PolicyPlannerCatalog.Purchase(port,new SkillMasteryProposal(target,"Mining1")),"traits must refuse");
        invalid.Disabled=false;invalid.Stress=true;invalid.Aptitude=true;invalid.MasteryBySkillID["Mining1"]=false;
        PolicyPlannerCatalog.Purchase(port,new SkillMasteryProposal(target,"Mining1"));
        ports.SetSkillMastery(new SkillMasteryCommit(target,"Mining1"),new ResolvedEntityTarget(invalid));Check(invalid.Perks==1,"native stress warning still permits mastery");
        entities.Resume=new MinionResume();
        Refused(()=>PolicyPlannerCatalog.Purchase(port,new SkillMasteryProposal(target,"unknown")),"unknown DB id must refuse");
        var skill=Db.Get().Skills.All["Research1"];skill.deprecated=true;Refused(()=>port.ValidateMastery(target,"Research1"),"deprecated must refuse");
        skill.deprecated=false;skill.Dlc=false;Refused(()=>port.ValidateMastery(target,"Research1"),"DLC must refuse");
        skill.Dlc=true;skill.requiredDuplicantModel="BionicMinion";Refused(()=>port.ValidateMastery(target,"Research1"),"model must refuse");skill.requiredDuplicantModel=null;
        entities.Available=false;Refused(()=>port.ValidateMastery(target,"Mining1"),"stale lifecycle target must refuse");entities.Available=true;
        var h2=new MinionResume();var c2=new MinionResume();entities.Resume=h2;
        // Both plans are valid before either command executes; a planning-only guard cannot solve this race.
        var one=(SkillMasteryCommit)PolicyPlannerCatalog.Purchase(port,new SkillMasteryProposal(target,"Mining1")).Commands[0].Payload;
        var two=(SkillMasteryCommit)PolicyPlannerCatalog.Purchase(port,new SkillMasteryProposal(target,"Building1")).Commands[0].Payload;
        foreach(var r in new[]{h2,c2}){ports.SetSkillMastery(one,new ResolvedEntityTarget(r));ports.SetSkillMastery(two,new ResolvedEntityTarget(r));}
        Check(h2.Points==0&&c2.Points==0&&h2.Perks==1&&c2.Perks==1&&!h2.HasMasteredSkill("Building1")&&!c2.HasMasteredSkill("Building1"),"different skills competing for one point must stale no-op on both peers");
        int requests=bridge.Proposals.Count;client.MasterSkill("Building1");Check(client.Writes==1&&bridge.Proposals.Count==requests+1,"client request also waits");
        Check(capture.CausalKey!=bridge.Proposals.Last().CausalKey,"unique causal keys");
        // The prefix must let an exact canonical permit through even if the target can no longer be captured as a new player intent.
        using(new Permits().PermitExecution(new Binding("social.policy.skill-mastery"))) {
            Check(NativeSkillMasteryProposalIngress.MasterSkillPrefix(null,null)&&bridge.Consumed==1&&bridge.Proposals.Count==requests+1,"exact execution permit bypasses player capture before target reads");
        }
        SkillsScreen.Screen=new SkillsScreen();NativeSkillMasteryProposalIngress.MasterSkillPostfix(false);Check(!SkillsScreen.Screen.Dirty,"skipped original does not dirty UI");
        SkillsScreen.Screen.Active=false;NativeSkillMasteryProposalIngress.MasterSkillPostfix(true);Check(!SkillsScreen.Screen.Dirty,"hidden UI remains untouched");
        NativeHarmonyBootstrap.Installed=false;var unbound=new MinionResume();unbound.MasterSkill("Building1");Check(unbound.Writes==1&&bridge.Proposals.Count==requests+1,"missing runtime is native passthrough");
    }
}
""";
}
