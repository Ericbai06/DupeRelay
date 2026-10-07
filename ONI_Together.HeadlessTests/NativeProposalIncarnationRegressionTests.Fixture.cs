namespace ONI_Together.HeadlessTests;

internal static partial class NativeProposalIncarnationRegressionTests
{
    private const string Fixture = """
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Admission;

/* RECORD */
/* SNAPSHOT */
/* OUTCOME */
public sealed class AuthorityDispatchHandoff {}
public sealed class SequenceAllocation {}
public sealed class AuthorityFrameSubmission {public AuthorityFrame Frame;}
public sealed class AuthorityPlanReservationTransaction {public void AbortBeforePublication(){}}
public sealed class PreparedProposal {public TrustedProposalIngress Ingress;}

// Only the external planning/publication boundaries are stand-ins. The entire
// production causal admission method below is extracted at test execution.
public sealed class HostCommitProbe {
    sealed class Seed {public Position Position=new Position();}
    sealed class Position {public CanonicalEpochGeneration CanonicalGeneration=new CanonicalEpochGeneration(1);}
    sealed class Cut {public bool BlocksAdmissions;}
    sealed class Scheduler {public long CurrentTick=354930;}
    sealed class Admission {
        public int Calls;
        public bool TryPrepare(TrustedProposalIngress ingress,HostPlanningSnapshot view,AuthorityPlanReservationTransaction reservations,
            out PreparedProposal prepared,out CommandRejection rejection) {
            Calls++;prepared=new PreparedProposal{Ingress=ingress};rejection=null;return true;
        }
    }
    readonly Seed _seed=new Seed();readonly Cut _cut=new Cut();readonly Scheduler _scheduler=new Scheduler();
    readonly Admission _admission=new Admission();bool _terminal;
    readonly Dictionary<CausalCommitmentId,CausalCommitRecord> _causal=new Dictionary<CausalCommitmentId,CausalCommitRecord>();
    public int Publications;public int Plans=>_admission.Calls;
    public HostCommitProbe(){}
    public HostCommitProbe(HostCommitProbe retained) {foreach(var pair in retained._causal)_causal.Add(pair.Key,pair.Value);}
    void EnsureActive(){if(_terminal)throw new InvalidOperationException("terminal");}
    void MarkTerminal()=>_terminal=true;
    void PrepareCommandFrames(PreparedProposal prepared,ICollection<SequenceAllocation> allocations,
        ICollection<ONIScheduledCommand> commands,ICollection<AuthorityFrameSubmission> submissions) {
        commands.Add(new ONIScheduledCommand(ProtocolCompatibility.Current,new CanonicalEpochGeneration(1),354931,Plans,
            new CommandKind(2106),CommandScope.Global,SyncTargetId.Global(),prepared.Ingress.Identity.SourcePeer,
            prepared.Ingress.Intent.CausalKey,prepared.Ingress.Intent.ProposalBytes,WorldContractIds.GameplaySpeedCommit));
    }
    void PublishCommandPlan(AuthorityPlanReservationTransaction reservations,IReadOnlyList<AuthorityFrameSubmission> submissions,
        IReadOnlyList<SequenceAllocation> allocations,IReadOnlyList<ONIScheduledCommand> commands,ICollection<AuthorityDispatchHandoff> handoffs){Publications++;}
    public AuthorityProposalOutcome Commit(TrustedProposalIngress ingress)=>CommitProposalLocked(ingress,new List<AuthorityDispatchHandoff>());
    /* COMMIT */
    /* CAUSAL_ID */
}

public static class ProposalIncarnationProbe {
    static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    static T Construct<T>(params object[] args)=>(T)Activator.CreateInstance(typeof(T),BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,args,null);
    sealed class Sink:INativeProposalSink {public readonly List<NativeProposal> Values=new List<NativeProposal>();public void Submit(IProposalRegistration registration,NativeProposal proposal)=>Values.Add(proposal);}
    sealed class Policy:IProductionNativeProposalIngressPolicy {public ProductionNativeProposalIngressDisposition Resolve()=>ProductionNativeProposalIngressDisposition.ActiveSubmitAndSkip;}
    static TrustedProposalIngress Receive(NativeProposal proposal,int connection) {
        var codec=new ClientIntentEnvelopeCodec(1,65536,CanonicalWireProtocol.MaximumRegularEnvelopeBytes);
        var bytes=codec.Encode(new ClientIntentEnvelope(proposal.ProposalId,proposal.CausalKey,proposal.Payload));
        Check(codec.TryDecode(bytes,out var envelope,out var error),"wire rejected incarnation key: "+error);
        Check(envelope.CausalKey==proposal.CausalKey&&envelope.ProposalBytes.Digest.Equals(proposal.Payload.Digest),"transport rewrote retry identity or bytes");
        return new TrustedProposalIngress(new TrustedProposalIdentity(new LogicalPeerId("same-client"),
            new ConnectionBinding("connection-"+connection,"binding-"+connection,new ConnectionGeneration(connection),"same-client")),envelope.ToIntent());
    }
    static (HarmonySyncBridge,HarmonyIngressBinding,Sink) Bridge() {
        var descriptor=new SyncMethodDescriptor("IncarnationProbe","SetSpeed",Array.Empty<string>(),"System.Void",ProposalReturnPolicy.Void,"","incarnation.binding");
        var binding=Construct<HarmonyIngressBinding>("incarnation.speed",descriptor,new[]{new HarmonyIngressRoute(WorldContractIds.GameplaySpeedProposal,WorldContractIds.GameplaySpeedCommit)});
        var patches=new SyncPatchRegistryBuilder();patches.AddMethod(new SyncMethodRegistration(descriptor,
            new SyncMethodRegistrationMode.ClientProposal(WorldContractIds.GameplaySpeedProposal,new[]{WorldContractIds.GameplaySpeedCommit})));
        var registration=new ProposalRegistration<GameplaySpeedProposal>(WorldContractIds.GameplaySpeedProposal,CommandScope.Global,AuthorityPolicy.AnyReadyPeer,
            new ProposalCodecBinding<GameplaySpeedProposal>("incarnation.speed.v2",2,65536,new WorldProposalCodec<GameplaySpeedProposal>()),new[]{WorldContractIds.GameplaySpeedCommit});
        var registry=Construct<ProposalRegistry>(new IProposalRegistration[]{registration},new SyncRegistryFingerprint(new ImmutableDigest(new byte[32])));
        var sink=new Sink();return(new HarmonySyncBridge(registry,patches.Freeze(),new HarmonyExecutionPermitIssuer(new[]{binding},new NativeMutationGate()),sink,new Policy()),binding,sink);
    }
    static NativeProposal Capture(NativeProposalCausalKeySource source,GameplaySpeed speed) {
        var (bridge,binding,sink)=Bridge();
        Check(bridge.Enter(binding,()=>new NativeProposal(WorldContractIds.GameplaySpeedProposal,source.Next(WorldContractIds.GameplaySpeedProposal),
            new WorldProposalCodec<GameplaySpeedProposal>().Encode(new GameplaySpeedProposal(speed))))==HarmonyCallDisposition.SkipOriginal,"real bridge escaped speculative mutation");
        Check(sink.Values.Count==1,"real bridge failed to capture one intent");return sink.Values.Single();
    }
    public static void Run() {
        var firstProcess=new NativeProposalCausalKeySource(Guid.Parse("11111111-1111-1111-1111-111111111111"));
        var restartedProcess=new NativeProposalCausalKeySource(Guid.Parse("22222222-2222-2222-2222-222222222222"));
        var old=Capture(firstProcess,GameplaySpeed.Normal);var fresh=Capture(restartedProcess,GameplaySpeed.Triple);
        Check(old.CausalKey.EndsWith(":1")&&fresh.CausalKey.EndsWith(":1")&&old.CausalKey!=fresh.CausalKey,"restarted producer reused the first counter identity");
        var host=new HostCommitProbe();var acceptedOld=host.Commit(Receive(old,1));var acceptedFresh=host.Commit(Receive(fresh,2));
        Check(acceptedOld.IsAccepted&&acceptedFresh.IsAccepted&&host.Publications==2&&host.Plans==2,"same peer and canonical generation rejected independent proposer histories");
        Check(ReferenceEquals(host.Commit(Receive(old,3)),acceptedOld)&&ReferenceEquals(host.Commit(Receive(fresh,3)),acceptedFresh)
            &&host.Publications==2&&host.Plans==2,"reconnected actor retry replanned or republished retained bytes");
        var restoredHost=new HostCommitProbe(host);
        Check(ReferenceEquals(restoredHost.Commit(Receive(old,4)),acceptedOld)&&restoredHost.Publications==0&&restoredHost.Plans==0,
            "retained causal ledger did not suppress pre-restart retry");
        var next=Capture(firstProcess,GameplaySpeed.Double);Check(next.CausalKey.EndsWith(":2"),"actor reconnect reset process history");
        Check(restoredHost.Commit(Receive(next,4)).IsAccepted&&restoredHost.Publications==1,"world restore prevented continuing same process counter");
        var corrupted=new NativeProposal(old.ProposalId,old.CausalKey,fresh.Payload);
        bool conflict=false;try{host.Commit(Receive(corrupted,3));}catch(HostAuthorityTerminalException error){conflict=error.Code==HostAuthorityFailureCode.CausalConflict;}
        Check(conflict&&host.Publications==2&&host.Plans==2,"same key with changed bytes stopped being a terminal causal conflict");
        // Historical entries use opaque keys; pre-fix accepted packets remain retryable.
        var legacy=new NativeProposal(old.ProposalId,old.ProposalId.Value+":1",old.Payload);var legacyHost=new HostCommitProbe();
        var legacyOutcome=legacyHost.Commit(Receive(legacy,1));Check(ReferenceEquals(legacyHost.Commit(Receive(legacy,2)),legacyOutcome),"legacy opaque causal entry no longer deduplicates");
        var shared=new NativeProposalCausalKeySource(Guid.NewGuid());var keys=new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0,1024,_=>keys.Add(shared.Next(WorldContractIds.BuildingConfigProposal)));
        Check(keys.Distinct().Count()==1024,"concurrent producers collided");
        string[] kinds={WorldContractIds.ResearchProposal.Value,WorldContractIds.GameplaySpeedProposal.Value,WorldContractIds.BuildingConfigProposal.Value,
            "tools.build.proposal.v1","social.skill.proposal.v1"};
        foreach(string kind in kinds){string key=shared.Next(new ProposalRegistryId(kind));Check(key.Length<=CanonicalWireProtocol.MaximumClientIntentCausalKeyCharacters&&System.Text.Encoding.UTF8.GetByteCount(key)<=CanonicalWireProtocol.MaximumClientIntentCausalKeyUtf8Bytes,"key exceeds existing wire bound");}
        var exhausted=new NativeProposalCausalKeySource(Guid.NewGuid(),long.MaxValue-1);
        Check(exhausted.Next(old.ProposalId).EndsWith(":"+long.MaxValue),"last valid sequence disappeared");
        for(int retry=0;retry<2;retry++){bool refused=false;try{exhausted.Next(old.ProposalId);}catch(InvalidOperationException){refused=true;}Check(refused,"overflow wrapped or later reused sequence");}
        Check(NativeProposalCausalKeys.Next(old.ProposalId)!=NativeProposalCausalKeys.Next(old.ProposalId),"production shared proposer counter reset between callers");
    }
}
""";
}
