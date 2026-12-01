using System.Reflection;
using Newtonsoft.Json.Linq;
using OniAgentMcp;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.DebugTools.AgentControl.Actions;

internal static class GameplayPauseTests
{
    public static (string Name, Action Run)[] Cases => new[] {
        ("MCP pause ignores menu hold and queues an absolute shared pause", (Action)Pause),
        ("MCP resume ignores menu hold and preserves an absolute running request", (Action)Resume),
        ("MCP shared pause reads pending and confirmed canonical state truthfully", (Action)Readback),
        ("MCP pause rejects terminal, incompatible and unavailable backends without local mutation", (Action)Errors),
        ("MCP pause preserves native singleplayer hold behavior", (Action)Singleplayer),
        ("MCP request retry keeps one typed speed intent and original readback", (Action)Retry),
        ("MCP opposite pending intents retain admission order on both replay peers", (Action)Ordered)
    };
    static void Reset(){CanonicalSessionWindow.Open=true;NativeHarmonyBootstrap.Terminal=false;FixturePort.Fail=false;FixturePort.Pending=null;FixturePort.Keys.Clear();FixturePort.Queue.Clear();FixturePort.Shared=false;FixturePort.Immediate=false;SpeedControlScreen.Instance=new SpeedControlScreen{Hold=true};ONI_Together.DebugTools.AgentControlQueries.Invalid=false;}
    static void Check(bool v,string m){if(!v)throw new Exception(m);}
    static JObject Request(bool value)=>GameOperations.PauseForTest(new JObject{{"paused",value}});
    static void Pause(){Reset();var r=Request(true);Check(FixturePort.Pending==ONI_Together.Multiplayer.GameBridge.World.GameplaySpeed.Paused,"UI hold skipped shared pause");Check(SpeedControlScreen.Instance.Writes==0&&!FixturePort.Shared,"local mutation before authority");Check(r.Value<bool>("nativePaused")&&!r.Value<bool>("paused")&&!r.Value<bool>("requestSatisfied")&&r.Value<bool>("pending"),"native hold claimed shared pause");}
    static void Resume(){Reset();var r=Request(false);Check(FixturePort.Pending==ONI_Together.Multiplayer.GameBridge.World.GameplaySpeed.Normal&&r.Value<bool>("requestSatisfied"),"already-running shared state toggled to pause");FixturePort.Shared=true;r=Request(false);Check(FixturePort.Pending==ONI_Together.Multiplayer.GameBridge.World.GameplaySpeed.Normal,"resume lost absolute running speed");Check(SpeedControlScreen.Instance.Writes==0&&r.Value<bool>("pending"),"resume changed native hold or lied about commit");}
    static void Readback(){Reset();FixturePort.Immediate=true;var r=Request(true);Check(r.Value<bool>("canonicalPaused")&&r.Value<bool>("requestSatisfied")&&!r.Value<bool>("pending"),"confirmed commit unreadable");var count=FixturePort.Keys.Count;Request(true);Check(FixturePort.Keys.Count==count+1,"new absolute request lost to a prior pending opposite intent");FixturePort.Shared=false;var state=GameOperations.SpeedForTest();Check(!state.Value<bool>("paused")&&state.Value<bool>("nativePaused"),"overview still reads native UI hold as shared pause");}
    static void Errors(){Reset();NativeHarmonyBootstrap.Terminal=true;Reject(()=>Request(true),"canonical_pause_rejected");NativeHarmonyBootstrap.Terminal=false;FixturePort.Fail=true;Reject(()=>Request(true),"canonical_pause_rejected");FixturePort.Fail=false;ONI_Together.DebugTools.AgentControlQueries.Invalid=true;Reject(()=>Request(true),"canonical_pause_unavailable");Check(SpeedControlScreen.Instance.Writes==0&&FixturePort.Keys.Count==0,"rejected request changed native pause");Check(NativeGameplayPauseDispatch.Request(true,Array.Empty<Assembly>())==null,"absent mod blocked SP");var legacy=System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("ONI_Together"),System.Reflection.Emit.AssemblyBuilderAccess.Run);Reject(()=>NativeGameplayPauseDispatch.Request(true,new[]{legacy}),"unsupported_multiplayer_api");}
    static void Singleplayer(){Reset();CanonicalSessionWindow.Open=false;var r=Request(false);Check(SpeedControlScreen.Instance.Writes==1&&!SpeedControlScreen.Instance.Hold&&r.Value<bool>("requestSatisfied"),"singleplayer native toggle changed");Check(FixturePort.Keys.Count==0,"singleplayer submitted shared intent");SpeedControlScreen.Instance.Hold=true;SpeedControlScreen.Instance.OtherHold=true;r=Request(false);Check(!r.Value<bool>("requestSatisfied")&&r["reason"]!=null,"additional SP hold falsely released");}
    static void Retry(){Reset();var ledger=new RequestLedger();var args=new JObject{{"paused",true}};var first=ledger.Submit("absolute-pause","game.pause",args,60000);var retry=ledger.Submit("absolute-pause","game.pause",args,60000);Check(ReferenceEquals(first,retry)&&ledger.Dequeue()==first&&first.TryStart(),"retry admission changed");var result=GameOperations.PauseForTest(first.Args);ledger.Complete(first,result);Check(ledger.Submit("absolute-pause","game.pause",args,60000)==first&&ledger.Dequeue()==null&&!retry.TryStart(),"retry executed again");Check(FixturePort.Keys.Count==1&&JToken.DeepEquals(first.Completion.Task.Result,result),"retry regenerated key or result");}
    static void Ordered(){Reset();Request(true);Request(false);Check(FixturePort.Queue.SequenceEqual(new[]{ONI_Together.Multiplayer.GameBridge.World.GameplaySpeed.Paused,ONI_Together.Multiplayer.GameBridge.World.GameplaySpeed.Normal}),"opposite pending request was discarded based on old readback");Check(FixturePort.Keys.Distinct().Count()==2&&SpeedControlScreen.Instance.Writes==0,"new request identity or native gate failed");bool host=false,client=false;foreach(var command in FixturePort.Queue){host=command==ONI_Together.Multiplayer.GameBridge.World.GameplaySpeed.Paused;client=command==ONI_Together.Multiplayer.GameBridge.World.GameplaySpeed.Paused;Check(host==client,"two ordered replay targets differed");}Check(!host,"latest absolute running request was lost");}
    static void Reject(Action action,string code){try{action();}catch(BridgeException e)when(e.Code==code){return;}throw new Exception("expected "+code);}
}
namespace OniAgentMcp {public static partial class GameOperations {
    public static JObject PauseForTest(JObject args)=>Pause(args);public static JObject SpeedForTest()=>SpeedState();
    static bool Bool(JObject args,string name,bool fallback){if(args[name]==null)return fallback;if(args[name].Type!=JTokenType.Boolean)throw new BridgeException("invalid_argument","boolean required");return args.Value<bool>(name);}
}}
public class SpeedControlScreen {public static SpeedControlScreen Instance;public bool Hold,OtherHold;public int Writes;public bool IsPaused=>Hold||OtherHold;public int GetSpeed()=>0;public void TogglePause(bool _) {Writes++;Hold=!Hold;}}
namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {internal static class CanonicalSessionWindow {internal static bool Open;internal static bool IsOpen=>Open;}}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {internal static class NativeHarmonyBootstrap {internal static bool Terminal;internal static bool TerminalWorldBlocksSimulation()=>Terminal;}}
namespace ONI_Together.DebugTools.AgentControl {
    internal sealed class AgentControlRequest {internal string Id;}
    internal sealed class AgentControlResponse {internal string Id;internal JObject State;}
    internal static class AgentControlProtocol {
        internal static AgentControlRequest ParseRequest(string json){var x=JObject.Parse(json);if(x.Value<int>("v")!=1||x.Value<string>("op")!="query.world_speed"||((JObject)x["args"]).Count!=0)throw new Exception("wrong query");return new AgentControlRequest{Id=x.Value<string>("id")};}
        internal static string SerializeResponse(AgentControlResponse r)=>new JObject{{"v",1},{"id",r.Id},{"ok",true},{"result",r.State}}.ToString();
    }
}
namespace ONI_Together.DebugTools {internal static class AgentControlQueries {
    internal static bool Invalid;
    internal static AgentControl.AgentControlResponse Execute(AgentControl.AgentControlRequest request,string name,JObject args){if(name!="world_speed"||args.Count!=0)throw new Exception("wrong query");return new AgentControl.AgentControlResponse{Id=request.Id,State=Invalid?new JObject():new JObject{{"paused",SpeedControlScreen.Instance.IsPaused},{"canonicalPaused",AgentControl.Actions.FixturePort.Shared},{"speed",0},{"timeScale",AgentControl.Actions.FixturePort.Shared?0:1}}};}
}}
namespace ONI_Together.Multiplayer.Common.Protocol {
    internal struct ProposalRegistryId {}
    internal sealed class ClientIntent {internal readonly string Key;internal readonly byte[] Body;internal ClientIntent(ProposalRegistryId id,string key,byte[] body){Key=key;Body=body;}}
}
namespace ONI_Together.Multiplayer.Common.Control {
    internal enum IntentSubmissionDisposition {Queued,Refused}
    internal struct IntentSubmissionOutcome {internal IntentSubmissionDisposition Disposition;internal string Detail;}
    internal interface IIntentPort {IntentSubmissionOutcome Submit(Protocol.ClientIntent intent);}
}
namespace ONI_Together.Multiplayer.GameBridge.World {
    internal enum GameplaySpeed {Paused=-1,Normal=0,Fast=1,Fastest=2}
    internal sealed class GameplaySpeedProposal {internal GameplaySpeed Speed;internal GameplaySpeedProposal(GameplaySpeed speed){Speed=speed;}}
    internal static class WorldContractIds {internal static Common.Protocol.ProposalRegistryId GameplaySpeedProposal=new();}
    internal class WorldProposalCodec<T> {internal byte[] Encode(GameplaySpeedProposal proposal)=>BitConverter.GetBytes((int)proposal.Speed);}
}
namespace ONI_Together.DebugTools.AgentControl.Actions {
    internal static class AgentActionArgs {
        internal static bool RequireExact(JObject args,out string error,params string[] fields){error="";return args.Properties().Select(p=>p.Name).OrderBy(x=>x).SequenceEqual(fields.OrderBy(x=>x));}
        internal static bool TryString(JObject args,string field,out string value,out string error){value=args.Value<string>(field);error="";return args[field]?.Type==JTokenType.String;}
        internal static bool Fail(string message,out string error){error=message;return false;}
    }
    internal static class DebugRuntimeDependencies {internal static bool TryGetIntentPort(out ONI_Together.Multiplayer.Common.Control.IIntentPort port){port=new FixturePort();return true;}}
    internal sealed class FixturePort:ONI_Together.Multiplayer.Common.Control.IIntentPort {
        internal static bool Shared,Fail,Immediate;internal static ONI_Together.Multiplayer.GameBridge.World.GameplaySpeed? Pending;internal static List<string> Keys=new();internal static List<ONI_Together.Multiplayer.GameBridge.World.GameplaySpeed> Queue=new();
        public ONI_Together.Multiplayer.Common.Control.IntentSubmissionOutcome Submit(ONI_Together.Multiplayer.Common.Protocol.ClientIntent intent){if(Fail)return new(){Disposition=ONI_Together.Multiplayer.Common.Control.IntentSubmissionDisposition.Refused,Detail="terminal"};Keys.Add(intent.Key);Pending=(ONI_Together.Multiplayer.GameBridge.World.GameplaySpeed)BitConverter.ToInt32(intent.Body);Queue.Add(Pending.Value);if(Immediate)Shared=Pending==ONI_Together.Multiplayer.GameBridge.World.GameplaySpeed.Paused;return new(){Disposition=ONI_Together.Multiplayer.Common.Control.IntentSubmissionDisposition.Queued};}
    }
}
