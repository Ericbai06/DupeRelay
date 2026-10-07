namespace ONI_Together.HeadlessTests;

internal static partial class NativeWorldProposalIngressRegressionTests
{
    private const string Fixture = """
using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

public sealed class Tech { public string Id; public Tech(string id) { Id=id; } }
public sealed class Techs { public Tech TryGet(string id) => id=="invalid" ? null : new Tech(id); }
public sealed class Db { public Techs Techs=new Techs(); public static Db Get()=>new Db(); }
public sealed class ResearchEntry {
    public Tech targetTech;
    public void Click() {
        if(!NativeWorldResearchProposalIngress.ResearchClickPrefix(this))return;
        Research.Instance.Queue.Clear(); Research.Instance.SetActiveResearch(targetTech,true);
    }
}
public sealed class Research {
    public static Research Instance=new Research();
    public readonly List<string> Queue=new List<string>(); public string Active; public int Writes;
    public void SetActiveResearch(Tech tech, bool clearQueue) {
        if(!NativeWorldResearchProposalIngress.SetActiveResearchPrefix(tech,clearQueue))return;
        Writes++; if(clearQueue)Queue.Clear(); Active=null;
        if(tech==null)Queue.Clear();
        else { if(Queue.Count==0)Queue.Add(tech.Id); Active=Queue[0]; }
    }
}
public sealed class SpeedControlScreen {
    public static SpeedControlScreen Instance=new SpeedControlScreen();
    public int PauseCount; public int Speed; public int Writes;
    public int GetSpeed()=>Speed;
    public void SetSpeed(int speed) { if(!NativeWorldSpeedProposalIngress.SetSpeedPrefix(speed))return; Speed=speed%3; Writes++; }
    public void Pause(bool sound)=>PauseCount++;
    public void Unpause(bool sound) {
        NativeWorldSpeedProposalIngress.NativeHoldTransitionPrefix();
        try { PauseCount=Math.Max(0,PauseCount-1); if(PauseCount==0)SetSpeed(Speed); }
        finally { NativeWorldSpeedProposalIngress.NativeHoldTransitionFinalizer(null); }
    }
    public void TogglePause(bool sound) {
        if(!NativeWorldSpeedProposalIngress.TogglePausePrefix(this))return;
        if(PauseCount>0)Unpause(sound);else Pause(sound);
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Harmony {
    public sealed class Binding { public string Id; public Binding(string id){Id=id;} }
    public sealed class HarmonySyncBridge {
        public bool Multiplayer; public string Permit; public int Consumed;
        public readonly List<NativeProposal> Proposals=new List<NativeProposal>();
        public HarmonyCallDisposition Enter(Binding binding,Func<NativeProposal> capture) {
            if(Permit!=null) {
                if(Permit!=binding.Id||Consumed!=0)throw new Exception("wrong or reused execution permit");
                Consumed++;return HarmonyCallDisposition.RunOriginal;
            }
            if(!Multiplayer)return HarmonyCallDisposition.RunOriginal;
            Proposals.Add(capture());return HarmonyCallDisposition.SkipOriginal;
        }
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
    public sealed class Bindings { public Binding Require(string id)=>new Binding(id); }
    public static class NativeHarmonyBootstrap {
        public static bool Installed=true; public static HarmonySyncBridge Bridge=new HarmonySyncBridge();
        public static bool TryGetWorldIngressBindings(out Bindings bindings,out HarmonySyncBridge bridge) {
            bindings=new Bindings();bridge=Bridge;return Installed;
        }
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.World {
    public sealed class NativePorts {
        public void Execute(string id,Action operation) {
            var bridge=NativeHarmonyBootstrap.Bridge;
            if(bridge.Permit!=null)throw new Exception("nested execution permit");
            bridge.Permit=id;bridge.Consumed=0;
            try { operation(); if(bridge.Consumed!=1)throw new Exception("native execution did not consume its exact permit"); }
            finally { bridge.Permit=null; }
        }
        /* RESEARCH_APPLY */
        /* SPEED_APPLY */
    }
}
public static class WorldIngressProbe {
    static void Check(bool value,string message){if(!value)throw new Exception(message);}
    static StateRevisionTransition Revision()=>new StateRevisionTransition(0,1);
    static T Last<T>() where T:ONI_Together.Multiplayer.Common.Syncing.ICommandProposal {
        var values=NativeHarmonyBootstrap.Bridge.Proposals;
        Check(new WorldProposalCodec<T>().TryDecode(values[values.Count-1].Payload,out T result,out string error),error);
        return result;
    }
    public static void Run() {
        var bridge=NativeHarmonyBootstrap.Bridge;
        var research=Research.Instance; var speed=SpeedControlScreen.Instance;
        var ports=new ONI_Together.Multiplayer.GameBridge.Native.World.NativePorts();
        // Ordinary single-player setters retain their native mutation.
        research.SetActiveResearch(new Tech("A"),true); speed.SetSpeed(2);
        Check(research.Active=="A" && speed.Speed==2 && bridge.Proposals.Count==0,"single player passthrough");
        bridge.Multiplayer=true;
        int before=research.Writes;
        research.SetActiveResearch(new Tech("B"),false);
        var p=Last<ResearchProposal>();
        Check(research.Writes==before && p.TechnologyId=="B" && !p.ClearQueue,"set must submit without mutating");
        int submissions=bridge.Proposals.Count;
        ports.Apply(new ResearchCommit(p.TechnologyId,Revision(),p.ClearQueue));
        Check(research.Active=="A" && research.Queue.Count==1 && research.Writes==before+1
            && bridge.Proposals.Count==submissions,"ordered execution preserves existing queue without recursive proposal");
        research.SetActiveResearch(new Tech("B"),true); p=Last<ResearchProposal>();
        ports.Apply(new ResearchCommit(p.TechnologyId,Revision(),p.ClearQueue));
        Check(research.Active=="B" && research.Queue.Count==1,"research replace queue");
        new ResearchEntry {targetTech=new Tech("D")}.Click(); p=Last<ResearchProposal>();
        Check(research.Active=="B" && research.Queue.Count==1 && p.TechnologyId=="D",
            "UI click must capture before clearing the old queue");
        research.SetActiveResearch(null,false); p=Last<ResearchProposal>();
        Check(p.TechnologyId==null && !p.ClearQueue && research.Active=="B","clear captured with native flag");
        ports.Apply(new ResearchCommit(p.TechnologyId,Revision(),p.ClearQueue));
        Check(research.Active==null && research.Queue.Count==0,"null clears research and queue");
        submissions=bridge.Proposals.Count;
        NativeWorldResearchProposalIngress.NativeResearchEffectPrefix();
        try {research.SetActiveResearch(new Tech("Next"),false);}
        finally {NativeWorldResearchProposalIngress.NativeResearchEffectFinalizer(null);}
        Check(research.Active=="Next" && bridge.Proposals.Count==submissions,
            "canonical next-tech or deserialize effect must remain native");
        research.SetActiveResearch(new Tech("User"),true);
        Check(bridge.Proposals.Count==submissions+1 && research.Active=="Next",
            "effect bracket must restore proposal capture");
        // Shared pause and local UI holds must remain independent of SetSpeed.
        ports.Apply(new GameplaySpeedCommit(GameplaySpeed.Paused,Revision()));
        speed.Pause(false); before=speed.Writes; speed.SetSpeed(1);
        var s=Last<GameplaySpeedProposal>();
        Check(s.PreservePause && s.Speed==GameplaySpeed.Double && speed.Writes==before,"speed selection proposal");
        submissions=bridge.Proposals.Count;
        ports.Apply(new GameplaySpeedCommit(s.Speed,Revision(),s.PreservePause));
        Check(CanonicalGameplayPause.IsPaused && speed.PauseCount==2 && speed.Speed==1
            && bridge.Proposals.Count==submissions,"speed selection preserves canonical and local holds");
        speed.Unpause(false);
        Check(speed.PauseCount==1 && CanonicalGameplayPause.IsPaused && bridge.Proposals.Count==submissions,"local hold release");
        speed.TogglePause(false); s=Last<GameplaySpeedProposal>();
        Check(!s.PreservePause && s.Speed==GameplaySpeed.Double && speed.PauseCount==1,"toggle submits shared unpause");
        submissions=bridge.Proposals.Count;
        ports.Apply(new GameplaySpeedCommit(s.Speed,Revision(),s.PreservePause));
        Check(!CanonicalGameplayPause.IsPaused && speed.PauseCount==0 && speed.Speed==1
            && bridge.Proposals.Count==submissions,"shared unpause refresh cannot recursively submit speed");
        speed.Pause(false); speed.Unpause(false);
        Check(bridge.Proposals.Count==submissions,"local dialog speed refresh cannot create shared intent");
        // Finalizer must restore the bracket even after a native exception.
        var error=new Exception("probe"); NativeWorldSpeedProposalIngress.NativeHoldTransitionPrefix();
        Check(ReferenceEquals(error,NativeWorldSpeedProposalIngress.NativeHoldTransitionFinalizer(error)),"finalizer exception continuity");
        speed.SetSpeed(2); Check(bridge.Proposals.Count==submissions+1,"failed hold transition must not suppress future selection");
        NativeHarmonyBootstrap.Installed=false;
        research.SetActiveResearch(new Tech("C"),true); speed.SetSpeed(0);
        Check(research.Active=="C" && speed.Speed==0,"no installed runtime passthrough");
    }
}
""";
}
