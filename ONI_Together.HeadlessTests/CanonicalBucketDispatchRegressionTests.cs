using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalBucketDispatchRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS canonical bucket and entry dispatch, stable handle remapping, factory identities and dynamic callbacks"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL bucket dispatch: " + error); return 1; }
    }

    internal static void Verify()
    {
        string libs = ModAssemblyFixture.ResolveGameLibs();
        using var firstpass = AssemblyDefinition.ReadAssembly(Path.Combine(libs, "Assembly-CSharp-firstpass.dll"));
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(libs, "Assembly-CSharp.dll"));
        TypeDefinition group = firstpass.MainModule.GetType("StateMachineUpdater").NestedTypes.Single(t => t.Name == "BucketGroup");
        VerifyUpdaterUpdateShape(firstpass);
        MethodDefinition advance = group.Methods.Single(m => m.Name == "AdvanceOneSubTick");
        Require(Calls(advance).Count(IsFrameGetter) == 1, "dispatch must obtain exactly one registered frame list");
        Require(Calls(advance).Count(m => m.DeclaringType.Name == "BaseUpdateBucket" && m.Name == "Update") == 1
            && Calls(advance).Count(m => m.DeclaringType.Name == "BaseUpdateBucket" && m.Name == "get_count") == 1,
            "the original live count check and virtual bucket update changed");
        Require(advance.Body.Instructions.Count(i => i.OpCode.Code == Code.Stfld && i.Operand is FieldReference f && f.Name == "nextUpdateIndex") == 1,
            "the original dispatch cursor update changed");
        Require(group.Methods.All(m => !m.Name.Contains("RemoveBucket", StringComparison.Ordinal)), "bucket removal now needs dispatch-view review");
        MethodDefinition[] factories = new[] { game, firstpass }.SelectMany(a => a.MainModule.Types).SelectMany(AllTypes)
            .SelectMany(t => t.Methods).Where(m => m.HasBody && m.Body.Instructions.Any(i => i.OpCode.Code == Code.Newobj
                && i.Operand is MethodReference called && called.DeclaringType.Name == "UpdateBucketWithUpdater`1")).ToArray();
        Require(factories.Length == 2 && factories.Any(m => m.Name == "InternalUpdate") && factories.Any(m => m.Name == "ManifestEntry"),
            "unreviewed bucket factory bypasses definition-based identity");
        MethodDefinition sceneAwake = game.MainModule.GetType("SceneInitializerLoader").Methods.Single(m => m.Name == "Awake");
        Require(Calls(sceneAwake).Any(m => m.DeclaringType.Name == "StateMachineManager" && m.Name == "Clear")
            && !Calls(sceneAwake).Any(m => m.DeclaringType.Name == "StateMachineUpdater" && m.Name == "Clear"),
            "the independent definition-registry retirement boundary changed");
        MethodDefinition reset = firstpass.MainModule.GetType("SimAndRenderScheduler").Methods.Single(m => m.Name == "Reset");
        Require(reset.Body.Instructions.Any(i => i.OpCode.Code == Code.Stsfld && i.Operand is FieldReference f && f.Name == "_instance")
            && !Calls(reset).Any(m => m.DeclaringType.Name == "StateMachineUpdater"), "scheduler Reset no longer retires independently of its buckets");
        Type probe = CompileProduction(advance);
        probe.GetMethod("Run")!.Invoke(null, null);
        using var built = AssemblyDefinition.ReadAssembly(new MemoryStream(ModAssemblyFixture.Load().PeImage));
        int installs = built.MainModule.Types.SelectMany(AllTypes).SelectMany(t => t.Methods).Where(m => m.HasBody)
            .SelectMany(Calls).Count(m => m.DeclaringType.Name == "NativeBucketDispatchPatch" && m.Name == "Install");
        Require(installs == 1, "production must install the dispatch view exactly once");
    }

    private static void VerifyUpdaterUpdateShape(AssemblyDefinition firstpass)
    {
        TypeDefinition updater = firstpass.MainModule.GetType("UpdateBucketWithUpdater`1");
        MethodDefinition? update = updater?.Methods.SingleOrDefault(method => method.Name == "Update");
        Require(update is { HasBody: true }, "updater bucket no longer exposes the reviewed Update body");
        Instruction[] instructions = update!.Body.Instructions.ToArray();
        int loadData = Array.FindIndex(instructions, instruction => instruction.Operand is MethodReference method
            && method.Name == "GetDataList");
        int freePending = Array.FindIndex(instructions, instruction => instruction.Operand is MethodReference method
            && method.Name == "Free" && method.DeclaringType.Name.StartsWith("KCompactedVector", StringComparison.Ordinal));
        int clearPending = Array.FindIndex(instructions, instruction => instruction.Operand is MethodReference method
            && method.Name == "Clear" && method.DeclaringType.Name.StartsWith("List`1", StringComparison.Ordinal));
        int loadingGuard = Array.FindIndex(instructions, instruction =>
            instruction.Operand is FieldReference field && field.Name == "isLoadingScene"
            || instruction.Operand is MethodReference method && method.Name == "get_isLoadingScene");
        Require(loadData >= 0 && freePending > loadData && clearPending > freePending && loadingGuard >= 0 && loadingGuard < freePending,
            "updater bucket no longer obtains its live vector, honors scene loading, then drains swap-removals before dispatch");
    }

    private static Type CompileProduction(MethodDefinition advance)
    {
        var body = new StringBuilder();
        foreach (Instruction instruction in advance.Body.Instructions)
        {
            string operand = instruction.Operand switch {
                MethodReference method when IsFrameGetter(method) => "FrameGetter",
                MethodReference method when method.DeclaringType.Name == "BaseUpdateBucket" && method.Name == "Update" => "BucketUpdate",
                float value => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "f",
                null => "null",
                _ => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(instruction.Operand.ToString()!, true)
            };
            body.Append("body.Add(new CodeInstruction(OpCodes.").Append(instruction.OpCode.Code).Append(", ").Append(operand).AppendLine("));");
        }
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        string fixture = Fixture.Replace("REAL_DISPATCH_BODY", body.ToString(), StringComparison.Ordinal);
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("BucketDispatch_" + Guid.NewGuid(),
            new[] { "Simulation/CanonicalBucketDispatch.cs", "Simulation/CanonicalUpdaterEntryDispatch.cs", "Harmony/NativeBucketDispatchPatch.cs" }
                .Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, file))))
                .Append(CSharpSyntaxTree.ParseText(fixture)),
            trusted.Select(file => MetadataReference.CreateFromFile(file)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        Require(result.Success, "production dispatch fixture failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(bytes.ToArray()).GetType("Probe")!;
    }

    private static bool IsFrameGetter(MethodReference method)
        => method.Name == "get_Item" && method.DeclaringType is GenericInstanceType outer
            && outer.ElementType.FullName == "System.Collections.Generic.List`1"
            && outer.GenericArguments[0] is GenericInstanceType inner
            && inner.ElementType.FullName == "System.Collections.Generic.List`1"
            && inner.GenericArguments[0].Name == "BaseUpdateBucket";
    private static IEnumerable<TypeDefinition> AllTypes(TypeDefinition type) => new[] { type }.Concat(type.NestedTypes.SelectMany(AllTypes));
    private static IEnumerable<MethodReference> Calls(MethodDefinition method) => method.Body.Instructions.Where(i => i.OpCode.Code is Code.Call or Code.Callvirt).Select(i => (MethodReference)i.Operand);
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Reflection;
        using System.Reflection.Emit;
        using System.Runtime.CompilerServices;
        using HarmonyLib;
        using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
        public enum UpdateRate { RENDER_EVERY_TICK, RENDER_200ms, RENDER_1000ms, SIM_EVERY_TICK, SIM_33ms, SIM_200ms, SIM_1000ms, SIM_4000ms }
        public abstract class Singleton<T> where T:class,new() { private static T _instance; public static void Set(T value)=>_instance=value; public static T Instance=>throw new Exception("identity lookup used a lazy singleton getter"); }
        public class StateMachineUpdater {
            public abstract class BaseUpdateBucket { public string name; public int frame; public abstract int count {get;} public abstract void Update(float dt); }
            public class BucketGroup {
                public UpdateRate updateRate; public int nextUpdateIndex; public List<List<BaseUpdateBucket>> bucketFrames=new(){new()};
                public BucketGroup(UpdateRate rate){updateRate=rate;}
                public void AddBucket(BaseUpdateBucket bucket){bucket.frame=0;bucketFrames[0].Add(bucket);}
                // The game's entry-count, live-count and cursor semantics;
                // the view and pre-Update guard preserve the original loop.
                public void AdvanceOneSubTick(float dt){
                    var list=CanonicalBucketDispatch.CreateView(bucketFrames[nextUpdateIndex],this);
                    int count=list.Count;
                    for(int i=0;i<count;i++){var bucket=list[i];if(bucket.count!=0){CanonicalBucketDispatch.BeforeBucketUpdate(bucket,this);bucket.Update(dt);}}
                    nextUpdateIndex=(nextUpdateIndex+1)%bucketFrames.Count;
                }
            }
        }
        public abstract class StateMachine {
            public class Instance:IStateMachineTarget {public KMonoBehaviour master;public KMonoBehaviour GetMaster()=>master;public UnityEngine.GameObject gameObject=>master?.gameObject;}
            public class BaseState {public string name;public List<UpdateAction> updateActions=new();}
            public struct UpdateAction {public StateMachineUpdater.BaseUpdateBucket[] buckets;}
            public readonly List<BaseState> States=new();
            public string[] GetStateNames()=>States.Select(s=>s.name).ToArray();
            public BaseState GetState(string name)=>States.Single(s=>s.name==name);
        }
        public class MachineA:StateMachine{} public class MachineB:StateMachine{}
        public class StateMachineManager:Singleton<StateMachineManager>{
            private Dictionary<Type,StateMachine> stateMachines=new();
            public void Add(StateMachine machine)=>stateMachines.Add(machine.GetType(),machine);
            public void Clear(){CanonicalBucketDispatch.BeforeDefinitionRegistryClear(this);stateMachines.Clear();}
        }
        public class SimAndRenderScheduler {
            private static SimAndRenderScheduler _instance;
            private struct Entry {public StateMachineUpdater.BaseUpdateBucket[] buckets;}
            private Dictionary<string,Entry> bucketTable=new();
            public static void Set(SimAndRenderScheduler scheduler)=>_instance=scheduler;
            public void Add(string name,params StateMachineUpdater.BaseUpdateBucket[] buckets)=>bucketTable.Add(name,new Entry{buckets=buckets});
            public void Reset(){CanonicalBucketDispatch.BeforeSchedulerReset(this);_instance=null;}
        }
        public class Plain{} public class StateInstance{}
        public class Bucket<T>:StateMachineUpdater.BaseUpdateBucket {
            public sealed class Item { public int Id; public bool Active=true; public float Last; }
            public readonly List<Item> Items=new();public readonly Dictionary<int,int> Handles=new();public readonly List<int> Pending=new();
            public Action<float> OnUpdate;public Action<int,float> OnItem;public Action<List<Item>,float> Batch;public int Calls;public float LastDt;
            public Bucket(string name){this.name=name;}
            public override int count=>Items.Count;
            public void Add(int id,float discount=0f){Handles[id]=Items.Count;Items.Add(new Item{Id=id,Last=discount});}
            public void Remove(int id){Items[Handles[id]].Active=false;Pending.Add(id);}
            public override void Update(float dt){
                Calls++;LastDt=dt;
                foreach(int id in Pending){int index=Handles[id],last=Items.Count-1;Handles.Remove(id);if(index!=last){Items[index]=Items[last];Handles[Items[index].Id]=index;}Items.RemoveAt(last);}Pending.Clear();
                if(Batch!=null){Batch(Items,dt);return;}
                OnUpdate?.Invoke(dt);int count=Items.Count;
                for(int i=0;i<count;i++){var item=Items[i];if(item.Active){OnItem?.Invoke(item.Id,dt-item.Last);item.Last=0f;}}
            }
        }
        public class KMonoBehaviour:UnityEngine.Component {public static bool isLoadingScene;}
        public class KPrefabID:KMonoBehaviour {
            public const int InvalidInstanceID=-1;public int InstanceID;public bool conflicted;
        }
        public interface IStateMachineTarget {UnityEngine.GameObject gameObject {get;}}
        public sealed class ModifierDefinition {public string Name;}
        public sealed class ModifierTarget:IStateMachineTarget {
            public UnityEngine.GameObject gameObject {get;}public ModifierDefinition modifier;
            public ModifierTarget(UnityEngine.GameObject owner,string name){gameObject=owner;modifier=new ModifierDefinition{Name=name};}
        }
        public class KCompactedVectorBase {
            protected List<int> dataHandleIndices=new();protected HandleVector<int> handles=new();
        }
        public class HandleVector<T> {
            public struct Handle {public int index;public static readonly Handle InvalidHandle=new(){index=-1};}
            private readonly Stack<int> freeHandles=new();public List<T> Items {get;}=new();
            public Handle Add(T value){int index=freeHandles.Count==0?Items.Count:freeHandles.Pop();if(index==Items.Count)Items.Add(value);else Items[index]=value;return new Handle{index=index};}
            public T Release(Handle handle){T value=Items[handle.index];Items[handle.index]=default;freeHandles.Push(handle.index);return value;}
        }
        public class KCompactedVector<T>:KCompactedVectorBase {
            private readonly List<T> data=new();public int Count=>data.Count;public List<T> GetDataList()=>data;
            public HandleVector<int>.Handle Allocate(T value){data.Add(value);var handle=handles.Add(data.Count-1);dataHandleIndices.Add(handle.index);return handle;}
            public T GetData(HandleVector<int>.Handle handle)=>data[handles.Items[handle.index]];
            public void SetData(HandleVector<int>.Handle handle,T value)=>data[handles.Items[handle.index]]=value;
            public HandleVector<int>.Handle Free(HandleVector<int>.Handle handle){int removed=(int)handles.Release(handle);int last=data.Count-1;if(removed<last){int movedHandle=dataHandleIndices[last];data[removed]=data[last];dataHandleIndices[removed]=movedHandle;handles.Items[movedHandle]=removed;}dataHandleIndices.RemoveAt(last);data.RemoveAt(last);return HandleVector<int>.Handle.InvalidHandle;}
        }
        public class UpdateBucketWithUpdater<T>:StateMachineUpdater.BaseUpdateBucket {
            public struct Entry {public T data;public float lastUpdateTime;public IUpdater updater;}
            public interface IUpdater {void Update(T data,float dt);}
            public delegate void BatchUpdateDelegate(List<Entry> items,float dt);
            private readonly KCompactedVector<Entry> entries=new();private readonly List<HandleVector<int>.Handle> pendingRemovals=new();
            public BatchUpdateDelegate batch_update_delegate;public override int count=>entries.Count;
            public UpdateBucketWithUpdater(string name){this.name=name;}
            public HandleVector<int>.Handle Add(T data,float lastUpdateTime,IUpdater updater){var entry=new Entry{data=data,lastUpdateTime=lastUpdateTime,updater=updater};var handle=entries.Allocate(entry);entries.SetData(handle,entry);return handle;}
            public void Remove(HandleVector<int>.Handle handle){pendingRemovals.Add(handle);var entry=entries.GetData(handle);entry.updater=null;entries.SetData(handle,entry);}
            public Entry GetData(HandleVector<int>.Handle handle)=>entries.GetData(handle);
            public override void Update(float dt){if(KMonoBehaviour.isLoadingScene)return;List<Entry> data=entries.GetDataList();foreach(var pending in pendingRemovals)entries.Free(pending);pendingRemovals.Clear();if(batch_update_delegate!=null){batch_update_delegate(data,dt);return;}int count=data.Count;for(int i=0;i<count;i++){var entry=data[i];if(entry.updater!=null){entry.updater.Update(entry.data,dt-entry.lastUpdateTime);entry.lastUpdateTime=0f;data[i]=entry;}}}
        }
        namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation { public static class CanonicalSessionWindow {public static bool IsOpen;} }
        namespace UnityEngine {
            public class GameObject {
                private readonly List<Component> components=new();
                public T GetComponent<T>() where T:Component=>components.OfType<T>().FirstOrDefault();
                public T[] GetComponents<T>() where T:Component=>components.OfType<T>().ToArray();
                public void AddComponent(Component component){component.gameObject=this;components.Add(component);}
            }
            public class Component {
                public GameObject gameObject {get;set;}
                public T GetComponent<T>() where T:Component=>gameObject.GetComponent<T>();
            }
        }
        namespace HarmonyLib {
            public class CodeInstruction {
                public OpCode opcode;public object operand;public List<int> labels=new();public List<int> blocks=new();
                public CodeInstruction(OpCode code,object value=null){opcode=code;operand=value;}
                public bool Calls(MethodInfo method)=>(opcode==OpCodes.Call||opcode==OpCodes.Callvirt)&&Equals(operand,method);
            }
            public static class AccessTools {
                public static MethodInfo DeclaredMethod(Type type,string name,Type[] args)=>type.GetMethod(name,BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly,null,args,null);
                public static MethodInfo Method(Type type,string name)=>type.GetMethod(name,BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
                public static FieldInfo Field(Type type,string name)=>type.GetField(name,BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
                public static MethodInfo PropertyGetter(Type type,string name)=>type.GetProperty(name,BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).GetMethod;
            }
            public class HarmonyMethod {public HarmonyMethod(MethodInfo method){}}
            public class Harmony {public int Patches;public void Patch(MethodInfo method,HarmonyMethod transpiler=null,HarmonyMethod prefix=null){Patches++;}}
            public static class PatchProcessor {public static List<CodeInstruction> GetOriginalInstructions(MethodInfo method)=>Probe.Body();}
        }
        public static class Probe {
            static SimAndRenderScheduler scheduler;static StateMachineManager manager;
            static readonly MethodInfo FrameGetter=AccessTools.PropertyGetter(typeof(List<List<StateMachineUpdater.BaseUpdateBucket>>),"Item");
            static readonly MethodInfo BucketUpdate=AccessTools.DeclaredMethod(typeof(StateMachineUpdater.BaseUpdateBucket),"Update",new[]{typeof(float)});
            static void Check(bool condition,string why){if(!condition)throw new Exception(why);}
            static void Refused(Action action,string why){try{action();}catch(InvalidOperationException){return;}throw new Exception(why);}
            static void Reset(){scheduler=new();SimAndRenderScheduler.Set(scheduler);manager=new();Singleton<StateMachineManager>.Set(manager);CanonicalSessionWindow.IsOpen=true;}
            public static List<CodeInstruction> Body(){var body=new List<CodeInstruction>();REAL_DISPATCH_BODY return body;}
            static Bucket<Plain> PlainBucket(string name,int entries=1){var b=new Bucket<Plain>(name);for(int i=0;i<entries;i++)b.Add(i+1);scheduler.Add(name,b);return b;}
            static string[] Sequence(bool reverse){
                Reset();var g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);var effects=new List<string>();
                Bucket<Plain> producer=PlainBucket("WarmRegulating"),consumer=PlainBucket("CreatureSimTemperatureTransfer SIM_200ms");
                producer.OnUpdate=dt=>effects.Add("producer");consumer.OnUpdate=dt=>effects.Add("consumer");
                if(reverse){g.AddBucket(producer);g.AddBucket(consumer);}else{g.AddBucket(consumer);g.AddBucket(producer);}
                var registration=g.bucketFrames[0].ToArray();g.AdvanceOneSubTick(.2f);
                Check(g.bucketFrames[0].SequenceEqual(registration),"dispatch reordered the registration graph / manifest slots");
                Check(producer.LastDt==.2f&&consumer.LastDt==.2f&&g.nextUpdateIndex==0,"dt or cursor changed");return effects.ToArray();
            }
            static void SameNamesAndEmpty(){
                Reset();var g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);
                Bucket<StateInstance> a0=new("Rot"),a1=new("Rot"),a2=new("Rot"),b0=new("Rot"),other=new("Rot");
                var a=new MachineA();a.States.Add(new StateMachine.BaseState{name="root.fresh",updateActions=new(){
                    new StateMachine.UpdateAction{buckets=new StateMachineUpdater.BaseUpdateBucket[]{a0,a1}},new StateMachine.UpdateAction{buckets=new StateMachineUpdater.BaseUpdateBucket[]{a2}}}});
                a.States.Add(new StateMachine.BaseState{name="root.stale",updateActions=new(){new StateMachine.UpdateAction{buckets=new StateMachineUpdater.BaseUpdateBucket[]{b0}}}});
                var b=new MachineB();b.States.Add(new StateMachine.BaseState{name="root.fresh",updateActions=new(){new StateMachine.UpdateAction{buckets=new StateMachineUpdater.BaseUpdateBucket[]{other}}}});
                manager.Add(b);manager.Add(a);
                foreach(var bucket in new[]{other,b0,a2,a1,a0})g.AddBucket(bucket);
                var view=CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g);
                Check(view.SequenceEqual(new[]{a0,a1,a2,b0,other}),"state path, action, sibling or closed owner failed to distinguish empty same-name buckets");
                a0.Add(11);Check(ReferenceEquals(view,CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g)),"population changed immutable bucket identity");
            }
            static void DynamicCallbacks(){
                Reset();var g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);var calls=new List<string>();
                Bucket<Plain> producer=PlainBucket("A"),victim=PlainBucket("B"),empty=PlainBucket("C",0);Bucket<Plain> newborn=null;
                producer.OnUpdate=dt=>{calls.Add("A");if(newborn==null){victim.Remove(1);empty.Add(2);newborn=PlainBucket("0-new");newborn.OnUpdate=d=>calls.Add("new");g.AddBucket(newborn);}};
                victim.OnItem=(id,dt)=>calls.Add("B-item");empty.OnItem=(id,dt)=>calls.Add("C-item");
                g.AddBucket(empty);g.AddBucket(victim);g.AddBucket(producer);var original=g.bucketFrames[0].ToArray();
                g.AdvanceOneSubTick(.2f);
                Check(calls.SequenceEqual(new[]{"A","C-item"})&&victim.Calls==1&&newborn.Calls==0,"empty fill, removal or new bucket changed the original pass boundary");
                Check(g.bucketFrames[0].Take(3).SequenceEqual(original)&&ReferenceEquals(g.bucketFrames[0][3],newborn),"new registration was inserted into the original list");
                calls.Clear();g.AdvanceOneSubTick(.2f);Check(calls.SequenceEqual(new[]{"new","A","C-item"}),"next pass did not refresh newly registered references");
            }
            static void EntriesBatchCursor(){
                Reset();var g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);g.bucketFrames.Add(new());
                Bucket<Plain> batch=PlainBucket("ZBatch",2),individual=PlainBucket("AIndividual",0);individual.Add(73,.03f);individual.Add(54,.07f);
                var entries=individual.Items.ToArray();var mapping=individual.Handles.ToArray();var times=new List<float>();
                individual.OnItem=(id,dt)=>times.Add(dt);batch.Batch=(items,dt)=>Check(ReferenceEquals(items,batch.Items)&&dt==.2f,"batch received a copied/reordered entry list or changed dt");
                g.AddBucket(batch);g.AddBucket(individual);var registration=g.bucketFrames[0].ToArray();
                CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g);
                Check(individual.Items.SequenceEqual(entries)&&individual.Handles.SequenceEqual(mapping),"view changed compacted data or handle mapping");
                g.AdvanceOneSubTick(.2f);Check(times.SequenceEqual(new[]{.2f-.03f,.2f-.07f})&&individual.Items.All(i=>i.Last==0f),"first-entry dt discount or reset changed");
                Check(batch.Calls==1&&g.nextUpdateIndex==1&&g.bucketFrames[0].SequenceEqual(registration),"batch, cursor or manifest slots changed");
                g.AdvanceOneSubTick(.2f);Check(g.nextUpdateIndex==0&&batch.Calls==1,"empty frame advanced the wrong cursor/work count");
                individual.Remove(73);g.AdvanceOneSubTick(.2f);Check(individual.Handles[54]==0&&individual.Items[0].Id==54,"normal swap removal lost the surviving handle");
            }
            public sealed class TestComponent:UnityEngine.Component{public string Name;}
            public sealed class TestComponentPadding:UnityEngine.Component{}
            private sealed class CollectUpdater:UpdateBucketWithUpdater<TestComponent>.IUpdater {
                private readonly List<int> calls;public CollectUpdater(List<int> calls){this.calls=calls;}
                public void Update(TestComponent data,float dt)=>calls.Add(data.GetComponent<KPrefabID>().InstanceID);
            }
            private sealed class CollectComponentNames:UpdateBucketWithUpdater<TestComponent>.IUpdater {
                private readonly List<string> calls;public CollectComponentNames(List<string> calls){this.calls=calls;}
                public void Update(TestComponent data,float dt)=>calls.Add(data.Name);
            }
            private sealed class CollectModifierNames:UpdateBucketWithUpdater<ModifierTarget>.IUpdater {
                private readonly List<string> calls;public CollectModifierNames(List<string> calls){this.calls=calls;}
                public void Update(ModifierTarget data,float dt)=>calls.Add(data.modifier.Name);
            }
            static TestComponent MakeComponent(int id,int padding=0){var gameObject=new UnityEngine.GameObject();gameObject.AddComponent(new KPrefabID{InstanceID=id});for(int i=0;i<padding;i++)gameObject.AddComponent(new TestComponentPadding());var component=new TestComponent();gameObject.AddComponent(component);return component;}
            static void UpdaterEntryOrderAndHandles(){
                Reset();var g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);var calls=new List<int>();
                var bucket=new UpdateBucketWithUpdater<TestComponent>("StableUpdaterEntries");scheduler.Add("StableUpdaterEntries",bucket);g.AddBucket(bucket);
                var updater=new CollectUpdater(calls);TestComponent thirty=MakeComponent(30),ten=MakeComponent(10),twenty=MakeComponent(20);
                var h30=bucket.Add(thirty,.03f,updater);var h10=bucket.Add(ten,.01f,updater);var h20=bucket.Add(twenty,.02f,updater);
                CanonicalUpdaterEntryDispatch.BeginExecutionTrace();
                g.AdvanceOneSubTick(.2f);
                bool traceTruncated;string[] trace=CanonicalUpdaterEntryDispatch.FinishExecutionTrace(out traceTruncated);
                Check(calls.SequenceEqual(new[]{10,20,30}),"updater entry execution still follows compacted-vector registration order");
                Check(!traceTruncated&&trace.Length==1&&trace[0].Contains("StableUpdaterEntries")
                    &&trace[0].Contains("count=3|entries="),"execution-order trace did not record the stabilized live entry dispatch");
                string entryFingerprint=trace[0].Substring(trace[0].LastIndexOf("|entries=",StringComparison.Ordinal)+9);
                Reset();g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);bucket=new UpdateBucketWithUpdater<TestComponent>("StableUpdaterEntries");scheduler.Add("StableUpdaterEntries",bucket);g.AddBucket(bucket);
                bucket.Add(MakeComponent(30,3),0f,updater);bucket.Add(MakeComponent(10,1),0f,updater);bucket.Add(MakeComponent(20,2),0f,updater);
                CanonicalUpdaterEntryDispatch.BeginExecutionTrace();g.AdvanceOneSubTick(.2f);trace=CanonicalUpdaterEntryDispatch.FinishExecutionTrace(out traceTruncated);
                Check(!traceTruncated&&trace.Length==1&&trace[0].Substring(trace[0].LastIndexOf("|entries=",StringComparison.Ordinal)+9)==entryFingerprint,
                    "non-ordering component metadata contaminated the execution-order fingerprint");

                Reset();g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);bucket=new UpdateBucketWithUpdater<TestComponent>("StableUpdaterEntries");scheduler.Add("StableUpdaterEntries",bucket);g.AddBucket(bucket);
                updater=new CollectUpdater(calls);calls.Clear();thirty=MakeComponent(30);ten=MakeComponent(10);twenty=MakeComponent(20);
                h30=bucket.Add(thirty,.03f,updater);h10=bucket.Add(ten,.01f,updater);h20=bucket.Add(twenty,.02f,updater);
                CanonicalUpdaterEntryDispatch.BeginExecutionTrace();g.AdvanceOneSubTick(.2f);trace=CanonicalUpdaterEntryDispatch.FinishExecutionTrace(out traceTruncated);
                Check(bucket.GetData(h30).data==thirty&&bucket.GetData(h10).data==ten&&bucket.GetData(h20).data==twenty,"canonical entry reorder broke live handles");
                calls.Clear();bucket.Remove(h20);g.AdvanceOneSubTick(.2f);
                Check(calls.SequenceEqual(new[]{10,30})&&bucket.count==2,"pending swap-removal changed the remaining stable order");
                Check(bucket.GetData(h30).data==thirty&&bucket.GetData(h10).data==ten,"swap-removal broke surviving handles after canonical reorder");
                TestComponent forty=MakeComponent(40);var h40=bucket.Add(forty,0f,updater);calls.Clear();g.AdvanceOneSubTick(.2f);
                Check(calls.SequenceEqual(new[]{10,30,40})&&bucket.GetData(h40).data==forty,"new entries or reused handles escaped canonical ordering");

                Reset();g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);bucket=new UpdateBucketWithUpdater<TestComponent>("StableBatchEntries");scheduler.Add("StableBatchEntries",bucket);g.AddBucket(bucket);
                bucket.Add(MakeComponent(30),0f,updater);bucket.Add(MakeComponent(10),0f,updater);bucket.Add(MakeComponent(20),0f,updater);
                var batchOrder=new List<int>();bucket.batch_update_delegate=(entries,dt)=>batchOrder.AddRange(entries.Select(entry=>entry.data.GetComponent<KPrefabID>().InstanceID));
                g.AdvanceOneSubTick(.2f);Check(batchOrder.SequenceEqual(new[]{10,20,30}),"batch updater did not receive the canonical entry order");

                Reset();g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);var namedComponents=new List<string>();
                var componentBucket=new UpdateBucketWithUpdater<TestComponent>("DuplicateComponents");scheduler.Add("DuplicateComponents",componentBucket);g.AddBucket(componentBucket);
                var sharedOwner=new UnityEngine.GameObject();sharedOwner.AddComponent(new KPrefabID{InstanceID=88});
                var firstComponent=new TestComponent{Name="first"};var secondComponent=new TestComponent{Name="second"};
                sharedOwner.AddComponent(firstComponent);sharedOwner.AddComponent(secondComponent);
                var componentUpdater=new CollectComponentNames(namedComponents);componentBucket.Add(secondComponent,0f,componentUpdater);componentBucket.Add(firstComponent,0f,componentUpdater);
                g.AdvanceOneSubTick(.2f);Check(namedComponents.SequenceEqual(new[]{"first","second"}),"same-owner components lacked a stable component discriminator");

                Reset();g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);var namedModifiers=new List<string>();
                var modifierBucket=new UpdateBucketWithUpdater<ModifierTarget>("DuplicateModifiers");scheduler.Add("DuplicateModifiers",modifierBucket);g.AddBucket(modifierBucket);
                var modifierOwner=new UnityEngine.GameObject();modifierOwner.AddComponent(new KPrefabID{InstanceID=89});
                var modifierUpdater=new CollectModifierNames(namedModifiers);modifierBucket.Add(new ModifierTarget(modifierOwner,"b"),0f,modifierUpdater);modifierBucket.Add(new ModifierTarget(modifierOwner,"a"),0f,modifierUpdater);
                g.AdvanceOneSubTick(.2f);Check(namedModifiers.SequenceEqual(new[]{"a","b"}),"same-owner state-machine targets lacked their stable modifier discriminator");

                Reset();g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);bucket=new UpdateBucketWithUpdater<TestComponent>("DuplicateUpdaterIdentity");scheduler.Add("DuplicateUpdaterIdentity",bucket);g.AddBucket(bucket);
                TestComponent duplicate=MakeComponent(77);bucket.Add(duplicate,0f,updater);bucket.Add(duplicate,0f,updater);
                Refused(()=>g.AdvanceOneSubTick(.2f),"duplicate live updater identity was silently dispatched in local order");
            }
            static void ScopeAndFailures(){
                Reset();var unknown=new Bucket<Plain>("unknown");unknown.Add(1);var list=new List<StateMachineUpdater.BaseUpdateBucket>{unknown};
                foreach(var rate in new[]{UpdateRate.RENDER_EVERY_TICK,UpdateRate.RENDER_200ms,UpdateRate.RENDER_1000ms})
                    Check(ReferenceEquals(list,CanonicalBucketDispatch.CreateView(list,new StateMachineUpdater.BucketGroup(rate))),"render dispatch changed");
                var group=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_33ms);CanonicalSessionWindow.IsOpen=false;
                Check(ReferenceEquals(list,CanonicalBucketDispatch.CreateView(list,group)),"single-player dispatch changed");CanonicalSessionWindow.IsOpen=true;
                Refused(()=>CanonicalBucketDispatch.CreateView(list,group),"unknown factory bucket got a local fallback order");
                var valid=PlainBucket("valid");list=new(){valid,valid};Refused(()=>CanonicalBucketDispatch.CreateView(list,group),"duplicate identity accepted");
                var conflicting=new Bucket<Plain>("conflict");scheduler.Add("conflict",conflicting,conflicting);
                Refused(()=>CanonicalBucketDispatch.CreateView(new(){conflicting},group),"conflicting sibling origins accepted");
                Reset();foreach(var rate in new[]{UpdateRate.SIM_EVERY_TICK,UpdateRate.SIM_33ms,UpdateRate.SIM_200ms,UpdateRate.SIM_1000ms,UpdateRate.SIM_4000ms}){
                    var g=new StateMachineUpdater.BucketGroup(rate);Bucket<Plain> second=PlainBucket(rate+"Z"),first=PlainBucket(rate+"A");g.AddBucket(second);g.AddBucket(first);
                    Check(CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g).SequenceEqual(new[]{first,second}),"one simulation rate bypassed stable dispatch");}
            }
            static Bucket<StateInstance> StateBucket(string name,int entries=0){
                var bucket=new Bucket<StateInstance>(name);for(int i=0;i<entries;i++)bucket.Add(i+1);
                var definition=new MachineA();definition.States.Add(new StateMachine.BaseState{name="root.idle",updateActions=new(){new StateMachine.UpdateAction{buckets=new StateMachineUpdater.BaseUpdateBucket[]{bucket}}}});manager.Add(definition);return bucket;
            }
            static void IndependentRegistryRetirement(){
                Reset();var g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_33ms);var old=StateBucket("SharedStateAction");g.AddBucket(old);
                var cached=CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g);manager.Clear();
                var retiredView=CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g);
                Check(!ReferenceEquals(cached,retiredView)&&ReferenceEquals(retiredView[0],old),"retirement did not invalidate a cached view or lost its empty reference");
                var older=StateBucket("SharedStateAction");g.AddBucket(older);manager.Clear();
                var next=StateBucket("SharedStateAction",1);g.AddBucket(next);
                var view=CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g);
                Check(view.Count==3&&ReferenceEquals(view[0],next)&&view.Contains(old)&&view.Contains(older),"current/retired grouping lost a reference or used retired local order");
                g.AdvanceOneSubTick(.2f);Check(next.Calls==1&&old.Calls==0&&older.Calls==0,"empty retired buckets executed");
                // Two current references with the same complete key remain invalid.
                Reset();g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_33ms);next=StateBucket("CurrentDuplicate");g.AddBucket(next);
                CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g);manager=new();Singleton<StateMachineManager>.Set(manager);
                var secondCurrent=StateBucket("CurrentDuplicate");g.AddBucket(secondCurrent);
                Refused(()=>CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g),"two distinct current references with the same key were accepted");
                // A live old SMI at entry is an explicit lifecycle error.
                Reset();g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_33ms);old=StateBucket("LiveRetired",1);g.AddBucket(old);manager.Clear();
                string detail="";try{g.AdvanceOneSubTick(.2f);}catch(InvalidOperationException e){detail=e.Message;}
                Check(detail.Contains("Retired simulation bucket")&&detail.Contains("lifecycle=retired")&&detail.Contains("count=1")&&old.Calls==0,"live retired update was executed or its diagnostic disappeared");
                // An earlier callback fills a retired bucket only after the view
                // was built. The live guard must reject before its real Update.
                Reset();g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_33ms);old=StateBucket("Z-retired");g.AddBucket(old);manager.Clear();
                var first=PlainBucket("A-callback");g.AddBucket(first);first.OnUpdate=_=>old.Add(7);
                Refused(()=>g.AdvanceOneSubTick(.2f),"same-pass retired activation was silently swallowed");
                Check(first.Calls==1&&old.count==1&&old.Calls==0,"same-pass retired activation was changed or executed");
                // The same fill into a current empty bucket keeps vanilla behavior.
                Reset();g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_33ms);next=StateBucket("Z-current");g.AddBucket(next);
                first=PlainBucket("A-callback");g.AddBucket(first);first.OnUpdate=_=>next.Add(8);g.AdvanceOneSubTick(.2f);
                Check(next.Calls==1&&next.count==1,"same-pass current activation was suppressed");
                // Scope is checked at the guard as well as the view, so cached
                // retirement cannot change single-player or render execution.
                manager.Clear();CanonicalSessionWindow.IsOpen=false;CanonicalBucketDispatch.BeforeBucketUpdate(next,g);
                CanonicalSessionWindow.IsOpen=true;g.updateRate=UpdateRate.RENDER_EVERY_TICK;CanonicalBucketDispatch.BeforeBucketUpdate(next,g);
                Reset();g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);var ordinary=PlainBucket("OrdinaryRetired",0);g.AddBucket(ordinary);
                cached=CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g);scheduler.Reset();retiredView=CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g);
                Check(!ReferenceEquals(cached,retiredView)&&ReferenceEquals(retiredView[0],ordinary),"scheduler retirement did not invalidate cached empty origin");
                scheduler=new();SimAndRenderScheduler.Set(scheduler);var ordinaryNew=PlainBucket("OrdinaryRetired");g.AddBucket(ordinaryNew);g.AdvanceOneSubTick(.2f);
                Check(ordinaryNew.Calls==1&&ordinary.Calls==0,"ordinary source replacement did not retain the inactive old reference");
                ordinary.Add(2);Refused(()=>g.AdvanceOneSubTick(.2f),"retired ordinary bucket executed");
            }
            static void RetirementCaptureFailures(){
                // The source is complete when its view is cached. A later
                // callback exposes a malformed definition halfway through Clear;
                // an already-known bucket after it must not remain executable.
                Reset();var g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_33ms);
                var before=new Bucket<StateInstance>("M-before");var after=new Bucket<StateInstance>("Z-after");after.Add(2);
                var definition=new MachineA();
                definition.States.Add(new StateMachine.BaseState{name="root.before",updateActions=new(){new StateMachine.UpdateAction{buckets=new StateMachineUpdater.BaseUpdateBucket[]{before}}}});
                definition.States.Add(new StateMachine.BaseState{name="root.after",updateActions=new(){new StateMachine.UpdateAction{buckets=new StateMachineUpdater.BaseUpdateBucket[]{after}}}});manager.Add(definition);
                g.AddBucket(before);g.AddBucket(after);var callback=PlainBucket("A-clear");g.AddBucket(callback);
                CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g);
                callback.OnUpdate=_=>{
                    definition.States.Insert(1,new StateMachine.BaseState{name="",updateActions=new(){new StateMachine.UpdateAction{buckets=new StateMachineUpdater.BaseUpdateBucket[]{new Bucket<StateInstance>("Malformed")}}}});
                    manager.Clear();manager.Add(new MachineA());
                };
                string detail="";try{g.AdvanceOneSubTick(.2f);}catch(InvalidOperationException e){detail=e.Message;}
                Check(detail.Contains("retirement-capture")&&detail.Contains("StateMachineManager.Clear")&&callback.Calls==1&&after.Calls==0,
                    "partial retirement failure let an already-cached current origin execute or cancelled vanilla Clear");
                Refused(()=>CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g),"cached frame ignored retirement observation failure");
                scheduler.Add("broken",null);scheduler.Reset();
                CanonicalSessionWindow.IsOpen=false;
                Check(ReferenceEquals(g.bucketFrames[0],CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g)),"retirement observer changed single-player dispatch");
                CanonicalBucketDispatch.BeforeBucketUpdate(after,g);
                CanonicalSessionWindow.IsOpen=true;g.updateRate=UpdateRate.RENDER_EVERY_TICK;
                Check(ReferenceEquals(g.bucketFrames[0],CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g)),"retirement observer changed render dispatch");
                CanonicalBucketDispatch.BeforeBucketUpdate(after,g);
            }
            [MethodImpl(MethodImplOptions.NoInlining)] static WeakReference RetiredGroup(){Reset();var g=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);g.AddBucket(PlainBucket("retired"));CanonicalBucketDispatch.CreateView(g.bucketFrames[0],g);return new WeakReference(g);}
            public static void Run(){
                var harmony=new HarmonyLib.Harmony();NativeBucketDispatchPatch.Install(harmony);Check(harmony.Patches==3,"wrong install count");
                var body=Body();int index=body.FindIndex(i=>i.Calls(FrameGetter));body[index].labels.Add(3);body[index].blocks.Add(7);
                int bucketLoad=body.FindIndex(i=>i.Calls(BucketUpdate))-2;body[bucketLoad].labels.Add(9);
                var rewritten=NativeBucketDispatchPatch.Transpiler(body).ToArray();var target=AccessTools.Method(typeof(CanonicalBucketDispatch),"CreateView");
                var guard=AccessTools.Method(typeof(CanonicalBucketDispatch),"BeforeBucketUpdate");
                Check(rewritten.Length==body.Count+5&&rewritten[index+1].opcode==OpCodes.Ldarg_0&&rewritten[index+2].Calls(target),"real frame getter replacement changed shape");
                int guardedLoad=bucketLoad+2;
                Check(rewritten[guardedLoad+1].opcode==OpCodes.Dup&&rewritten[guardedLoad+2].opcode==OpCodes.Ldarg_0&&rewritten[guardedLoad+3].Calls(guard)
                    &&rewritten[guardedLoad+4].opcode==OpCodes.Ldarg_1&&rewritten[guardedLoad+5].Calls(BucketUpdate),"live guard did not preserve the original receiver/dt/virtual Update");
                for(int i=0;i<body.Count;i++)Check(ReferenceEquals(body[i],rewritten[i+(i>index?2:0)+(i>bucketLoad?3:0)]),"original loop/count/cursor instruction changed");
                Check(rewritten[index].labels.SequenceEqual(new[]{3})&&rewritten[index].blocks.SequenceEqual(new[]{7})&&rewritten[guardedLoad].labels.SequenceEqual(new[]{9}),"original instruction metadata changed");
                var invalid=Body();invalid.RemoveAt(index);Refused(()=>NativeBucketDispatchPatch.Transpiler(invalid).ToArray(),"missing frame getter accepted");
                invalid=Body();invalid[invalid.FindIndex(i=>i.Calls(BucketUpdate))-1].labels.Add(10);Refused(()=>NativeBucketDispatchPatch.Transpiler(invalid).ToArray(),"branch bypassing pre-Update guard was accepted");
                Check(Sequence(false).SequenceEqual(Sequence(true)),"factory creation order still changes inter-bucket dispatch");
                SameNamesAndEmpty();DynamicCallbacks();EntriesBatchCursor();UpdaterEntryOrderAndHandles();ScopeAndFailures();IndependentRegistryRetirement();
                var weak=RetiredGroup();Reset();for(int i=0;i<3&&weak.IsAlive;i++){GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();}Check(!weak.IsAlive,"view cache holds a retired world group alive");
                var fresh=new StateMachineUpdater.BucketGroup(UpdateRate.SIM_200ms);var b=PlainBucket("retired");fresh.AddBucket(b);Check(ReferenceEquals(CanonicalBucketDispatch.CreateView(fresh.bucketFrames[0],fresh)[0],b),"new world inherited an old bucket reference");
                RetirementCaptureFailures();
            }
        }
        """;
}
