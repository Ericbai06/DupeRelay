namespace ONI_Together.HeadlessTests;

internal static partial class NativeFetchPickupOrderRegressionTests
{
    private const string Fixture = """
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using System.Threading;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

public enum SimHashes { Dirt=1624244999,SandStone=493438017 }
public struct Tag { public string Name; public override string ToString()=>Name; public override int GetHashCode(){unchecked{uint h=0;foreach(char c in Name??"")h=(uint)char.ToLowerInvariant(c)+(h<<6)+(h<<16)-h;return (int)h;}} }
public sealed class KPrefabID {
    public Tag PrefabTag; public int InstanceID; public bool conflicted,pendingDestruction; public UnityEngine.GameObject gameObject;
    public T GetComponent<T>() where T:class=>gameObject?.GetComponent<T>();
    public static bool operator ==(KPrefabID a,KPrefabID b){if(Thread.CurrentThread.ManagedThreadId!=PrimaryElement.MainThread)throw new Exception("Unity equality used in worker identity validation");return ReferenceEquals(a,b);}
    public static bool operator !=(KPrefabID a,KPrefabID b)=>!(a==b);
    public override bool Equals(object value)=>ReferenceEquals(this,value);
    public override int GetHashCode()=>System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
}
public sealed class KPrefabIDTracker {
    static KPrefabIDTracker Instance=new KPrefabIDTracker();
    readonly Dictionary<int,KPrefabID> Values=new Dictionary<int,KPrefabID>();
    public static KPrefabIDTracker Get()=>Instance;
    public void Register(KPrefabID value)=>Values[value.InstanceID]=value;
    public KPrefabID GetInstance(int id)=>Values.TryGetValue(id,out var value)?value:null;
}
public sealed class PrimaryElement {
    public static int MainThread;
    public SimHashes ElementID; public float Units=150,Mass=150;
    float temperature=295; byte diseaseIdx=255; int diseaseCount;
    static void Guard() {if(Thread.CurrentThread.ManagedThreadId!=MainThread)throw new Exception("Unity-backed physical getter read on worker");}
    public float Temperature {get {Guard();return temperature;}set {temperature=value;}}
    public byte DiseaseIdx {get {Guard();return diseaseIdx;}set {diseaseIdx=value;}}
    public int DiseaseCount {get {Guard();return diseaseCount;}set {diseaseCount=value;}}
}
public sealed class Pickupable {
 public KPrefabID KPrefabID; public PrimaryElement PrimaryElement; public int cachedCell; public float UnreservedFetchAmount=150;
 public Func<Pickupable,float,Pickupable> OnTake; public UnityEngine.GameObject gameObject=new UnityEngine.GameObject();
 public Pickupable(){gameObject.Put(this);} public T GetComponent<T>() where T:class { if(Thread.CurrentThread.ManagedThreadId!=PrimaryElement.MainThread)throw new Exception("component lookup on worker");return gameObject.GetComponent<T>();}
 public Pickupable Take(float amount)=>OnTake==null?this:OnTake(this,amount);
}
public sealed class FetchManager {
    public struct Pickup { public Pickupable pickupable; public int tagBitsHash,masterPriority,freshness,foodQuality; public ushort PathCost; }
    public struct Fetchable {public Pickupable pickupable;}
    public sealed class Vector {public List<Fetchable> Values=new List<Fetchable>();public List<Fetchable> GetDataList()=>Values;}
    public sealed class FetchablesByPrefabId {public Vector fetchables=new Vector();}
    public Dictionary<int,FetchablesByPrefabId> prefabIdToFetchables=new Dictionary<int,FetchablesByPrefabId>();
}
namespace HarmonyLib {
    public sealed class HarmonyMethod { public HarmonyMethod(MethodInfo method) {} }
    public sealed class Harmony { public void Patch(MethodInfo target,HarmonyMethod postfix=null,HarmonyMethod prefix=null,HarmonyMethod finalizer=null) {} }
    public static class AccessTools { public static MethodInfo Method(Type type,string name)=>type.GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public); }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
    public sealed class NativeHarmonyTargetCatalog { public MethodInfo Get(string id)=>null; }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
    public static class CanonicalSessionWindow { public static bool IsOpen; }
}
public static partial class FetchOrderProbe {
    static Comparison<FetchManager.Pickup> Including,Without;
    static void Check(bool value,string message) { if(!value)throw new Exception(message); }
    static FetchManager.Pickup Pickup(string prefab,SimHashes material,int cell,int localId,int? savedId=null) {
        var id=new KPrefabID {PrefabTag=new Tag {Name=prefab},InstanceID=localId};
        if(savedId.HasValue) { LoadedPrefabIdentity.ObserveDeserialized(id);KPrefabIDTracker.Get().Register(id); }
        return new FetchManager.Pickup {pickupable=new Pickupable {
            KPrefabID=id,
            PrimaryElement=new PrimaryElement {ElementID=material}, cachedCell=cell},
            foodQuality=5,PathCost=4};
    }
    static int Patched(Comparison<FetchManager.Pickup> native,FetchManager.Pickup a,FetchManager.Pickup b) {
        NativeFetchPickupOrderPatch.UpdatePickupsPrefix(Manager(a,b),out var batch);
        try {int result=native(a,b); NativeFetchPickupOrderPatch.ComparePostfix(a,b,ref result);return result;}
        finally {
            var failure=NativeFetchPickupOrderPatch.UpdatePickupsFinalizer(null,batch);
            if(failure!=null)throw failure;
        }
    }
    static FetchManager Manager(params FetchManager.Pickup[] pickups) {
        var manager=new FetchManager();var group=new FetchManager.FetchablesByPrefabId();manager.prefabIdToFetchables.Add(0,group);
        foreach(var pickup in pickups)group.fetchables.Values.Add(new FetchManager.Fetchable {pickupable=pickup.pickupable});
        return manager;
    }
    static FetchManager.Pickup First(Comparison<FetchManager.Pickup> compare,params FetchManager.Pickup[] candidates) {
        var values=new List<FetchManager.Pickup>(candidates);values.Sort(compare);return values[0];
    }
    static void Reversed(Comparison<FetchManager.Pickup> native,FetchManager.Pickup a,FetchManager.Pickup b,string message) {
        Comparison<FetchManager.Pickup> compare=(x,y)=>Patched(native,x,y);
        var forward=First(compare,a,b);var reverse=First(compare,b,a);
        Check(ReferenceEquals(forward.pickupable,reverse.pickupable),message);
        int ab=compare(a,b),ba=compare(b,a);Check(ab!=0&&Math.Sign(ab)==-Math.Sign(ba),"tie comparator antisymmetry");
    }
    static void Reject(Comparison<FetchManager.Pickup> native,FetchManager.Pickup a,FetchManager.Pickup b,string fragment) {
        float mass=a.pickupable.PrimaryElement.Mass,otherMass=b.pickupable.PrimaryElement.Mass;
        try {Patched(native,a,b);throw new Exception("ambiguous or invalid tie unexpectedly accepted");}
        catch(InvalidOperationException error) {Check(error.Message.Contains(fragment),"wrong tie rejection: "+error.Message);}
        Check(a.pickupable.PrimaryElement.Mass==mass&&b.pickupable.PrimaryElement.Mass==otherMass,"comparison must not mutate physical state");
    }
    public static void Run(Delegate including,Delegate without) {
        PrimaryElement.MainThread=Thread.CurrentThread.ManagedThreadId;
        Including=(Comparison<FetchManager.Pickup>)including;Without=(Comparison<FetchManager.Pickup>)without;
        var dirt=Pickup("Dirt",SimHashes.Dirt,91352,900);
        var stone=Pickup("SandStone",SimHashes.SandStone,89881,100);
        Check(Without(dirt,stone)==0&&Including(dirt,stone)==0,"native equal-cost non-food materials must tie");
        Check(First(Without,dirt,stone).pickupable.PrimaryElement.ElementID
            !=First(Without,stone,dirt).pickupable.PrimaryElement.ElementID,
            "negative baseline must reproduce opposite material selection under reverse registration");
        CanonicalSessionWindow.IsOpen=false;
        Check(Patched(Without,dirt,stone)==0,"single player comparer unchanged");
        CanonicalSessionWindow.IsOpen=true;
        Reversed(Without,dirt,stone,"global materials must select the same pickup regardless of registration");
        Reversed(Including,dirt,stone,"prefab priority comparer must also be total on portable distinctions");
        var sameMaterial=Pickup("Dirt",SimHashes.Dirt,91353,1);
        Reversed(Including,dirt,sameMaterial,"same material cell tie must be portable");
        var changedTemperature=Pickup("Dirt",SimHashes.Dirt,91352,1);
        changedTemperature.pickupable.PrimaryElement.Temperature=296;
        Reversed(Without,dirt,changedTemperature,"physical temperature tie must be portable");
        var savedA=Pickup("Dirt",SimHashes.Dirt,91352,30,30);
        var savedB=Pickup("Dirt",SimHashes.Dirt,91352,40,40);
        Reversed(Without,savedA,savedB,"same-state saved stacks must use validated deserialized identity");
        savedA.pickupable.KPrefabID.conflicted=true;
        Reject(Without,savedA,savedB,"lost its deserialized identity");
        savedA.pickupable.KPrefabID.conflicted=false;savedA.pickupable.KPrefabID.pendingDestruction=true;
        Reject(Without,savedA,savedB,"lost its deserialized identity");
        savedA.pickupable.KPrefabID.pendingDestruction=false;savedA.pickupable.KPrefabID.InstanceID=31;
        Reject(Without,savedA,savedB,"lost its deserialized identity");
        savedA.pickupable.KPrefabID.InstanceID=30;
        KPrefabIDTracker.Get().Register(new KPrefabID {InstanceID=30});
        Reject(Without,savedA,savedB,"lost its deserialized identity");
        KPrefabIDTracker.Get().Register(savedA.pickupable.KPrefabID);
        var exactDynamic=Pickup("Dirt",SimHashes.Dirt,91352,1);
        Reject(Without,dirt,exactDynamic,"Ambiguous canonical fetch pickups");
        NativeFetchPickupOrderPatch.UpdatePickupsPrefix(Manager(dirt,exactDynamic),out var workerBatch);
        var worker=Task.Run(()=> {
            int result=Without(dirt,exactDynamic);
            NativeFetchPickupOrderPatch.ComparePostfix(dirt,exactDynamic,ref result);
            return result;
        });
        Check(worker.GetAwaiter().GetResult()==0,"background comparer must return without throwing or hanging");
        var workerFailure=NativeFetchPickupOrderPatch.UpdatePickupsFinalizer(null,workerBatch);
        Check(workerFailure is InvalidOperationException&&workerFailure.Message.Contains("Ambiguous canonical fetch pickups"),
            "main UpdatePickups must reject the completed ambiguous job result");
        Reversed(Without,savedA,savedB,"failed worker batch must release its scope for future work");
        NativeFetchPickupOrderPatch.UpdatePickupsPrefix(Manager(savedA,savedB),out var loadedWorkerBatch);
        int workerSavedResult=Task.Run(()=> {
            int result=Without(savedA,savedB);NativeFetchPickupOrderPatch.ComparePostfix(savedA,savedB,ref result);return result;
        }).GetAwaiter().GetResult();
        Check(workerSavedResult<0&&NativeFetchPickupOrderPatch.UpdatePickupsFinalizer(null,loadedWorkerBatch)==null,
            "valid deserialized identities must be checked without Unity APIs on the worker");
        NativeFetchPickupOrderPatch.UpdatePickupsPrefix(Manager(dirt),out var missingBatch);
        int missing=Without(dirt,stone);NativeFetchPickupOrderPatch.ComparePostfix(dirt,stone,ref missing);
        Check(missing==0&&NativeFetchPickupOrderPatch.UpdatePickupsFinalizer(null,missingBatch).Message.Contains("incomplete pickup identity"),
            "a candidate missing from the job snapshot must be refused at the main-thread boundary");
        NativeFetchPickupOrderPatch.UpdatePickupsPrefix(Manager(dirt,stone),out var errorBatch);
        var nativeError=new Exception("native error");
        Check(ReferenceEquals(nativeError,NativeFetchPickupOrderPatch.UpdatePickupsFinalizer(nativeError,errorBatch)),
            "native errors must be preserved while clearing the batch");
        NativeFetchPickupOrderPatch.UpdatePickupsPrefix(Manager(dirt,stone),out var outerBatch);
        try {NativeFetchPickupOrderPatch.UpdatePickupsPrefix(Manager(dirt,stone),out var unexpected);throw new Exception("reentrant batch accepted");}
        catch(InvalidOperationException error) {Check(error.Message.Contains("overlap"),"wrong reentrant rejection");}
        Check(NativeFetchPickupOrderPatch.UpdatePickupsFinalizer(null,outerBatch)==null,"reentrant rejection must retain the outer batch");
        Check(Patched(Without,dirt,dirt)==0,"self-comparison is always zero");
        CraftedCases();
        // Altering only process-local ids cannot alter any portable distinction.
        dirt.pickupable.KPrefabID.InstanceID=1;stone.pickupable.KPrefabID.InstanceID=90000;
        Reversed(Without,dirt,stone,"dynamic allocator differences must not influence material ordering");
        foreach(var native in new[]{Including,Without}) {
            var near=Pickup("SandStone",SimHashes.SandStone,89881,100);near.PathCost=1;
            int result=native(dirt,near);Check(result!=0&&Patched(native,dirt,near)==result,"native path cost precedence");
            var quality=stone;quality.foodQuality=10;
            result=native(dirt,quality);Check(result!=0&&Patched(native,dirt,quality)==result,"native food quality precedence");
            var fresh=stone;fresh.freshness=3;
            result=native(dirt,fresh);Check(result!=0&&Patched(native,dirt,fresh)==result,"native freshness precedence");
        }
        var priority=stone;priority.masterPriority=9;
        Check(Including(dirt,priority)!=0&&Patched(Including,dirt,priority)==Including(dirt,priority),"native master priority precedence");
        var tags=stone;tags.tagBitsHash=3;
        Check(Including(dirt,tags)!=0&&Patched(Including,dirt,tags)==Including(dirt,tags),"native tag-group precedence");
    }
}
""";
}
