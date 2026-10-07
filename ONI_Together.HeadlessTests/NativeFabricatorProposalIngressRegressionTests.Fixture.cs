namespace ONI_Together.HeadlessTests;

internal static partial class NativeFabricatorProposalIngressRegressionTests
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
        public int Cell=14; public SyncTargetId Target=SyncTargetId.Building(0,4,2,999);
        public ComplexFabricator Fabricator; public bool Live=true;
        public T GetComponent<T>() where T:class=>Fabricator as T;
    }
}
public static class Grid { public static int PosToCell(GameObject target)=>target.Cell; }
public sealed class ComplexRecipe { public string id;public ComplexRecipe(string id){this.id=id;} }
public sealed class ComplexFabricator {
    public static int MAX_QUEUE_SIZE=99,QUEUE_INFINITE=-1;
    readonly Dictionary<string,int> recipeQueueCounts=new Dictionary<string,int>();
    public GameObject gameObject=new GameObject();public ComplexRecipe[] Recipes;
    public int Refreshes;public bool FailRefresh;
    public ComplexFabricator(){gameObject.Fabricator=this;Recipes=new[]{new ComplexRecipe("MushBar"),new ComplexRecipe("Other")};foreach(var recipe in Recipes)recipeQueueCounts.Add(recipe.id,0);}
    public ComplexRecipe[] GetRecipes()=>Recipes;
    public int GetRecipeQueueCount(ComplexRecipe recipe)=>recipeQueueCounts[recipe.id];
    public void SetRecipeQueueCount(ComplexRecipe recipe,int count){
        if(!NativeFabricatorProposalIngress.SetRecipeQueueCountPrefix(this,recipe,count))return;
        SetRecipeQueueCountInternal(recipe,count);RefreshQueue();
    }
    private void SetRecipeQueueCountInternal(ComplexRecipe recipe,int count){recipeQueueCounts[recipe.id]=count;}
    public void IncrementRecipeQueueCount(ComplexRecipe recipe){
        if(!NativeFabricatorProposalIngress.IncrementRecipeQueueCountPrefix(this,recipe))return;
        if(recipeQueueCounts[recipe.id]==QUEUE_INFINITE)recipeQueueCounts[recipe.id]=0;
        else if(recipeQueueCounts[recipe.id]>=MAX_QUEUE_SIZE)recipeQueueCounts[recipe.id]=QUEUE_INFINITE;
        else recipeQueueCounts[recipe.id]++;
        RefreshQueue();
    }
    public void DecrementRecipeQueueCount(ComplexRecipe recipe,bool respectInfinite=true){
        if(!NativeFabricatorProposalIngress.DecrementRecipeQueueCountPrefix(this,recipe,respectInfinite))return;
        DecrementRecipeQueueCountInternal(recipe,respectInfinite);RefreshQueue();
    }
    private void DecrementRecipeQueueCountInternal(ComplexRecipe recipe,bool respectInfinite=true){
        if(!respectInfinite||recipeQueueCounts[recipe.id]!=QUEUE_INFINITE){
            if(recipeQueueCounts[recipe.id]==QUEUE_INFINITE)recipeQueueCounts[recipe.id]=MAX_QUEUE_SIZE;
            else if(recipeQueueCounts[recipe.id]==0)recipeQueueCounts[recipe.id]=QUEUE_INFINITE;
            else recipeQueueCounts[recipe.id]--;
        }
    }
    private void RefreshQueue(){Refreshes++;if(FailRefresh)throw new ApplicationException("native queue refresh failure");}
    public void ProductionConsumesOne(ComplexRecipe recipe){DecrementRecipeQueueCountInternal(recipe);RefreshQueue();}
    public void CopySettingsNative(ComplexRecipe recipe,int count){SetRecipeQueueCountInternal(recipe,count);RefreshQueue();}
}
namespace ONI_Together.Multiplayer.GameBridge.Native.World {
    public sealed class WorldHarmonyIngressBindings {
        public readonly Dictionary<string,HarmonyIngressBinding> Values=new Dictionary<string,HarmonyIngressBinding>();
        public HarmonyIngressBinding Require(string id)=>Values[id];
    }
    public static class NativeWorldProposalTargetCapture {
        public static bool TryCapture(GameObject target,CommandScope scope,out SyncTargetId id){id=target.Target;return target.Live&&scope==CommandScope.Building;}
    }
    internal static class NativeBuildingConfigurationHandlers {
        internal static void RequireSupportedExactTarget(GameObject target,BuildingConfigurationProposal proposal)=>NativeFabricatorQueuePolicy.RequireSupported(target,proposal);
        internal static void Apply(GameObject target,BuildingConfigurationCommit commit,IHarmonyExecutionPermitIssuer permitIssuer,WorldHarmonyIngressBindings ingress){
            /* RECIPE_BRANCH */
            throw new InvalidOperationException("unexpected generic configuration");
        }
        /* APPLY_EXACT_RECIPE */
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Native {
    public sealed class NativeTargetHandlePort {
        public GameObject Target;
        public GameObject Require(ResolvedEntityTarget target){if(!Target.Live||!Target.Target.Equals(target.TargetId))throw new InvalidOperationException("stale native target");return Target;}
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
    public static class NativeHarmonyBootstrap {
        public static bool Installed=true;public static WorldHarmonyIngressBindings Bindings;public static HarmonySyncBridge Bridge;
        public static bool TryGetWorldIngressBindings(out WorldHarmonyIngressBindings bindings,out HarmonySyncBridge bridge){bindings=Bindings;bridge=Bridge;return Installed;}
    }
}
public static class FabricatorIngressProbe {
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
        public readonly HarmonySyncBridge Bridge;public readonly Policy Policy;public readonly ComplexFabricator Fabricator=new ComplexFabricator();
        public readonly NativeTargetHandlePort Handles;readonly TargetPort targets;
        readonly IHostCommandPlanner<BuildingConfigurationProposal> planner;
        readonly NativeMutationCommandExecutor<BuildingConfigurationCommit,ResolvedEntityTarget> executor;
        long nextSequence=1;
        public Harness(){
            foreach(string id in new[]{"world.config.recipe-queue","world.config.recipe-increment","world.config.recipe-decrement"}){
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
            Handles=new NativeTargetHandlePort{Target=Fabricator.gameObject};targets=new TargetPort(Fabricator.gameObject);
            var admission=new NativeBuildingConfigurationAdmissionPort(targets,Handles);
            planner=(IHostCommandPlanner<BuildingConfigurationProposal>)Construct(typeof(WorldStatePlannerCatalog).GetNestedType("BuildingConfigPlanner",BindingFlags.NonPublic),
                new AuthoritativeWorldRevisionPlanningPort(),admission);
            var inner=(ITypedCommandExecutor<BuildingConfigurationCommit,ResolvedEntityTarget>)Construct(typeof(WorldExecutionCatalog).GetNestedType("BuildingConfigExecutor",BindingFlags.NonPublic),new NativePort(this));
            executor=new NativeMutationCommandExecutor<BuildingConfigurationCommit,ResolvedEntityTarget>(Gate,inner);Activate();
        }
        public void Activate(){NativeHarmonyBootstrap.Bridge=Bridge;NativeHarmonyBootstrap.Bindings=Bindings;NativeHarmonyBootstrap.Installed=true;}
        public ComplexRecipe Recipe=>Fabricator.Recipes[0];public int Count=>Fabricator.GetRecipeQueueCount(Recipe);
        public BuildingConfigurationProposal Decode(NativeProposal value){Check(new WorldProposalCodec<BuildingConfigurationProposal>().TryDecode(value.Payload,out var proposal,out var error),error);return proposal;}
        public BuildingConfigurationCommit Plan(BuildingConfigurationProposal proposal){var reservations=new Collector();
            var plan=planner.Plan(null,proposal,null,reservations);reservations.Commit();return (BuildingConfigurationCommit)plan.Commands.Single().Payload;}
        public CommandExecutionContext Context(BuildingConfigurationCommit command)=>new CommandExecutionContext(new ONIScheduledCommand(ProtocolCompatibility.Current,
            new CanonicalEpochGeneration(1),10,nextSequence++,new CommandKind(2102),CommandScope.Building,command.Target,LogicalPeerId.HostSystem,"fabricator-execute",
            new WorldCommandCodec<BuildingConfigurationCommit>().Encode(command),WorldContractIds.BuildingConfigCommit),new RandomScope(),CommandExecutionMode.Live);
        public void Apply(BuildingConfigurationCommit command){Activate();Check(targets.TryResolve(command.Target,out var target,out _),"invalid command target");executor.Execute(command,target,Context(command));}
        public BuildingConfigurationCommit ApplyLast(){var command=Plan(Decode(Sink.Values.Last()));Apply(command);return command;}
        public BuildingConfigurationProposal Proposal(float count,string action="",string id=null,int cell=14)=>new BuildingConfigurationProposal(Fabricator.gameObject.Target,cell,
            NetworkingHash.ForConfigKey(Recipe.id),BuildingConfigurationKind.RecipeQueue,0,count,id??Recipe.id,action,null);
    }
    public static void Run(){
        var host=new Harness();host.Fabricator.SetRecipeQueueCount(host.Recipe,2);
        Check(host.Count==2&&host.Sink.Values.Count==0,"single player setter changed behavior");
        host.Fabricator.IncrementRecipeQueueCount(host.Recipe);host.Fabricator.DecrementRecipeQueueCount(host.Recipe,false);
        Check(host.Count==2&&host.Sink.Values.Count==0,"single player plus/minus changed behavior");
        host.Policy.Mode=1;host.Fabricator.SetRecipeQueueCount(host.Recipe,0);Check(host.Count==2,"active setter mutated before execution");
        var absolute=host.ApplyLast();Check(host.Count==0,"absolute setter did not execute");
        host.Fabricator.IncrementRecipeQueueCount(host.Recipe);host.Fabricator.IncrementRecipeQueueCount(host.Recipe);
        var first=host.Sink.Values[1];var second=host.Sink.Values[2];
        Check(first.Payload.Equals(second.Payload)&&first.CausalKey!=second.CausalKey,"rapid identical clicks did not retain separate intent identities");
        var causal=new CausalCommitmentId(new CanonicalEpochGeneration(1),LogicalPeerId.HostSystem,first.CausalKey);
        Check(causal.Equals(new CausalCommitmentId(new CanonicalEpochGeneration(1),LogicalPeerId.HostSystem,first.CausalKey))
            &&!causal.Equals(new CausalCommitmentId(new CanonicalEpochGeneration(1),LogicalPeerId.HostSystem,second.CausalKey)),"transport duplicate and distinct click identities collapsed");
        var p1=host.Decode(first);var p2=host.Decode(second);Check(p1.SecondaryTextValue==NativeFabricatorQueuePolicy.Increment&&p2.NumberValue==1&&host.Count==0,"increments were captured as stale absolute values");
        var c1=host.Plan(p1);var c2=host.Plan(p2);Check(c1.Revision.CommittedRevision+1==c2.Revision.CommittedRevision,"host planner lost ordered action revisions");
        host.Apply(c1);host.Apply(c2);Check(host.Count==2&&host.Sink.Values.Count==3,"rapid clicks lost second increment or recursively captured during execution");
        var client=new Harness();client.Policy.Mode=1;client.Apply(absolute);client.Apply(c1);client.Apply(c2);
        Check(client.Count==host.Count&&client.Sink.Values.Count==0,"peer canonical replay changed queue or submitted proposals");host.Activate();
        host.Fabricator.SetRecipeQueueCount(host.Recipe,-1);host.ApplyLast();Check(host.Count==-1,"infinite setter rejected native -1");
        host.Fabricator.IncrementRecipeQueueCount(host.Recipe);host.ApplyLast();Check(host.Count==0,"infinite increment did not wrap to zero");
        host.Fabricator.DecrementRecipeQueueCount(host.Recipe,false);host.ApplyLast();Check(host.Count==-1,"zero decrement did not wrap to infinite");
        host.Fabricator.DecrementRecipeQueueCount(host.Recipe,true);host.ApplyLast();Check(host.Count==-1,"respectInfinite flag was lost");
        host.Fabricator.DecrementRecipeQueueCount(host.Recipe,false);host.ApplyLast();Check(host.Count==99,"nonrespecting infinite decrement did not yield native maximum");
        host.Fabricator.IncrementRecipeQueueCount(host.Recipe);host.ApplyLast();Check(host.Count==-1,"native maximum increment did not wrap to infinite");
        Check(new WorldCommandCodec<BuildingConfigurationCommit>().SchemaVersion==1&&new WorldProposalCodec<BuildingConfigurationProposal>().TryDecode(first.Payload,out _,out _),"queue intent changed v1 wire schema");
        int submissions=host.Sink.Values.Count;host.Fabricator.CopySettingsNative(host.Recipe,4);host.Fabricator.ProductionConsumesOne(host.Recipe);
        Check(host.Count==3&&host.Sink.Values.Count==submissions,"private copied settings or production decrement became player proposals");
        host.Policy.Mode=2;host.Fabricator.SetRecipeQueueCount(host.Recipe,9);host.Fabricator.IncrementRecipeQueueCount(host.Recipe);
        Check(host.Count==3&&host.Sink.Values.Count==submissions,"host planning mutated or submitted a nested intent");host.Policy.Mode=1;
        foreach(float bad in new[]{-2f,100f,0.5f})Reject(()=>host.Plan(host.Proposal(bad)));
        Reject(()=>host.Plan(host.Proposal(1,"unknown")));Reject(()=>host.Plan(host.Proposal(2,NativeFabricatorQueuePolicy.Increment)));
        Reject(()=>host.Plan(host.Proposal(1,NativeFabricatorQueuePolicy.Increment,"")));
        Reject(()=>host.Plan(host.Proposal(2,NativeFabricatorQueuePolicy.Decrement)));Reject(()=>host.Plan(host.Proposal(1,"","Other")));
        Reject(()=>host.Plan(host.Proposal(1,"",null,15)));host.Fabricator.gameObject.Live=false;Reject(()=>host.Plan(host.Proposal(1)));host.Fabricator.gameObject.Live=true;
        var oldFields=new BuildingConfigurationProposal(host.Fabricator.gameObject.Target,14,NetworkingHash.ForConfigKey(host.Recipe.id),BuildingConfigurationKind.RecipeQueue,0,2,"","",null);
        host.Apply(host.Plan(oldFields));Check(host.Count==2,"legacy unique recipe hash v1 lost compatibility");
        host.Fabricator.Recipes=new[]{host.Recipe,new ComplexRecipe("MUSHBAR")};Reject(()=>host.Plan(oldFields));
        host.Apply(host.Plan(host.Proposal(1)));Check(host.Count==1,"exact recipe text did not disambiguate a case-fold hash collision");
        var valid=host.Plan(host.Proposal(3));
        Reject(()=>{using(host.Gate.EnterExecution(host.Context(valid)))host.Fabricator.SetRecipeQueueCount(host.Recipe,3);});Check(host.Count==1,"unpermitted canonical setter mutated");
        Reject(()=>{using(host.Gate.EnterExecution(host.Context(valid)))using(host.Issuer.PermitExecution(host.Bindings.Require("world.config.recipe-queue")))
            host.Fabricator.IncrementRecipeQueueCount(host.Recipe);});Check(host.Count==1,"wrong ingress root permit mutated queue");
        host.Apply(valid);Check(host.Count==3,"rejected permit did not unwind");
        var fail=host.Plan(host.Proposal(4));host.Fabricator.FailRefresh=true;
        bool thrown=false;try{host.Apply(fail);}catch(ApplicationException){thrown=true;}Check(thrown&&host.Gate.Current==null,"native exception left mutation context open");
        host.Fabricator.FailRefresh=false;host.Apply(host.Plan(host.Proposal(5)));Check(host.Count==5,"native exception left exact permit active");
        Check(host.Sink.Values.Count==submissions,"executor or private effects recursively emitted proposals");
        NativeHarmonyBootstrap.Installed=false;host.Fabricator.SetRecipeQueueCount(host.Recipe,8);Check(host.Count==8,"no installed runtime blocked ordinary native behavior");
    }
}
""";
}
