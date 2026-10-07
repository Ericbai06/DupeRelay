namespace ONI_Together.HeadlessTests;
internal static partial class AgentNavigationDecisionRegressionTests
{
    private const string NavigationFixture = """
using System;using System.Collections.Generic;using System.Reflection;using Newtonsoft.Json.Linq;using UnityEngine;
namespace UnityEngine {public static class Mathf {public static int Abs(int value)=>Math.Abs(value);public static int Max(int a,int b)=>Math.Max(a,b);}}
public struct CellOffset {public int x,y;public CellOffset(int x,int y){this.x=x;this.y=y;}}
public enum NavType {Floor,Ladder}
public class KMonoBehaviour {public GameObject gameObject;}
public class StateMachineController {public List<object> stateMachines=new();}
public class Parameter {public string name;}
public class Context {public Parameter parameter;public object value;}
public class BreathMonitor {public class Instance {public Navigator navigator;public Context[] parameterContexts;}}
public class RecoverBreathChore {public class StatesInstance {public Navigator navigator;public Context[] parameterContexts;}}
public static partial class Grid {public static int WidthInCells=736;public static int OffsetCell(int root,CellOffset o)=>root+o.x+o.y*WidthInCells;
 public static int CellColumn(int c)=>c%WidthInCells;public static int CellRow(int c)=>c/WidthInCells;public static int GetCellDistance(int a,int b)=>Math.Abs(CellColumn(a)-CellColumn(b))+Math.Abs(CellRow(a)-CellRow(b));}
public class PathFinder {public struct Path {public int cost;public List<Node> nodes;public struct Node {public int cell;public NavType navType;public byte transitionId;}}}
public class NavigationReservations {public static NavigationReservations Instance=new();public static int InvalidReservation=-1;public Dictionary<int,int> cellOccupancyDensity=new();
 public int GetOccupancyCount(int cell)=>cellOccupancyDensity.TryGetValue(cell,out int count)?count:0;public void AddOccupancy(int cell)=>cellOccupancyDensity[cell]=GetOccupancyCount(cell)+1;
 public void RemoveOccupancy(int cell){if(cellOccupancyDensity.TryGetValue(cell,out int count)){if(count==1)cellOccupancyDensity.Remove(cell);else cellOccupancyDensity[cell]=count-1;}}}
public static class NavigationHooks {
 static Type T=typeof(ONI_Together.DebugTools.AgentControl.AgentNavigationDecisionTrace);
 public static object Call(string name,params object[] args){try{return T.GetMethod(name,BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args);}catch(TargetInvocationException e){throw e.InnerException;}}
 public static object State(string name,params object[] parameters){var args=new object[parameters.Length+1];Array.Copy(parameters,args,parameters.Length);Call(name,args);return args[args.Length-1];}
}
public class Navigator:KMonoBehaviour {
 public int cachedCell=199;private int reservedCell=199;private NavTactic tactic=new();public NavType CurrentNavType=NavType.Ladder;
 public KMonoBehaviour target{get;set;}public CellOffset[] targetOffsets{get;set;}public PathFinder.Path path;
 public Dictionary<int,int> costs=new();public int CostCalls,ReachCalls,RngState=123,NativeWrites;
 public Navigator(){gameObject=new();gameObject.transform.id=200;var p=new KPrefabID{InstanceID=121020};p.PrefabTag.name="Minion";gameObject.components[typeof(KPrefabID)]=p;
 ONI_Together.Multiplayer.GameBridge.Native.Simulation.LoadedPrefabIdentity.loaded[p]=121020;gameObject.components[typeof(ONI_Together.Multiplayer.GameBridge.Native.NativeIdentity)]=new ONI_Together.Multiplayer.GameBridge.Native.NativeIdentity();
 target=new KMonoBehaviour{gameObject=new GameObject()};targetOffsets=new[]{new CellOffset(0,0),new CellOffset(0,1),new CellOffset(-1,0)};costs[200]=5;costs[936]=9;costs[199]=5;
 path=new(){cost=5,nodes=new(){new(){cell=199,navType=NavType.Ladder,transitionId=1},new(){cell=200,navType=NavType.Ladder,transitionId=2}}};}
 public void BindRecoveryCache(){var controller=new StateMachineController();controller.stateMachines.Add(new BreathMonitor.Instance {navigator=this,parameterContexts=new[]{new Context {parameter=new Parameter{name="recoverBreathCell"},value=93560},new Context{parameter=new Parameter{name="recoverBreathStation"},value=null}}});controller.stateMachines.Add(new RecoverBreathChore.StatesInstance {navigator=this,parameterContexts=new[]{new Context{parameter=new Parameter{name="locator"},value=target}}});gameObject.components[typeof(StateMachineController)]=controller;}
 public NavTactic Tactic=>tactic;public int Reserved=>reservedCell;
 public int GetNavigationCost(int cell){CostCalls++;RngState=unchecked(RngState*31+1);int result=costs.TryGetValue(cell,out int value)?value:-1;NavigationHooks.Call("CostPostfix",this,cell,result);return result;}
 public bool CanReach(int cell){ReachCalls++;object state=NavigationHooks.State("ReachPrefix",this,cell);try{bool result=GetNavigationCost(cell)!=-1;NavigationHooks.Call("ReachPostfix",this,cell,result,state);return result;}
 finally{NavigationHooks.Call("ReachFinalizer",null,state);}}
 public void NativeReserve(int cell){NavigationReservations.Instance.RemoveOccupancy(reservedCell);reservedCell=cell;NavigationReservations.Instance.AddOccupancy(cell);NativeWrites++;}
}
public static class NavigationProbe {
 static void Check(bool value,string message){if(!value)throw new Exception(message);}
 static JObject Flush()=>ONI_Together.DebugTools.AgentControl.AgentNavigationDecisionTrace.CaptureAndReset();
 static void Reset(bool enabled){ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.Reset(enabled);ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.BeginTick(1,77);ONI_Together.DebugTools.AgentControl.AgentNavigationDecisionTrace.Reset(enabled);NavigationReservations.Instance.cellOccupancyDensity.Clear();}
 static int Select(Navigator nav){object state=NavigationHooks.State("PreferencePrefix",nav.Tactic,200,nav.targetOffsets,nav);Exception error=null;try{int result=nav.Tactic.GetCellPreferences(200,nav.targetOffsets,nav);NavigationHooks.Call("PreferencePostfix",result,state);return result;}
 catch(Exception e){error=e;throw;}finally{Check(ReferenceEquals(NavigationHooks.Call("PreferenceFinalizer",error,state),error),"original preference exception replaced");}}
 static void Reserve(Navigator nav,int cell){object state=NavigationHooks.State("ReservationPrefix",nav,cell);nav.NativeReserve(cell);NavigationHooks.Call("ReservationPostfix",nav,cell,state);Check(NavigationHooks.Call("ReservationFinalizer",null,state)==null,"reservation finalizer invented error");}
 public static void Run(){
  Reset(false);var cacheBaseline=new Navigator();Select(cacheBaseline);
  Reset(true);var cacheNav=new Navigator();cacheNav.BindRecoveryCache();Select(cacheNav);var cacheRows=Flush()["events"][0]["navigatorBefore"]["recoveryCache"]["instances"];
  Check((int)cacheRows[0]["parameters"]["recoverBreathCell"]["scalar"]==93560&&(bool)cacheRows[0]["sameNavigatorReference"]&&(bool)cacheRows[1]["parameters"]["locator"]["sameNavigatorTargetReference"],"pure cached breath cell and exact existing locator owner reference");
  Check(cacheNav.CostCalls==cacheBaseline.CostCalls&&cacheNav.ReachCalls==cacheBaseline.ReachCalls&&cacheNav.RngState==cacheBaseline.RngState,"cached owner snapshot must not execute navigation query");

  Reset(false);var native=new Navigator();var originalOffsets=native.targetOffsets;int expected=Select(native);int costCalls=native.CostCalls,reachCalls=native.ReachCalls,rng=native.RngState;
  Reset(true);var nav=new Navigator();int result=Select(nav);Check(result==expected&&nav.CostCalls==costCalls&&nav.ReachCalls==reachCalls&&nav.RngState==rng&&nav.NativeWrites==0,"diagnostics changed original result/callcount/rng/world");
  Check(nav.targetOffsets[0].x==0&&nav.targetOffsets[1].y==1,"original array altered");Reserve(nav,result);var batch=Flush();var rows=(JArray)batch["events"];
  Check(rows.Count==2&&(int)rows[0]["rootArgument"]==200&&(int)rows[0]["chosenCell"]==200,"original decision not captured");
  Check((long)rows[1]["preferenceInvocationId"]==(long)rows[0]["invocationId"]&&(int)rows[1]["navigatorBefore"]["reservedCell"]==199&&(int)rows[1]["navigatorAfter"]["reservedCell"]==200,"reservation link/before-after incorrect");
  Check((int)rows[0]["navigatorBefore"]["actor"]["savedInstanceId"]==121020&&(int)rows[0]["candidates"][0]["occupancy"]==0,"actual actor/occupancy fields lost");
  var queries=(JArray)rows[0]["queries"];Check(queries.Count==5&&(bool)queries[1]["nestedReach"]&&!(bool)queries[0]["nestedReach"],"native nested reach cost order lost");
  Check(!System.Linq.Enumerable.Any(queries,q=>(string)q["kind"]=="reach"&&(int)q["cell"]==936),"shortcircuited reachability fabricated");
  Reset(true);nav=new();object outer=NavigationHooks.State("PreferencePrefix",nav.Tactic,200,nav.targetOffsets,nav);var other=new Navigator();other.GetNavigationCost(200);nav.GetNavigationCost(777);nav.GetNavigationCost(200);
  object inner=NavigationHooks.State("PreferencePrefix",other.Tactic,200,other.targetOffsets,other);other.GetNavigationCost(200);var fault=new InvalidOperationException("native");
  Check(ReferenceEquals(NavigationHooks.Call("PreferenceFinalizer",fault,inner),fault),"nested native cause changed");nav.GetNavigationCost(200);NavigationHooks.Call("PreferencePostfix",200,outer);NavigationHooks.Call("PreferenceFinalizer",null,outer);nav.GetNavigationCost(200);batch=Flush();rows=(JArray)batch["events"];
  Check(((JArray)rows[1]["queries"]).Count==2&&rows[0]["parentInvocationId"]!=null,"same navigator/candidate/nested scope gate incorrect");
  Reset(true);nav=new();Select(nav);nav.gameObject.ThrowOnRead=true;result=Select(nav);nav.gameObject.ThrowOnRead=false;Reserve(nav,result);batch=Flush();rows=(JArray)batch["events"];
  Check(rows[rows.Count-1]["preferenceInvocationId"].Type==JTokenType.Null&&(long)batch["errorCount"]>0,"failed observation reused old decision token");
  Reset(true);nav=new();var originalPath=nav.path;object validation=NavigationHooks.State("ValidatePrefix",nav,originalPath);NavigationHooks.Call("ValidatePostfix",nav,originalPath,true,false,validation);Check(NavigationHooks.Call("ValidateFinalizer",null,validation)==null,"validation returned exception");batch=Flush();
  Check(!(bool)batch["events"][0]["originalResult"]&&(bool)batch["events"][0]["atNextNode"]&&nav.path.cost==originalPath.cost&&ReferenceEquals(nav.path.nodes,originalPath.nodes),"ref/out result/path mutated or hidden");
  Reset(true);nav=new();object failed=NavigationHooks.State("ReservationPrefix",nav,200);Check(ReferenceEquals(NavigationHooks.Call("ReservationFinalizer",fault,failed),fault),"reservation exception suppressed");batch=Flush();Check(batch["events"][0]["originalException"]!=null,"reservation native fault not observed");
  Reset(true);nav=new();nav.targetOffsets=new CellOffset[70];Select(nav);batch=Flush();Check((bool)batch["events"][0]["offsetsTruncated"]&&((JArray)batch["events"][0]["candidates"]).Count==64,"offset capture unbounded or silently clipped");
  Reset(true);nav=new();for(int i=0;i<40;i++)Select(nav);batch=Flush();Check((long)batch["dropped"]>0&&(int)batch["bytes"]<=32768&&(long)batch["methodCounts"]["GetCellPreferences"]==40,"budget/call-absence evidence lost");
  Check(ONI_Together.DebugTools.AgentControl.AgentNavigationDecisionTrace.CaptureAndReset()["events"].HasValues==false,"batch not reset");
 }
}
""";
}
