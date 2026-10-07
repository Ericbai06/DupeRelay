namespace ONI_Together.HeadlessTests;
internal static partial class CanonicalCarriedTrackerClockRegressionTests
{
 private const string Fixture="""
using System;using System.Collections.Generic;using System.Linq;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
namespace UnityEngine {
 public class GameObject {public string name;public bool activeInHierarchy=true;public List<Component> components=new();public T GetComponent<T>()where T:class=>components.OfType<T>().FirstOrDefault();public T[] GetComponents<T>()=>components.OfType<T>().ToArray();public T Add<T>(T c)where T:Component{c.gameObject=this;components.Add(c);return c;}}
 public class Component {public GameObject gameObject;public T GetComponent<T>()where T:class=>gameObject.GetComponent<T>();}
 public class RectTransform:Component{}
}
public class Pickupable:UnityEngine.Component {public Storage storage;}
public class SimTemperatureTransfer:UnityEngine.Component{}
public class EntityPreview:UnityEngine.Component{}
public class MinionIdentity:UnityEngine.Component{}
public class Storage:UnityEngine.Component {public List<UnityEngine.GameObject> items=new();}
public class KAnimBatch { }
public class KAnimBatchGroup {public enum MaterialType {World,UI}}
public class KAnimControllerBase:UnityEngine.Component {public enum VisibilityType {World,Always}public VisibilityType visibilityType;protected int curAnimFrameIdx=999;public float elapsedTime;public int GetFrameIdx(float t,bool absolute)=>(int)Math.Floor(t*10)+(absolute?100:0);public float GetElapsedTime()=>elapsedTime;public int Frame=>curAnimFrameIdx;}
public class KBatchedAnimController:KAnimControllerBase {public object CurrentAnim=new();public bool Stopped,Visible,HasClock=true;public float CanonicalTime=2.4f;public KAnimBatchGroup.MaterialType materialType;private KAnimBatch batch=new();public bool IsStopped()=>Stopped;public void ClearBatch()=>batch=null;}
public class KBatchedAnimTracker:UnityEngine.Component {
 public KBatchedAnimController controller;public bool enabled=true;private bool alive=true;public int Starts,Subscriptions,Frames,Position,Messages;public bool FailStart,FailFrame;public static List<string> WriteOrder=new();
 private void Start(){if(!CanonicalCarriedTrackerClock.AllowStart(this))return;Starts++;if(FailStart)throw Probe.StartFailure;controller=GetComponent<Pickupable>()?.storage?.GetComponent<KBatchedAnimController>();Subscriptions++;CanonicalCarriedTrackerClock.Started(this);}
 public void EngineStart()=>Start();public void End()=>alive=false;
 private void UpdateFrame(){if(FailFrame)throw Probe.FrameFailure;Frames++;Position=controller.Frame;WriteOrder.Add(gameObject.name);Messages++;}
 public void Destroy(){CanonicalCarriedTrackerClock.Remove(this);Subscriptions--;}
}
namespace ONI_Together.Multiplayer.GameBridge.Native {public class NativeIdentity:UnityEngine.Component {public long NetId=1,LifecycleRevision=1;}}
namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
 internal static class CanonicalSessionWindow {internal static bool IsOpen;}
 internal static class CanonicalAnimationClock {public static int Pulls;internal static bool TrySynchronizeWorldController(KBatchedAnimController c){Pulls++;if(!c.HasClock)return false;c.elapsedTime=c.CanonicalTime;return true;}}
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {public class NativeHarmonyBootstrap {public static bool Lease,Terminal;internal static bool IsExecutingCanonicalTick=>Lease;internal static bool TerminalWorldBlocksSimulation()=>Terminal;}}
public static class Probe {
 public static readonly Exception StartFailure=new("native start failure"),FrameFailure=new("native frame failure");
 static void Assert(bool v,string m){if(!v)throw new Exception(m);}
 static Storage Owner(long id){var go=new UnityEngine.GameObject{name="carrier"};go.Add(new MinionIdentity());go.Add(new ONI_Together.Multiplayer.GameBridge.Native.NativeIdentity{NetId=id});go.Add(new KBatchedAnimController());return go.Add(new Storage());}
 static KBatchedAnimTracker Item(string name,Storage storage=null){var go=new UnityEngine.GameObject{name=name};go.Add(new Pickupable{storage=storage});go.Add(new SimTemperatureTransfer());var t=go.Add(new KBatchedAnimTracker());if(storage!=null)storage.items.Add(go);return t;}
 static void ExpectOriginal(Exception expected,Action action,string message){Exception seen=null;try{action();}catch(Exception e){seen=e;}Assert(ReferenceEquals(seen,expected),message);}
 public static void Run(){
  var owner=Owner(5);var first=Item("first");CanonicalCarriedTrackerClock.Register(first);Assert(CanonicalCarriedTrackerClock.AllowLateUpdate(first),"SP native render unchanged before pickup");
  first.GetComponent<Pickupable>().storage=owner;owner.items.Add(first.gameObject);
  var second=Item("second",owner);CanonicalCarriedTrackerClock.Added(second.gameObject);
  CanonicalSessionWindow.IsOpen=true;NativeHarmonyBootstrap.Lease=true;
  for(int i=0;i<40;i++)Assert(!CanonicalCarriedTrackerClock.AllowLateUpdate(first),"MP render must not move thermal tracker");
  CanonicalCarriedTrackerClock.Drive();Assert(first.Starts==1&&second.Starts==1&&first.Frames==1&&second.Frames==1&&first.Position==124&&second.Position==124,"late pickup discovered, native once Start, invisible source uses canonical bone rather than stale999");
  Assert(KBatchedAnimTracker.WriteOrder.SequenceEqual(new[]{"first","second"}),"multiple合法storage items original order");
  first.EngineStart();Assert(first.Starts==1&&first.Subscriptions==1,"engine deferred Start cannot duplicate initialized subscriptions");
  CanonicalSessionWindow.IsOpen=false;first.EngineStart();Assert(first.Starts==1&&first.Subscriptions==1,"driver init then voluntary detach still once Start");
  Assert(CanonicalCarriedTrackerClock.AllowLateUpdate(first),"SP resumes native renderer");CanonicalSessionWindow.IsOpen=true;
  owner.items.Reverse();KBatchedAnimTracker.WriteOrder.Clear();CanonicalCarriedTrackerClock.Drive();Assert(KBatchedAnimTracker.WriteOrder.SequenceEqual(new[]{"second","first"}),"stored-item order preserved rather than local component identity");
  var replacement=first.gameObject.Add(new KBatchedAnimTracker());CanonicalCarriedTrackerClock.BeforeRemove(first.gameObject);CanonicalCarriedTrackerClock.Added(first.gameObject);int oldFrames=first.Frames;
  CanonicalCarriedTrackerClock.Drive();Assert(first.Frames==oldFrames&&replacement.Starts==1&&replacement.Frames==1,"deferred old tracker retired while replacement initializes before native pump");
  var next=Owner(2);owner.items.Remove(first.gameObject);next.items.Add(first.gameObject);first.GetComponent<Pickupable>().storage=next;replacement.controller=next.GetComponent<KBatchedAnimController>();next.GetComponent<KBatchedAnimController>().CanonicalTime=3.2f;
  CanonicalCarriedTrackerClock.Drive();Assert(replacement.Position==132,"retarget uses current carrier and current canonical bones");
  next.items.Clear();first.GetComponent<Pickupable>().storage=null;int frames=replacement.Frames;CanonicalCarriedTrackerClock.Drive();Assert(replacement.Frames==frames&&!CanonicalCarriedTrackerClock.AllowLateUpdate(replacement),"drop does not release stale renderer while deferred component remains");
  var ui=Item("ui",owner);ui.controller=owner.GetComponent<KBatchedAnimController>();ui.controller.visibilityType=KAnimControllerBase.VisibilityType.Always;CanonicalCarriedTrackerClock.Register(ui);Assert(CanonicalCarriedTrackerClock.AllowLateUpdate(ui),"UI Always original render retained");ui.controller.visibilityType=KAnimControllerBase.VisibilityType.World;ui.controller.materialType=KAnimBatchGroup.MaterialType.UI;Assert(CanonicalCarriedTrackerClock.AllowLateUpdate(ui),"UI material original render retained");ui.controller.materialType=KAnimBatchGroup.MaterialType.World;
  ui.gameObject.Add(new EntityPreview());Assert(CanonicalCarriedTrackerClock.AllowLateUpdate(ui),"preview unaffected");
  var building=new UnityEngine.GameObject{name="EggCracker"};building.Add(new KBatchedAnimController());var buildingStorage=building.Add(new Storage());var egg=Item("display egg",buildingStorage);egg.controller=building.GetComponent<KBatchedAnimController>();CanonicalCarriedTrackerClock.Register(egg);Assert(CanonicalCarriedTrackerClock.AllowLateUpdate(egg),"non-Minion building heat tracker keeps stock lifecycle and render");
  egg.GetComponent<Pickupable>().storage=owner;owner.items.Add(egg.gameObject);CanonicalCarriedTrackerClock.BeforeRemove(egg.gameObject);Assert(!CanonicalCarriedTrackerClock.AllowLateUpdate(egg),"building to Minion handoff latches ownership before deferred retirement, no stale original renderer");CanonicalCarriedTrackerClock.Remove(egg);

  NativeHarmonyBootstrap.Terminal=true;CanonicalSessionWindow.IsOpen=false;frames=second.Frames;CanonicalCarriedTrackerClock.Drive();Assert(second.Frames==frames&&!CanonicalCarriedTrackerClock.AllowLateUpdate(second),"sticky terminal holds dropped world when session detaches");NativeHarmonyBootstrap.Terminal=false;Assert(CanonicalCarriedTrackerClock.AllowLateUpdate(second),"normal cleanup restores local rendering");
  CanonicalSessionWindow.IsOpen=true;NativeHarmonyBootstrap.Lease=false;bool rejected=false;try{CanonicalCarriedTrackerClock.Drive();}catch(InvalidOperationException){rejected=true;}Assert(rejected,"no drive without canonical lease");NativeHarmonyBootstrap.Lease=true;
  var c=owner.GetComponent<KBatchedAnimController>();c.HasClock=false;c.Stopped=true;c.elapsedTime=4.5f;CanonicalCarriedTrackerClock.Drive();Assert(second.Position==145,"normal stopped invalid AEM uses frozen native elapsed, no event replay");c.Stopped=false;rejected=false;try{CanonicalCarriedTrackerClock.Drive();}catch(InvalidOperationException){rejected=true;}Assert(rejected,"active source lacking canonical clock explicit unsupported");c.HasClock=true;
  second.FailFrame=true;ExpectOriginal(FrameFailure,()=>CanonicalCarriedTrackerClock.Drive(),"native frame exception is unchanged");second.FailFrame=false;
  CanonicalCarriedTrackerClock.Remove(second);frames=second.Frames;CanonicalCarriedTrackerClock.Drive();Assert(second.Frames==frames,"destroyed/removed tracker cannot keep driving");replacement.Destroy();Assert(replacement.Subscriptions==0,"native destroy removes one initialized subscription");
 }
}
""";
}
