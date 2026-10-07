using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeBuildingEnabledPolicyRegressionTests
{
    private static void VerifyInitialIdentityLoad(string root)
    {
        string Read(string file) => File.ReadAllText(Path.Combine(root, "ONI_Together/Multiplayer/GameBridge/Native", file));
        SyntaxNode Parse(string file) => CSharpSyntaxTree.ParseText(Read(file)).GetRoot();
        string Method(SyntaxNode source, string name, Func<MethodDeclarationSyntax, bool>? predicate = null)
            => source.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name && (predicate == null || predicate(m))).ToString();
        var targets = Parse("NativeTargetHandlePort.cs");
        var adapter = Parse("NativeLifecyclePatchAdapter.cs");
        var identity = targets.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == "NativeIdentity");
        string members = string.Join("\n", identity.Members.OfType<FieldDeclarationSyntax>().Where(f => f.AttributeLists.ToString().Contains("Serialize")));
        foreach (string name in new[] { "NetId", "LifecycleRevision", "Family" }) members += identity.Members.OfType<PropertyDeclarationSyntax>().Single(p => p.Identifier.ValueText == name).ToString();
        foreach (string name in new[] { "ObserveBinding", "ClearUnadmitted" }) members += Method(targets, name);
        string source = InitialLoadFixture.Replace("/* IDENTITY */", members).Replace("/* PREFIX */", Method(Parse("NativeWorldLifecycleAdapter.cs"), "LoadReaderPrefix"))
            .Replace("/* CARRY_PORT */", Parse("NativeRestoreIdentityPrefabPort.cs").DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == "NativeRestoreIdentityPrefabPort").ToString())
            .Replace("/* BIND */", Method(targets, "Bind")).Replace("/* CAPTURE */", Method(targets, "TryCapture", m => m.ParameterList.Parameters[0].Type!.ToString() == "GameObject"))
            .Replace("/* IS_OTHER */", Method(targets, "IsBoundToOther")).Replace("/* TO_TARGET */", Method(targets, "ToTarget"))
            .Replace("/* OBSERVATION */", string.Join("\n", new[] { "OnSpawnPostfix", "TryReadAdmittedIdentityView", "TryAdoptSavedIdentity", "Discard", "Observe", "TryGetExactIdentity" }.Select(name => Method(adapter, name))))
            .Replace("/* NATIVE_LOAD */", InitialLoadNativeBody);
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(LifecycleRegistry).Assembly.Location).Append(Type.GetType("KSerialization.Manager, Assembly-CSharp-firstpass", true)!.Assembly.Location)
            .Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("InitialIdentityLoad_" + Guid.NewGuid(), new[] { CSharpSyntaxTree.ParseText(source) }, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream(); var emitted = compilation.Emit(stream);
        if (!emitted.Success) throw new InvalidOperationException(string.Join(";", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(stream.ToArray()).GetType("InitialIdentityLoadProbe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null) { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
    }

    private const string InitialLoadFixture = """
using System;using System.IO;using System.Linq;using System.Reflection;using System.Collections.Generic;using KSerialization;
using UnityEngine;using ONI_Together.Diagnostics;using ONI_Together.Multiplayer.GameBridge.Entity;using ONI_Together.Multiplayer.Common.Protocol;using ONI_Together.Multiplayer.GameBridge.Native;using ONI_Together.Multiplayer.GameBridge.Loading;
namespace UnityEngine{
 public sealed class GameObject{public int World,PrefabHash=999;public bool Destroyed;readonly Dictionary<Type,object> values=new();public T GetComponent<T>()where T:class=>values.TryGetValue(typeof(T),out var v)?v as T:null;public bool TryGetComponent<T>(out T value)where T:class{value=GetComponent<T>();return value!=null;}public T AddOrGet<T>()where T:class,new(){var value=GetComponent<T>();if(value==null){value=new T();values.Add(typeof(T),value);if(value is KMonoBehaviour mono)mono.gameObject=this;}return value;}public object AddComponent(Type type){var value=Activator.CreateInstance(type);values.Add(type,value);if(value is KMonoBehaviour mono)mono.gameObject=this;return value;}public T AddComponent<T>()where T:class,new()=>AddOrGet<T>();public T[] GetComponents<T>()where T:class=>values.Values.OfType<T>().ToArray();public bool IsNullOrDestroyed()=>Destroyed;public int GetMyWorldId()=>World;public HashTag PrefabID()=>new(PrefabHash);public GameObject Clone(){var next=new GameObject{World=World,PrefabHash=PrefabHash};foreach(var key in values.Keys)next.AddComponent(key);return next;}}
}
public class HashTag{public int Value;public HashTag(int value){Value=value;}public override int GetHashCode()=>Value;public override string ToString()=>"CeilingLight";}
[SerializationConfig(MemberSerialization.OptIn)]public class KMonoBehaviour{public GameObject gameObject;public T GetComponent<T>()where T:class=>gameObject.GetComponent<T>();}
public class KPrefabID:KMonoBehaviour{public HashTag PrefabTag=>gameObject.PrefabID();}
public class Equippable{}public class ComplexFabricator{}public class DissolvingElementDiseaseEmitter:KMonoBehaviour{}
public static class Assets{public static List<KPrefabID> Prefabs=new();}
public static class DebugUtil{public static void DevAssert(bool value,string text){if(!value)throw new Exception(text);}public static void LogErrorArgs(params object[] values){throw new Exception("unexpected native load error");}public static void LogWarningArgs(params object[] values){throw new Exception("unexpected native load offset");}}
public interface ISaveLoadableDetails{void Deserialize(IReader reader);}
public interface ISerializableComponentManager{void Deserialize(GameObject value,IReader reader);}
public class SaveLoadRoot:KMonoBehaviour{static readonly Dictionary<string,ISerializableComponentManager> serializableComponentManagers=new();static readonly Dictionary<Type,string> sTypeToString=new();public readonly List<string> m_optionalComponentTypeNames=new();public static void LoadForTest(GameObject value,IReader reader)=>LoadInternal(value,reader);/* NATIVE_LOAD */}
namespace ONI_Together.Multiplayer.GameBridge.Loading{public interface INativeRestoreIdentityPrefabPort{void CarryEveryIdentityThroughNativeLoad();void CarryIdentitiesThroughNativeLoad(IReadOnlyCollection<int> hashes);}public class NativeWorldLoadOperationAttachment{}public enum NativeWorldLoadKind{SnapshotArtifact}}
namespace ONI_Together.Diagnostics{public static class ProductionLog{public static int Carries;public static void Log(string value){if(value.Contains("carried the identity"))Carries++;}public static void Debug(string value){}public static void LogWarning(string value){}}}
namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation{public static class CanonicalDissolvingInputs{public static void Register(object value){}}}
namespace ONI_Together.Multiplayer.GameBridge.Native{
 [SerializationConfig(MemberSerialization.OptIn)]public class NativeIdentity:KMonoBehaviour{/* IDENTITY */}
 /* CARRY_PORT */
 public class NativeWorldLoadOperationSlot{public bool Claimed;public int Calls;public Exception Failure;public NativeWorldLoadOperationAttachment AttachNativeLoad(NativeWorldLoadKind kind){Calls++;if(Failure!=null)throw Failure;return Claimed?new NativeWorldLoadOperationAttachment():null;}}
 public class NativeWorldLifecycleAdapter{public static NativeWorldLifecycleAdapter Current;readonly NativeWorldLoadOperationSlot _operations;public NativeWorldLifecycleAdapter(NativeWorldLoadOperationSlot operations){_operations=operations;Current=this;}static NativeWorldLifecycleAdapter Installed()=>Current;/* PREFIX */}
 public class NativeTargetHandlePort{sealed class NativeTargetHandle{public ExpectedBindingDescriptor Binding;public GameObject GameObject;public NativeTargetHandle(ExpectedBindingDescriptor binding,GameObject value){Binding=binding;GameObject=value;}}readonly Dictionary<long,NativeTargetHandle> _handles=new();static void PrepareConstructionIdentityPrefab(EntityLifecycleIdentity identity,GameObject value){}/* BIND */ /* CAPTURE */ /* IS_OTHER */ /* TO_TARGET */public bool TryCaptureIncubationSpawn(GameObject value,out EntityLifecycleIdentity identity){identity=null;return false;}}
 public class NativeLifecyclePatchAdapter{static NativeLifecyclePatchAdapter Current;readonly LifecycleRegistry _lifecycles;readonly NativeTargetHandlePort _nativeTargets;readonly INativeLifecycleObservationSink _observations;public NativeLifecyclePatchAdapter(LifecycleRegistry life,NativeTargetHandlePort handles){_lifecycles=life;_nativeTargets=handles;_observations=new ONI_Together.Multiplayer.Integration.Bootstrap.ProductionNativeLifecycleObservationSink(life);Current=this;}static NativeLifecyclePatchAdapter Installed()=>Current;/* OBSERVATION */}
}
public static class InitialIdentityLoadProbe{
 static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}static LifecycleRegistry Registry()=>new(new EntityIdAllocator(),new ONI_Together.Multiplayer.Integration.Bootstrap.ProductionLifecycleEventLedger());
 static readonly EntityLifecycleIdentity Identity=new(192,2,new EntityAllocationDescriptor(EntityFamily.Building,999,0));
 static byte[] Save(GameObject value){var view=value.GetComponent<NativeIdentity>();using var body=new MemoryStream();using var writer=new BinaryWriter(body);writer.Write(view==null?0:1);if(view!=null){using var component=new MemoryStream();using var cw=new BinaryWriter(component);Serializer.SerializeTypeless(view,cw);writer.WriteKleiString(view.GetType().ToString());writer.Write((int)component.Length);writer.Write(component.ToArray());}using var output=new MemoryStream();using var ow=new BinaryWriter(output);Manager.SerializeDirectory(ow);ow.Write(body.ToArray());return output.ToArray();}
 static GameObject Load(GameObject prefab,byte[] bytes){var value=prefab.Clone();var reader=new FastReader(bytes);Manager.DeserializeDirectory(reader);SaveLoadRoot.LoadForTest(value,reader);Check(reader.Position==bytes.Length,"native loader did not consume exact component bytes");return value;}
 static GameObject Prefab(){var value=new GameObject();Assets.Prefabs=new(){value.AddOrGet<KPrefabID>()};value.AddOrGet<SaveLoadRoot>();return value;}
 static void Spawn(GameObject value,LifecycleRegistry life,NativeTargetHandlePort handles){new NativeLifecyclePatchAdapter(life,handles);NativeLifecyclePatchAdapter.OnSpawnPostfix(value.GetComponent<NativeIdentity>()??new KMonoBehaviour{gameObject=value});}
 static byte[] Seal(LifecycleRegistry life)=>new ONI_Together.Multiplayer.GameBridge.Simulation.LifecycleStateHashContributor(life).CaptureCanonicalState().ToArray();
 static void Field(NativeIdentity view,string name,object value)=>typeof(NativeIdentity).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(view,value);
 static long Counter(GameObject value)=>(long)typeof(NativeIdentity).GetField("_completedCraftOrders",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(value.GetComponent<NativeIdentity>());
 static void Gear(GameObject value){var view=value.GetComponent<NativeIdentity>();Check(view.NetId==0&&view.LifecycleRevision==0,"equipment birth unexpectedly minted lifecycle id");foreach(var pair in new Dictionary<string,object>{{"_craftWorld",0},{"_craftProducer",192L},{"_craftRevision",2L},{"_craftOrder",7L},{"_craftProductOrdinal",1},{"_craftPrefabHash",12}})Check(Equals(typeof(NativeIdentity).GetField(pair.Key,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(view),pair.Value),"equipment birth did not survive native load: "+pair.Key);}
 public static void Run(){var field=typeof(Manager).GetField("assemblies",BindingFlags.NonPublic|BindingFlags.Static);var prior=field.GetValue(null);field.SetValue(null,new[]{typeof(NativeIdentity).Assembly,typeof(Manager).Assembly,typeof(object).Assembly});try{RunCore();}finally{Manager.Clear();field.SetValue(null,prior);}}
 static void RunCore(){
  var source=new GameObject();source.AddOrGet<NativeIdentity>().ObserveBinding(Identity);Field(source.GetComponent<NativeIdentity>(),"_completedCraftOrders",7L);var original=Save(source);
  var missingPrefab=Prefab();var missing=Load(missingPrefab,original);Check(missing.GetComponent<NativeIdentity>()==null,"native load should skip unavailable identity component");var lostSnapshot=Save(missing);new NativeRestoreIdentityPrefabPort().CarryEveryIdentityThroughNativeLoad();var tooLate=Load(missingPrefab,lostSnapshot);Check(tooLate.GetComponent<NativeIdentity>().NetId==0,"late prefab preparation incorrectly recovered skipped fields");
  var prefab=Prefab();var gearPrefab=new GameObject{PrefabHash=12};gearPrefab.AddOrGet<SaveLoadRoot>();Assets.Prefabs.Add(gearPrefab.AddOrGet<KPrefabID>());var gearSource=new GameObject{PrefabHash=12};var gearView=gearSource.AddOrGet<NativeIdentity>();foreach(var pair in new Dictionary<string,object>{{"_craftWorld",0},{"_craftProducer",192L},{"_craftRevision",2L},{"_craftOrder",7L},{"_craftProductOrdinal",1},{"_craftPrefabHash",12}})Field(gearView,pair.Key,pair.Value);var gearSaved=Save(gearSource);
  var operations=new NativeWorldLoadOperationSlot();new NativeWorldLifecycleAdapter(operations);NativeWorldLifecycleAdapter.LoadReaderPrefix(out var unclaimed);Check(unclaimed==null&&operations.Calls==1&&prefab.GetComponent<NativeIdentity>()?.NetId==0,"ordinary load did not prepare component without numbering");var firstGear=Load(gearPrefab,gearSaved);Gear(firstGear);var capturedGear=Save(firstGear);
  var loaded=Load(prefab,original);Check(loaded.GetComponent<NativeIdentity>().NetId==192&&loaded.GetComponent<NativeIdentity>().LifecycleRevision==2&&loaded.GetComponent<NativeIdentity>().Family==1&&Counter(loaded)==7,"actual KSerialization failed preserving saved identity/counter");
  var firstLife=Registry();var firstHandles=new NativeTargetHandlePort();Spawn(loaded,firstLife,firstHandles);Check(firstHandles.TryCapture(loaded,CommandScope.Building,out var firstTarget)&&firstTarget.Equals(Identity.ToTarget(CommandScope.Building)),"ordinary loaded saved identity was not adopted exactly");
  var captured=Save(loaded);var hostLife=Registry();var hostHandles=new NativeTargetHandlePort();var host=Load(prefab,captured);Spawn(host,hostLife,hostHandles);Check(hostHandles.TryCapture(host,CommandScope.Building,out var hostTarget)&&hostTarget.Equals(firstTarget)&&Counter(host)==7,"host reload changed saved target/counter");Gear(Load(gearPrefab,capturedGear));
  var snapshot=hostLife.CaptureSnapshot();var clientLife=Registry();clientLife.RestoreSnapshot(snapshot);clientLife.BeginSnapshotAuthority();var clientHandles=new NativeTargetHandlePort();var client=Load(prefab,captured);Spawn(client,clientLife,clientHandles);Check(clientHandles.TryCapture(client,CommandScope.Building,out var clientTarget)&&clientTarget.Equals(hostTarget)&&Counter(client)==7&&Seal(clientLife).SequenceEqual(Seal(hostLife)),"client authoritative restore did not reproduce host target/seal/counter");Gear(Load(gearPrefab,capturedGear));
  int carries=ONI_Together.Diagnostics.ProductionLog.Carries;operations.Claimed=true;NativeWorldLifecycleAdapter.LoadReaderPrefix(out var claimed);Check(claimed!=null&&ONI_Together.Diagnostics.ProductionLog.Carries==carries,"claimed load repeated ordinary prefab preparation");
  var attachmentFailure=new InvalidOperationException("active load boundary");operations.Failure=attachmentFailure;Exception caught=null;try{NativeWorldLifecycleAdapter.LoadReaderPrefix(out _);}catch(Exception error){caught=error;}Check(ReferenceEquals(caught,attachmentFailure)&&ONI_Together.Diagnostics.ProductionLog.Carries==carries,"attachment failure lost original exception or entered carry");operations.Failure=null;operations.Claimed=false;var allPrefabs=Assets.Prefabs;Assets.Prefabs=null;caught=null;try{NativeWorldLifecycleAdapter.LoadReaderPrefix(out _);}catch(Exception error){caught=error;}Check(caught is InvalidOperationException&&caught.Message=="Native identity restore has no prefab catalogue.","missing prefab catalogue was silently bypassed");Assets.Prefabs=allPrefabs;
  var legacy=Save(new GameObject());var legacyLoaded=Load(prefab,legacy);var legacyLife=Registry();var legacyHandles=new NativeTargetHandlePort();Spawn(legacyLoaded,legacyLife,legacyHandles);Check(legacyLoaded.GetComponent<NativeIdentity>().NetId==0&&!legacyHandles.TryCapture(legacyLoaded,CommandScope.Building,out _)&&legacyLife.CaptureSnapshot().Entries.Count==0&&legacyLife.CaptureSnapshot().Allocator.NextNetId==1,"old save/default prefab minted identity");
  var absentLife=Registry();absentLife.BeginSnapshotAuthority();var absentHandles=new NativeTargetHandlePort();var absent=Load(prefab,captured);Spawn(absent,absentLife,absentHandles);Check(absent.GetComponent<NativeIdentity>().NetId==0&&!absentHandles.TryCapture(absent,CommandScope.Building,out _)&&absentLife.CaptureSnapshot().Entries.Count==0,"client adopted an identity absent from its authoritative snapshot");
 }
}
""";
}
