namespace ONI_Together.HeadlessTests;

internal static partial class NativeDuplicantPriorityIngressRegressionTests
{
    private const string Fixture = """
using System;
using System.Linq;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
namespace Database { public sealed class FixtureMarker { } }
namespace UnityEngine { public class GameObject { public bool activeSelf=true; } }
public sealed class ChoreGroup { public string Id; public ChoreGroup(string id){Id=id;} }
public sealed class Groups { public List<ChoreGroup> resources = new List<ChoreGroup>{new ChoreGroup("Dig"),new ChoreGroup("Research")}; }
public sealed class Db { public Groups ChoreGroups=new Groups(); static readonly Db db=new Db(); public static Db Get()=>db; }
public sealed class ChoreConsumer {
    public FakeObject gameObject; public int Priority=3, Writes; public bool Disabled;
    public ChoreConsumer(){gameObject=new FakeObject(this);}
    public bool IsChoreGroupDisabled(ChoreGroup group)=>Disabled;
    public void SetPersonalPriority(ChoreGroup group,int value) {
        if(!NativeDuplicantPriorityProposalIngress.SetPersonalPriorityPrefix(this,group,value))return;
        Priority=value;Writes++;
    }
}
public sealed class FakeObject:UnityEngine.GameObject { public ChoreConsumer Consumer; public FakeObject(ChoreConsumer c){Consumer=c;} public T GetComponent<T>() where T:class =>Consumer as T; }
public sealed class ResolvedEntityTarget { public FakeObject Object; public ResolvedEntityTarget(ChoreConsumer c){Object=c.gameObject;} }
public sealed class Targets { public FakeObject Require(ResolvedEntityTarget target)=>target.Object; }
namespace ONI_Together.Multiplayer.GameBridge.Social {
    public sealed class Binding { public string Id; public Binding(string id){Id=id;} }
    public sealed class SocialHarmonyIngressBindings { public Binding DuplicantPriority=>new Binding("social.policy.duplicant-priority"); }
}
namespace ONI_Together.Multiplayer.GameBridge.Harmony {
    public sealed class HarmonySyncBridge {
        public bool Multiplayer; public string Permit; public int Consumed;
        public readonly List<NativeProposal> Proposals=new List<NativeProposal>();
        public HarmonyCallDisposition Enter(Binding binding,Func<NativeProposal> capture) {
            if(Permit!=null) { if(Permit!=binding.Id||Consumed!=0)throw new Exception("wrong or reused permit"); Consumed++;return HarmonyCallDisposition.RunOriginal; }
            if(!Multiplayer)return HarmonyCallDisposition.RunOriginal;
            Proposals.Add(capture());return HarmonyCallDisposition.SkipOriginal;
        }
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
    public static class NativeHarmonyBootstrap {
        public static bool Installed=true; public static HarmonySyncBridge Bridge=new HarmonySyncBridge();
        public static bool TryGetSocialIngressBindings(out SocialHarmonyIngressBindings bindings,out HarmonySyncBridge bridge){bindings=new SocialHarmonyIngressBindings();bridge=Bridge;return Installed;}
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.World {
    public static class NativeWorldProposalTargetCapture {
        public static readonly SyncTargetId Target=SyncTargetId.Entity(0,17,1,123);
        public static bool Available=true;
        public static bool TryCapture(FakeObject obj,CommandScope scope,out SyncTargetId target){target=Target;return Available&&obj!=null&&scope==CommandScope.Entity;}
    }
}
public sealed class Permits {
    public IDisposable PermitExecution(Binding binding) {
        var b=NativeHarmonyBootstrap.Bridge;if(b.Permit!=null)throw new Exception("nested permit");b.Permit=binding.Id;b.Consumed=0;return new Hold(b);
    }
    sealed class Hold:IDisposable { readonly HarmonySyncBridge b; public Hold(HarmonySyncBridge bridge){b=bridge;} public void Dispose(){b.Permit=null;if(b.Consumed!=1)throw new Exception("native setter did not consume exact permit");} }
}
public sealed class NativePorts {
    readonly Targets _targets=new Targets(); readonly Permits _permits=new Permits(); readonly SocialHarmonyIngressBindings _ingress=new SocialHarmonyIngressBindings();
    /* SET_PRIORITY */
}
public static class PersonalPriorityProbe {
    static void Check(bool value,string message){if(!value)throw new Exception(message);}
    public static void Run() {
        var host=new ChoreConsumer();var client=new ChoreConsumer();var group=Db.Get().ChoreGroups.resources[0];var b=NativeHarmonyBootstrap.Bridge;
        host.SetPersonalPriority(group,4);Check(host.Priority==4&&b.Proposals.Count==0,"single player setter must retain native behavior");
        b.Multiplayer=true;int before=host.Writes;host.SetPersonalPriority(group,5);
        Check(host.Priority==4&&host.Writes==before&&b.Proposals.Count==1,"multiplayer setter must submit before mutation");
        var captured=b.Proposals[0];Check(captured.ProposalId.Equals(SocialContractIds.DuplicantPriorityProposal),"wrong proposal identity");
        Check(new SocialProposalCodec<DuplicantPriorityProposal>().TryDecode(captured.Payload,out var proposal,out var error),error);
        Check(proposal.MinionTarget.Equals(ONI_Together.Multiplayer.GameBridge.Native.World.NativeWorldProposalTargetCapture.Target)&&proposal.ChoreGroupId=="Dig"&&proposal.Priority==5,"target, chore group and priority must survive encoding");
        var commit=new DuplicantPriorityCommit(proposal.MinionTarget,proposal.ChoreGroupId,proposal.Priority,new PolicyRevisionTransition(0,1));var ports=new NativePorts();
        ports.SetPriority(commit,new ResolvedEntityTarget(host));ports.SetPriority(commit,new ResolvedEntityTarget(client));
        Check(host.Priority==5&&client.Priority==5&&b.Proposals.Count==1&&host.Writes==before+1,"both peers apply the same priority without recursive submissions");
        var spawned=new ChoreConsumer();spawned.gameObject.activeSelf=false;
        NativeDuplicantPriorityProposalIngress.SpawnDefaultsPrefix(spawned.gameObject,out bool spawn);
        try { spawned.SetPersonalPriority(group,4); }
        finally { NativeDuplicantPriorityProposalIngress.SpawnDefaultsFinalizer(null,spawn); }
        Check(spawned.Priority==4&&b.Proposals.Count==1,"inactive spawn defaults remain native effects");
        NativeDuplicantPriorityProposalIngress.SpawnDefaultsPrefix(client.gameObject,out bool reset);
        try { client.SetPersonalPriority(group,3); }
        finally { NativeDuplicantPriorityProposalIngress.SpawnDefaultsFinalizer(null,reset); }
        Check(!reset&&client.Priority==5&&b.Proposals.Count==2,"resetting a live minion must still submit a player intent");
        client.SetPersonalPriority(group,1);Check(client.Priority==5&&b.Proposals.Count==3,"client setter also waits for canonical execution");
        Check(captured.CausalKey!=b.Proposals[2].CausalKey,"successive requests need distinct causal identity");
        client.Disabled=true;host.Disabled=true;
        NativeDuplicantPriorityProposalIngress.SpawnDefaultsPrefix(client.gameObject,out bool disabledReset);
        try { client.SetPersonalPriority(group,3); }
        finally { NativeDuplicantPriorityProposalIngress.SpawnDefaultsFinalizer(null,disabledReset); }
        Check(!disabledReset&&client.Priority==5&&b.Proposals.Count==4,"live trait-disabled reset must still wait for canonical execution");
        Check(new SocialProposalCodec<DuplicantPriorityProposal>().TryDecode(b.Proposals[3].Payload,out var resetProposal,out error),error);
        var resetCommit=new DuplicantPriorityCommit(resetProposal.MinionTarget,resetProposal.ChoreGroupId,resetProposal.Priority,new PolicyRevisionTransition(1,2));
        ports.SetPriority(resetCommit,new ResolvedEntityTarget(host));ports.SetPriority(resetCommit,new ResolvedEntityTarget(client));
        Check(host.Priority==3&&client.Priority==3&&host.Disabled&&client.Disabled&&b.Proposals.Count==4&&b.Permit==null,"disabled groups retain their trait gate while both peers apply stored reset priorities without recursion");
        var nativeError=new Exception("spawn-default probe");
        NativeDuplicantPriorityProposalIngress.SpawnDefaultsPrefix(spawned.gameObject,out bool outerSpawn);
        NativeDuplicantPriorityProposalIngress.SpawnDefaultsPrefix(spawned.gameObject,out bool innerSpawn);
        Check(ReferenceEquals(nativeError,NativeDuplicantPriorityProposalIngress.SpawnDefaultsFinalizer(nativeError,innerSpawn)),"spawn finalizer must preserve the native exception");
        try { spawned.SetPersonalPriority(group,3); }
        finally { NativeDuplicantPriorityProposalIngress.SpawnDefaultsFinalizer(null,outerSpawn); }
        Check(spawned.Priority==3&&b.Proposals.Count==4,"nested spawn default bracket must retain its outer scope");
        client.SetPersonalPriority(group,2);
        Check(client.Priority==3&&b.Proposals.Count==5,"failed nested spawn bracket must restore subsequent player proposal capture");
        NativeHarmonyBootstrap.Installed=false;client.Disabled=false;client.SetPersonalPriority(group,2);
        Check(client.Priority==2&&b.Proposals.Count==5,"no runtime remains native passthrough");
    }
}
""";
}
