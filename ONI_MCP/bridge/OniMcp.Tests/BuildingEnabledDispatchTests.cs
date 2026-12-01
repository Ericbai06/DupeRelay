using System.Reflection;
using Newtonsoft.Json.Linq;
using OniAgentMcp;
using UnityEngine;
using Api=ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeBuildingEnabledPolicyApi;
internal static class BuildingEnabledDispatchTests {
 public static (string Name,Action Run)[] Cases=>new[]{("MCP enabled queues absolute goals before any native writes and reports pending work",(Action)Pending),("MCP enabled preserves opposite and repeated absolute intents plus retry identity",(Action)Ordered),("MCP enabled rejects terminal/unready/incompatible endpoints without local fallback",(Action)Errors),("MCP enabled retains native singleplayer and real queued cancellation",(Action)Singleplayer)};
 static void Check(bool b,string m){if(!b)throw new Exception(m);}static void Reset(){Api.Version=1;Api.Multiplayer=true;Api.Fail=false;Api.Pending.Clear();DebugHandler.InstantBuildMode=false;}
 static JObject Request(BuildingEnabledButton b,bool value)=>BuildingOperations.EnabledForTest(b.gameObject,new JObject{{"value",value}});
 static void Pending(){Reset();var b=new BuildingEnabledButton();var r=Request(b,false);Check(b.Writes==0&&!b.Pending&&b.IsEnabled,"local menu mutated before canonical commit");Check(r.Value<bool>("proposalQueued")&&r.Value<bool>("pending")&&!r.Value<bool>("completed")&&!r.Value<bool>("requestSatisfied"),"queued proposal claimed native work complete");Api.Pending.Dequeue()(b);Check(b.Pending&&b.IsEnabled,"shared submission should queue work, not directly disable");b.Complete();Check(!b.IsEnabled&&!b.Pending,"duplicant completion did not apply actual enabled flag");Reset();b=new BuildingEnabledButton();r=Request(b,true);Check(r.Value<bool>("currentCompleted")&&r.Value<bool>("pending")&&!r.Value<bool>("completed"),"current same-state observation falsely acknowledged new proposal");}
 static void Ordered(){Reset();var host=new BuildingEnabledButton();Request(host,false);Request(host,false);Request(host,true);Check(host.Writes==0&&Api.Pending.Count==3,"rapid new absolutes were dropped or locally applied");var client=new BuildingEnabledButton();while(Api.Pending.Count>0){var command=Api.Pending.Dequeue();command(host);command(client);Check(host.Pending==client.Pending&&host.IsEnabled==client.IsEnabled,"two replay targets diverged");}Check(!host.Pending&&host.Writes==2,"duplicate false cancelled instead of retaining queue, or opposite true failed to cancel");var ledger=new RequestLedger();var args=new JObject{{"value",false}};var first=ledger.Submit("enabled-retry","building.configure",args,60000);Check(ledger.Dequeue()==first&&first.TryStart(),"request not admitted");var r=BuildingOperations.EnabledForTest(host.gameObject,first.Args);ledger.Complete(first,r);var retry=ledger.Submit("enabled-retry","building.configure",args,60000);Check(retry==first&&!retry.TryStart()&&ledger.Dequeue()==null&&Api.Pending.Count==1,"same ID dispatched another absolute control");}
 static void Errors()
 {
     Reset();
     var building = new BuildingEnabledButton();
     Api.Fail = true;
     Reject(() => Request(building, false), "canonical_building_control_rejected",
         "The canonical building enabled request was rejected: terminal/unready");
     Api.Fail = false;
     Api.Version = 2;
     Reject(() => Request(building, false), "unsupported_multiplayer_api",
         "Building enabled API version 1 is required.");
     Api.Version = 1;
     bool Dispatch(params Assembly[] assemblies) => NativePolicyApi.DispatchBuildingEnabled(building, false, assemblies);
     Check(!Dispatch(Array.Empty<Assembly>()), "missing mod blocked singleplayer");
     var legacy = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
         new AssemblyName("ONI_Together"), System.Reflection.Emit.AssemblyBuilderAccess.Run);
     Reject(() => Dispatch(legacy), "unsupported_multiplayer_api",
         "The loaded multiplayer mod lacks the canonical building enabled API. Install a compatible multiplayer build before changing this setting.");
     Reject(() => Dispatch(typeof(Api).Assembly, typeof(Api).Assembly), "unsupported_multiplayer_api",
         "Multiple building enabled APIs are loaded.");
     Check(building.Writes == 0 && Api.Pending.Count == 0, "rejection fell through to local native toggle");
     DebugHandler.InstantBuildMode = true;
     Reject(() => Request(building, false), "debug_mode_active",
         "Disable instant build mode before queuing normal duplicant actions.");
     DebugHandler.InstantBuildMode = false;
 }
 static void Singleplayer(){Reset();Api.Multiplayer=false;var b=new BuildingEnabledButton();var r=Request(b,false);Check(b.Pending&&b.Writes==1&&!r.Value<bool>("completed"),"SP stopped queuing a native work chore");Request(b,true);Check(!b.Pending&&b.Writes==2,"SP opposite desired state did not cancel queued disable");Check(Api.Pending.Count==0,"SP submitted a canonical intent");}
 static void Reject(Action action, string code, string message)
 {
     try { action(); }
     catch (BridgeException e) when (e.Code == code && e.Message == message) { return; }
     throw new Exception("expected " + code + ": " + message);
 }
}
public static class DebugHandler{public static bool InstantBuildMode;}
public class BuildingEnabledButton:UnityEngine.Object {
 public GameObject gameObject;public bool IsEnabled=true;private bool queuedToggle;public bool Pending=>queuedToggle;public int Writes;
 public BuildingEnabledButton(){gameObject=new GameObject().Add(this);}private void OnMenuToggle(){queuedToggle=!queuedToggle;Writes++;}
 public void ExecuteAbsolute(bool enabled){if((queuedToggle?!IsEnabled:IsEnabled)!=enabled)OnMenuToggle();}public void Complete(){queuedToggle=false;IsEnabled=!IsEnabled;}
}
namespace OniAgentMcp {public static partial class BuildingOperations{
 public static JObject EnabledForTest(GameObject obj,JObject args)=>SetEnabled(obj,args);
 private static bool Boolean(JObject args,string name){if(args[name]?.Type!=JTokenType.Boolean)throw new BridgeException("invalid_argument","boolean required");return args.Value<bool>(name);}
 private static T KnownField<T>(object target,string name)=>(T)target.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(target);
 private static BridgeException Unsupported(string setting)=>new BridgeException("unsupported_setting",setting);
}}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony{public static class NativeBuildingEnabledPolicyApi {
 public static int Version=1;public static int ApiVersion=>Version;public static bool Multiplayer=true,Fail;public static Queue<Action<BuildingEnabledButton>> Pending=new();
 public static bool DispatchAbsolute(BuildingEnabledButton button,bool enabled){if(Fail)throw new InvalidOperationException("terminal/unready");if(!Multiplayer)return false;Pending.Enqueue(b=>b.ExecuteAbsolute(enabled));return true;}
}}
