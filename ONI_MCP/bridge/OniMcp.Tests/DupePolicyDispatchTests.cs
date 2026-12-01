using System.Reflection;
using Newtonsoft.Json.Linq;
using OniAgentMcp;
using UnityEngine;
using Api = ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeDuplicantPolicyApi;

internal static class DupePolicyDispatchTests
{
    public static (string Name, Action Run)[] Cases => new[] {
        ("MCP schedule queues canonical edits without local writes, then reads confirmed values", (Action)Schedule),
        ("MCP canonical policy transport rejects unavailable/version/error instead of local fallback", (Action)Errors),
        ("MCP consumable writes pass the canonical boundary and preserve singleplayer", (Action)Consumable)
    };
    static void Check(bool v,string m){if(!v)throw new Exception(m);}
    static void Schedule(){
        var manager=ScheduleManager.Instance=new ScheduleManager();var schedule=new Schedule();manager.schedules.Add(schedule);
        var list=DupeOperations.ScheduleForTest(new JObject());string reference=list["schedules"][0]["scheduleRef"].Value<string>();
        var api=typeof(ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeDuplicantPolicyApi);
        ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeDuplicantPolicyApi.Multiplayer=true;
        var result=DupeOperations.ScheduleForTest(new JObject{{"action","setBlock"},{"scheduleRef",reference},{"blockIndex",17},{"groupId","Recreation"}});
        Check(schedule.GetBlock(17).GroupId=="Worktime"&&schedule.Writes==0,"MCP wrote local block before canonical apply");
        Check(result["requestSatisfied"].Value<bool>()==false&&result["dispatchStatus"].Value<string>()=="canonical_boundary_dispatched","pending result claimed execution");
        var command=ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeDuplicantPolicyApi.Pending;
        var client=new Schedule();command(schedule);command(client);Check(schedule.GetBlock(17).GroupId==client.GetBlock(17).GroupId&&client.GetBlock(17).GroupId=="Recreation","two replay targets did not receive same requested block");
        result=DupeOperations.ScheduleForTest(new JObject{{"action","inspect"},{"scheduleRef",reference}});Check(result["blocks"][17]["groupId"].Value<string>()=="Recreation","confirmed inspect stale");
        DupeOperations.ScheduleForTest(new JObject{{"action","alarm"},{"scheduleRef",reference},{"enabled",false}});Check(schedule.alarmActivated,"pending alarm mutated locally");
        ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeDuplicantPolicyApi.Pending(schedule);Check(!schedule.alarmActivated,"exact alarm state was lost");
        ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeDuplicantPolicyApi.Multiplayer=false;
        result=DupeOperations.ScheduleForTest(new JObject{{"action","setBlock"},{"scheduleRef",reference},{"blockIndex",18},{"groupId","Recreation"}});
        Check(result["requestSatisfied"].Value<bool>()&&schedule.GetBlock(18).GroupId=="Recreation","singleplayer behavior changed");
    }
    static void Consumable(){
        var consumer=new ConsumableConsumer();var target=new GameObject().Add(consumer);
        var args=new JObject{{"action","set"},{"consumableId","MushBar"},{"permitted",false}};
        ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeDuplicantPolicyApi.Multiplayer=true;
        var result=DupeOperations.ConsumablesForTest(target,args);
        Check(consumer.Writes==0&&consumer.Permitted&&!result["requestSatisfied"].Value<bool>(),"consumable mutated before canonical execution");
        ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeDuplicantPolicyApi.PendingFood(consumer);
        var client=new ConsumableConsumer();ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeDuplicantPolicyApi.PendingFood(client);
        Check(!consumer.Permitted&&consumer.Permitted==client.Permitted,"two targets did not replay requested consumable permission");
        ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeDuplicantPolicyApi.Multiplayer=false;args["permitted"]=true;
        result=DupeOperations.ConsumablesForTest(target,args);Check(consumer.Permitted&&result["requestSatisfied"].Value<bool>(),"singleplayer permission setter changed");
    }
    static void Errors()
    {
        var reset = Api.Reset();
        reset();
        var schedule = new global::Schedule();
        bool Dispatch(IEnumerable<Assembly> assemblies = null) =>
            NativePolicyApi.DispatchSchedule("setBlock", schedule, 17, "Recreation", assemblies: assemblies);
        Check(!Dispatch(Array.Empty<Assembly>()), "missing mod blocked singleplayer");
        var legacy = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("ONI_Together"), System.Reflection.Emit.AssemblyBuilderAccess.Run);
        Reject(() => Dispatch(new[] { legacy }), "unsupported_multiplayer_api",
            "The loaded multiplayer mod lacks the canonical duplicant policy API. Use its normal management UI or install a compatible build.");
        Reject(() => Dispatch(new[] { typeof(Api).Assembly, typeof(Api).Assembly }), "unsupported_multiplayer_api",
            "Multiple duplicant policy APIs are loaded.");
        Api.Version = 2;
        Reject(() => Dispatch(), "unsupported_multiplayer_api", "Duplicant policy API version 1 is required.");
        Api.Version = 1;
        Api.Fail = true;
        Reject(() => Dispatch(), "canonical_policy_rejected", "The canonical duplicant policy request was rejected: terminal world");
        Check(schedule.Writes == 0, "API failure mutated local state");
        reset();
    }

    static void Reject(Action action, string code, string message)
    {
        try { action(); }
        catch (BridgeException e) when (e.Code == code && e.Message == message) { return; }
        throw new Exception("expected " + code + ": " + message);
    }
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
    public static class NativeDuplicantPolicyApi {
        public static int Version=1;public static int ApiVersion=>Version;public static bool Multiplayer=true,Fail;
        public static Action<global::Schedule> Pending;public static Action<ConsumableConsumer> PendingFood;
        public static Action Reset()=>()=>{Version=1;Multiplayer=true;Fail=false;Pending=null;};
        public static bool DispatchSchedule(string action,global::Schedule schedule,int index,string value,bool flag,GameObject minion){
            if(Fail)throw new InvalidOperationException("terminal world");if(!Multiplayer)return false;
            if(action=="setBlock")Pending=s=>s.SetBlockGroup(index,Db.Get().ScheduleGroups.Get(value));
            else if(action=="alarm")Pending=s=>s.alarmActivated=flag;
            else throw new InvalidOperationException("unsupported fixture action");return true;
        }
        public static bool DispatchConsumable(GameObject minion,string id,bool permitted){if(Fail)throw new InvalidOperationException("terminal");if(!Multiplayer)return false;PendingFood=c=>c.SetPermitted(id,permitted);return true;}
    }
}
public class ScheduleGroup {public string Id,Name,description;public ScheduleGroup(string id){Id=Name=id;}}
public class ScheduleBlock {public string GroupId;public ScheduleBlock(string id){GroupId=id;}}
public class Schedule {
    public string name="Default";public bool alarmActivated=true;public int ProgressTimetableIdx;public int Writes;
    readonly List<ScheduleBlock> blocks=Enumerable.Range(0,24).Select(_=>new ScheduleBlock("Worktime")).ToList();
    public List<ScheduleBlock> GetBlocks()=>blocks;public ScheduleBlock GetBlock(int i)=>blocks[i];public int GetCurrentBlockIdx()=>17;public List<Schedulable> GetAssigned()=>new();
    public void SetBlockGroup(int i,ScheduleGroup group){Writes++;blocks[i]=new ScheduleBlock(group.Id);}
    public void Assign(Schedulable s){}public void Unassign(Schedulable s){}public void RotateBlocks(bool d,int row){}public bool ShiftTimetable(bool d,int row)=>true;
}
public class Schedulable : UnityEngine.Object {public GameObject gameObject=new();}
public class ScheduleManager {public static ScheduleManager Instance;public List<Schedule>schedules=new();public List<Schedule>GetSchedules()=>schedules;public Schedule GetSchedule(Schedulable s)=>schedules[0];public Schedule AddSchedule(List<ScheduleGroup>groups,string name,bool alarm){var s=new Schedule{name=name??"Default",alarmActivated=alarm};schedules.Add(s);return s;}public Schedule DuplicateSchedule(Schedule s)=>AddSchedule(null,s.name,s.alarmActivated);public void DeleteSchedule(Schedule s)=>schedules.Remove(s);}
public class Db {static Db db=new();public static Db Get()=>db;public Groups ScheduleGroups=new();public class Groups {public List<ScheduleGroup>allGroups=new(){new("Worktime"),new("Recreation")};public ScheduleGroup Get(string id)=>allGroups.FirstOrDefault(g=>g.Id==id);}}
namespace OniAgentMcp {public static partial class DupeOperations {
    public static JObject ScheduleForTest(JObject args)=>ScheduleOperation(args);
    public static JObject ConsumablesForTest(GameObject target,JObject args)=>Consumables(target,args);
    private static GameObject ResolveDupe(JObject args)=>new();
    private static string RequireText(JObject a,string n,int max=256)=>a[n].Value<string>();
    private static bool ReadBool(JObject a,string n,bool fallback=false)=>a[n]?.Value<bool>()??fallback;
    private static int ReadInt(JObject a,string n,int fallback,int min,int max)=>a[n]?.Value<int>()??fallback;
}}

public interface IConsumableUIItem {string ConsumableId{get;}string ConsumableName{get;}int MajorOrder{get;}int MinorOrder{get;}bool Display{get;}bool RevealTest();}
public class TestFood:UnityEngine.Object,IConsumableUIItem {public string ConsumableId=>"MushBar";public string ConsumableName=>"Mush Bar";public int MajorOrder=>0;public int MinorOrder=>0;public bool Display=>true;public bool RevealTest()=>true;}
public class ConsumableConsumer:UnityEngine.Object {public object forbiddenTagSet=new(),dietaryRestrictionTagSet=new();public bool Permitted=true;public int Writes;public bool IsDietRestricted(string id)=>false;public bool IsPermitted(string id)=>Permitted;public void SetPermitted(string id,bool value){Writes++;Permitted=value;}}
public class ConsumerManager {public static ConsumerManager instance=new();public const string OXYGEN_TANK_ID="Oxygen";}
public static class EdiblesManager {public static IEnumerable<IConsumableUIItem> GetAllFoodTypes()=>new[]{new TestFood()};}
public static class Assets {public static IEnumerable<GameObject> GetPrefabsWithTag(Tag tag)=>Array.Empty<GameObject>();}
public class MedicinalPillWorkable:TestFood{}public class Electrobank:TestFood{}
public class SymbolicConsumableItem:TestFood {public SymbolicConsumableItem(string id,string name,int a,int b,bool c,string sprite,Func<bool> revealed){}}
public static class Game {public static bool IsDlcActiveForCurrentSave(string id)=>false;}
public static class GameTags {public static Tag Medicine=new("Medicine"),ChargedPortableBattery=new("Battery"),DeprecatedContent=new("Deprecated");public static Tag[] BionicIncompatibleBatteries=Array.Empty<Tag>();public static class Minions {public static class Models {public static Tag Bionic=new("Bionic");}}}
public static class Components {public static IEnumerable<GameObject> LiveMinionIdentities=>Array.Empty<GameObject>();}
public static class FakeTags {public static bool HasTag(this GameObject obj,Tag tag)=>false;}
namespace STRINGS {public static class MISC {public static class TAGS {public const string OXYGENCANISTER="Oxygen";}}}
