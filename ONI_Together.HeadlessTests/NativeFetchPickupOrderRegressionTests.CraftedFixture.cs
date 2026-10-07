namespace ONI_Together.HeadlessTests;
internal static partial class NativeFetchPickupOrderRegressionTests
{
    private const string CraftedFixture = """
using System; using System.Collections.Generic; using System.IO; using System.Reflection; using System.Linq;
using ONI_Together.Multiplayer.GameBridge.Native; using ONI_Together.Multiplayer.GameBridge.Native.Harmony; using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
namespace UnityEngine {
 public class GameObject {
  public int World;public Dictionary<Type,object> Values=new Dictionary<Type,object>();
  public void Put(object value){Values[value.GetType()]=value;if(value is KMonoBehaviour mono)mono.gameObject=this;}
  public T GetComponent<T>() where T:class {if(typeof(T)==typeof(KPrefabID)&&GetComponent<Pickupable>() is Pickupable p)return p.KPrefabID as T;return Values.TryGetValue(typeof(T),out var v)?v as T:null;}
  public T AddComponent<T>() where T:class,new(){var value=new T();Put(value);if(value is KMonoBehaviour mono)mono.OnPrefabInit();return value;}
 }
}
public static class GameExtensions {public static T AddOrGet<T>(this UnityEngine.GameObject go) where T:class,new()=>go.GetComponent<T>()??go.AddComponent<T>();public static int GetMyWorldId(this UnityEngine.GameObject go)=>go.World;}
public class KMonoBehaviour {public UnityEngine.GameObject gameObject;public T GetComponent<T>() where T:class=>gameObject.GetComponent<T>();public virtual void OnPrefabInit(){}public virtual void OnCleanUp(){}protected void Subscribe(int id,Action<object> action){}}
public class Constructable {} public enum GameHashes {NewConstruction=1}
public class Equippable {} public class EntityPreview {}
public class ComplexRecipe {public class RecipeElement {public Tag material;}public RecipeElement[] results;}
public class ComplexFabricator:KMonoBehaviour {public ComplexRecipe CurrentWorkingOrder;}
public static class Assets {public static List<KPrefabID> Prefabs=new List<KPrefabID>();public static Dictionary<string,UnityEngine.GameObject> Products=new Dictionary<string,UnityEngine.GameObject>();public static UnityEngine.GameObject GetPrefab(Tag t)=>Products[t.Name];}
namespace ONI_Together.Multiplayer.Common.Syncing {}
namespace ONI_Together.Multiplayer.GameBridge.Entity {public class EntityLifecycleIdentity {public long NetId,Revision;public Descriptor Descriptor=new Descriptor();}public class Descriptor {public int Family=1;}}
namespace ONI_Together.Multiplayer.Common.Protocol {public enum CommandScope {Building}public class SyncTargetId {public int WorldId;public long NetId,LifecycleRevision;}}
namespace ONI_Together.Multiplayer.GameBridge.Native {public static class NativeLifecyclePatchAdapter {public static void OnConstructionCompleted(UnityEngine.GameObject go,Constructable c){}}}
namespace ONI_Together.Multiplayer.GameBridge.Native.World {public static class NativeWorldProposalTargetCapture {
 public static bool Bound=true;public static bool TryCapture(UnityEngine.GameObject go,ONI_Together.Multiplayer.Common.Protocol.CommandScope scope,out ONI_Together.Multiplayer.Common.Protocol.SyncTargetId target){var i=go.GetComponent<NativeIdentity>();target=i==null?null:new ONI_Together.Multiplayer.Common.Protocol.SyncTargetId{WorldId=go.World,NetId=i.NetId,LifecycleRevision=i.LifecycleRevision};return Bound&&target!=null&&target.NetId>0;}
}}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {public static class NativeHarmonyBootstrap {public static bool IsExecutingCanonicalTick=true;}}
namespace ONI_Together.Diagnostics {public static class ProductionLog {public static void Log(string s){}public static void LogWarning(string s){}}}
namespace ONI_Together.Multiplayer.GameBridge.Loading {public interface INativeRestoreIdentityPrefabPort {void CarryEveryIdentityThroughNativeLoad();void CarryIdentitiesThroughNativeLoad(IReadOnlyCollection<int> prefabHashes);}}
public static partial class FetchOrderProbe {
 static List<NativeIdentity> Views=new List<NativeIdentity>();
 static NativeIdentity View(UnityEngine.GameObject go){var v=go.AddOrGet<NativeIdentity>();if(!Views.Contains(v))Views.Add(v);return v;}
 static ComplexFabricator Producer(long id){var go=new UnityEngine.GameObject();var p=new ComplexFabricator {CurrentWorkingOrder=new ComplexRecipe {results=new[]{new ComplexRecipe.RecipeElement{material=new Tag{Name="Oxygen_Mask"}}}}};go.Put(p);var v=View(go);v.ObserveBinding(new ONI_Together.Multiplayer.GameBridge.Entity.EntityLifecycleIdentity{NetId=id,Revision=2});return p;}
 static FetchManager.Pickup Mask(int local){var p=Pickup("Oxygen_Mask",SimHashes.Dirt,100927,local);p.pickupable.PrimaryElement.Units=1;p.pickupable.PrimaryElement.Mass=15;p.pickupable.UnreservedFetchAmount=1;p.pickupable.gameObject.Put(new Equippable());p.pickupable.KPrefabID.gameObject=p.pickupable.gameObject;return p;}
 static byte[] Hash(){using var stream=new MemoryStream();using var w=new BinaryWriter(stream);NativeIdentity.WriteCanonicalCraftState(w);return stream.ToArray();}
 static bool Same(byte[] a,byte[] b)=>a.SequenceEqual(b);
 static void RetireViews(){foreach(var v in Views)v.OnCleanUp();Views.Clear();}
 static FetchManager.Pickup[] Complete(ComplexFabricator producer,int count,int localBase,bool fail=false){NativeCraftedPickupIdentityPatch.CompletePrefix(producer,out var state);Exception original=null;try{var output=Enumerable.Range(0,count).Select(i=>Mask(localBase+i)).ToArray();NativeCraftedPickupIdentityPatch.SpawnPostfix(producer,producer.CurrentWorkingOrder,output.Select(p=>p.pickupable.gameObject).ToList());if(fail)throw new Exception("original cancelled/partial completion failure");NativeCraftedPickupIdentityPatch.CompletePostfix(state);foreach(var p in output)View(p.pickupable.gameObject);return output;}catch(Exception e){original=e;throw;}finally{Check(ReferenceEquals(NativeCraftedPickupIdentityPatch.CompleteFinalizer(original,state),original),"original exception replaced");}}
 static void CraftedCases(){
  var assemblyField=typeof(KSerialization.Manager).GetField("assemblies",BindingFlags.NonPublic|BindingFlags.Static);var originalAssemblies=assemblyField.GetValue(null);
  assemblyField.SetValue(null,new[]{typeof(NativeIdentity).Assembly,typeof(KSerialization.Manager).Assembly,typeof(object).Assembly});
  try{CraftedCore();}finally{KSerialization.Manager.Clear();assemblyField.SetValue(null,originalAssemblies);}
 }
 static void CraftedCore(){
  RetireViews();var template=new UnityEngine.GameObject();template.Put(new Equippable());Assets.Products["Oxygen_Mask"]=template;
  var producer=Producer(123);byte[] before=Hash();var first=Complete(producer,1,600)[0];var second=Complete(producer,1,10)[0];var third=Complete(producer,1,1)[0];
  Check(!Same(before,Hash()),"counter/birth decisions absent from hash");var compare=(Comparison<FetchManager.Pickup>)((x,y)=>Patched(Without,x,y));
  Check(ReferenceEquals(First(compare,third,second,first).pickupable,first.pickupable),"three same-cell crafted masks chose local registration");
  Check(ReferenceEquals(first.pickupable.Take(15),first.pickupable),"whole equipment Take cloned native item");
  var keys=new[]{first,second,third}.Select(p=>p.pickupable.GetComponent<NativeIdentity>().ReadCraftedPickupKey(p.pickupable.KPrefabID.PrefabTag.GetHashCode()).Order).ToArray();Check(keys.SequenceEqual(new long[]{1,2,3}),"producer completion serial changed");
  byte[] host=Hash();var savedViews=Views.Select(v=>Save(v)).ToArray();RetireViews();
  var peerProducer=Producer(123);Load(peerProducer.GetComponent<NativeIdentity>(),savedViews[0]);
  var peer=new[]{Mask(903),Mask(902),Mask(901)};for(int i=0;i<3;i++){Load(View(peer[i].pickupable.gameObject),savedViews[i+1]);LoadedPrefabIdentity.ObserveDeserialized(peer[i].pickupable.KPrefabID);KPrefabIDTracker.Get().Register(peer[i].pickupable.KPrefabID);}
  Check(Same(host,Hash()),"snapshot-loaded birth hash differs from Host-dynamic state");Check(Patched(Without,peer[0],peer[1])<0&&ReferenceEquals(First(compare,peer[2],peer[1],peer[0]).pickupable,peer[0].pickupable),"loaded local saved ids replaced canonical birth order");
  var next=Complete(peerProducer,1,4)[0];Check(next.pickupable.GetComponent<NativeIdentity>().ReadCraftedPickupKey(next.pickupable.KPrefabID.PrefabTag.GetHashCode()).Order==4,"restored producer serial reused");
  byte[] good=Hash();try{Complete(peerProducer,1,20,true);throw new Exception("original failure expected");}catch(Exception e){Check(e.Message.Contains("original cancelled"),"wrong original failure");}Check(Same(good,Hash()),"partial completion consumed counter/birth");
  NativeCraftedPickupIdentityPatch.CompletePrefix(peerProducer,out var pending);try{NativeFetchPickupOrderPatch.UpdatePickupsPrefix(Manager(next),out var forbidden);throw new Exception("pending fetch accepted");}catch(InvalidOperationException e){Check(e.Message.Contains("pending craft"),"wrong pending fetch rejection");}finally{NativeCraftedPickupIdentityPatch.CompleteFinalizer(null,pending);}Check(!NativeCraftedPickupIdentityPatch.IsCompletionActive,"completion scope leaked");
  long nextOrder=peerProducer.GetComponent<NativeIdentity>().PreviewNextCraftOrder();
  CanonicalSessionWindow.IsOpen=false;var single=Complete(peerProducer,1,50)[0];Check(single.pickupable.GetComponent<NativeIdentity>().ReadCraftedPickupKey(single.pickupable.KPrefabID.PrefabTag.GetHashCode())==null&&peerProducer.GetComponent<NativeIdentity>().PreviewNextCraftOrder()==nextOrder,"single player acquired craft metadata");CanonicalSessionWindow.IsOpen=true;
  NativeHarmonyBootstrap.IsExecutingCanonicalTick=false;var outside=Complete(peerProducer,1,51)[0];Check(outside.pickupable.GetComponent<NativeIdentity>().ReadCraftedPickupKey(outside.pickupable.KPrefabID.PrefabTag.GetHashCode())==null&&peerProducer.GetComponent<NativeIdentity>().PreviewNextCraftOrder()==nextOrder,"noncanonical acquired craft metadata");NativeHarmonyBootstrap.IsExecutingCanonicalTick=true;
  peerProducer.gameObject.Put(new EntityPreview());NativeCraftedPickupIdentityPatch.CompletePrefix(peerProducer,out var preview);Check(preview==null,"preview acquired completion scope");peerProducer.gameObject.Values.Remove(typeof(EntityPreview));
  ONI_Together.Multiplayer.GameBridge.Native.World.NativeWorldProposalTargetCapture.Bound=false;try{NativeCraftedPickupIdentityPatch.CompletePrefix(peerProducer,out var unbound);throw new Exception("unadmitted producer accepted");}catch(InvalidOperationException e){Check(e.Message.Contains("admitted"),"wrong producer rejection");}finally{ONI_Together.Multiplayer.GameBridge.Native.World.NativeWorldProposalTargetCapture.Bound=true;}Check(!NativeCraftedPickupIdentityPatch.IsCompletionActive&&peerProducer.GetComponent<NativeIdentity>().PreviewNextCraftOrder()==nextOrder,"unbound scope consumed counter");
  NativeCraftedPickupIdentityPatch.CompletePrefix(peerProducer,out var partial);var intact=Mask(70);var stacked=Mask(71);stacked.pickupable.PrimaryElement.Units=2;NativeCraftedPickupIdentityPatch.SpawnPostfix(peerProducer,peerProducer.CurrentWorkingOrder,new List<UnityEngine.GameObject>{intact.pickupable.gameObject,stacked.pickupable.gameObject});Exception rejection=null;try{NativeCraftedPickupIdentityPatch.CompletePostfix(partial);throw new Exception("stacked gear accepted");}catch(InvalidOperationException e){rejection=e;Check(e.Message.Contains("intact"),"wrong stacked gear rejection");}finally{NativeCraftedPickupIdentityPatch.CompleteFinalizer(rejection,partial);}Check(intact.pickupable.GetComponent<NativeIdentity>().ReadCraftedPickupKey(intact.pickupable.KPrefabID.PrefabTag.GetHashCode())==null&&peerProducer.GetComponent<NativeIdentity>().PreviewNextCraftOrder()==nextOrder,"invalid full batch partially committed");
  var other=Producer(124);var otherMask=Complete(other,1,99)[0];Reversed(Without,next,otherMask,"multiple producers need a portable order");
  var clone=Mask(777);Load(View(clone.pickupable.gameObject),Save(next.pickupable.GetComponent<NativeIdentity>()));try{NativeFetchPickupOrderPatch.UpdatePickupsPrefix(Manager(next,clone),out var duplicated);throw new Exception("duplicate birth accepted");}catch(InvalidOperationException e){Check(e.Message.Contains("duplicated"),"wrong clone rejection");}clone.pickupable.GetComponent<NativeIdentity>().OnCleanUp();Views.Remove(clone.pickupable.GetComponent<NativeIdentity>());
  var ordinary=Pickup("Dirt",SimHashes.Dirt,900,998);var ordinary2=Pickup("Dirt",SimHashes.Dirt,900,999);Reject(Without,ordinary,ordinary2,"Ambiguous canonical fetch pickups");
  var corrupt=Mask(888);var corruptView=View(corrupt.pickupable.gameObject);typeof(NativeIdentity).GetField("_craftProducer",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(corruptView,123L);
  try{Hash();throw new Exception("partial birth hash accepted");}catch(InvalidOperationException e){Check(e.Message.Contains("partial birth"),"wrong partial birth rejection");}corruptView.OnCleanUp();Views.Remove(corruptView);
  var templateView=View(template);var producerTemplate=new UnityEngine.GameObject();producerTemplate.Put(new ComplexFabricator());var ordinaryTemplate=new UnityEngine.GameObject();
  Assets.Prefabs.Clear();Assets.Prefabs.Add(new KPrefabID{PrefabTag=new Tag{Name="MaskPrefab"},gameObject=template});Assets.Prefabs.Add(new KPrefabID{PrefabTag=new Tag{Name="FactoryPrefab"},gameObject=producerTemplate});Assets.Prefabs.Add(new KPrefabID{PrefabTag=new Tag{Name="RockPrefab"},gameObject=ordinaryTemplate});
  template.Values.Remove(typeof(NativeIdentity));new NativeRestoreIdentityPrefabPort().CarryIdentitiesThroughNativeLoad(Array.Empty<int>());
  Check(template.GetComponent<NativeIdentity>()!=null&&producerTemplate.GetComponent<NativeIdentity>()!=null&&ordinaryTemplate.GetComponent<NativeIdentity>()==null,"NI0 craft fields were not carried through selective native restore");
  var legacy=Producer(999);var legacyView=legacy.GetComponent<NativeIdentity>();var serialization=KSerialization.Manager.GetSerializationTemplate(typeof(NativeIdentity));var fullFields=serialization.serializableFields.ToArray();serialization.serializableFields.RemoveAll(f=>f.field.Name.StartsWith("_craft")||f.field.Name=="_completedCraftOrders");var legacyBytes=Save(legacyView);serialization.serializableFields.Clear();serialization.serializableFields.AddRange(fullFields);var restoredLegacy=View(new UnityEngine.GameObject());Load(restoredLegacy,legacyBytes);Check(restoredLegacy.PreviewNextCraftOrder()==1&&restoredLegacy.ReadCraftedPickupKey(12)==null,"legacy absent fields did not keep zero defaults");
  RetireViews();NativeIdentity.ResetCraftViews();Check(Hash().Length==12,"world reset retained old craft references");
 }
 // Real KSerialization Serializer/Deserializer is supplied by the regression runner.
 static byte[] Save(NativeIdentity view){using var body=new MemoryStream();using var bw=new BinaryWriter(body);KSerialization.Serializer.SerializeTypeless(view,bw);using var s=new MemoryStream();using var w=new BinaryWriter(s);KSerialization.Manager.SerializeDirectory(w);w.Write(body.ToArray());return s.ToArray();}
 static void Load(NativeIdentity view,byte[] bytes){var r=new FastReader(bytes);KSerialization.Manager.DeserializeDirectory(r);Check(KSerialization.Deserializer.DeserializeTypeless(view,r),"native KSerialization restore failed");}
}
""";
}
