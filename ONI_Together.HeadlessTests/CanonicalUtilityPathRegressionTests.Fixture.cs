namespace ONI_Together.HeadlessTests;

internal static partial class CanonicalUtilityPathRegressionTests
{
    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using UnityEngine;
        using ONI_Together.Multiplayer.Common.Protocol;
        using ONI_Together.Multiplayer.Common.Syncing;
        using ONI_Together.Multiplayer.GameBridge.Build;
        using ONI_Together.Multiplayer.GameBridge.Entity;
        using ONI_Together.Multiplayer.GameBridge.Native;
        using ONI_Together.Multiplayer.GameBridge.Simulation;
        namespace UnityEngine {
            public struct Vector3 { public float x,y,z; public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;} }
            public class Transform { public Vector3 Position; public Vector3 GetPosition()=>Position; }
            public class GameObject {
                public int Hash; public bool Destroyed; public Transform transform = new Transform();
                public List<object> Components = new List<object>();
                public GameObject(int hash){Hash=hash;}
                public T GetComponent<T>() where T:class=>Components.OfType<T>().FirstOrDefault();
                public Tag PrefabID()=>new Tag(Hash); public bool IsNullOrDestroyed()=>Destroyed;
            }
        }
        public struct Tag {
            public string Name; int hash;
            public Tag(string name){Name=name;hash=name.GetHashCode();} public Tag(int hash){Name="prefab";this.hash=hash;}
            public override int GetHashCode()=>hash;
        }
        public enum Orientation { Neutral, R90, R180, R270, FlipH, FlipV }
        public enum PermittedRotations { Unrotatable, R360, R90, FlipH, FlipV }
        public enum BuildLocationRule { Anywhere, NotInTiles }
        public enum ObjectLayer { Building=0, Wire=3, Replacement=4, NumLayers=40 }
        [Flags] public enum UtilityConnections { Left=1, Right=2, Up=4, Down=8 }
        public static class UtilityConnectionsExtensions {
            public static UtilityConnections DirectionFromToCell(int from,int to) =>
                to==from-1?UtilityConnections.Left:to==from+1?UtilityConnections.Right:
                to==from+Grid.WidthInCells?UtilityConnections.Up:to==from-Grid.WidthInCells?UtilityConnections.Down:0;
            public static UtilityConnections InverseDirection(this UtilityConnections value) =>
                value==UtilityConnections.Left?UtilityConnections.Right:value==UtilityConnections.Right?UtilityConnections.Left:
                value==UtilityConnections.Up?UtilityConnections.Down:UtilityConnections.Up;
        }
        public interface IUtilityNetworkMgr { bool CanAddConnection(UtilityConnections direction,int cell,bool physical,out string reason); }
        public class Network : IUtilityNetworkMgr {
            public bool Allow=true;
            public bool CanAddConnection(UtilityConnections direction,int cell,bool physical,out string reason){reason="fixture";return Allow;}
        }
        public class KAnimGraphTileVisualizer {
            public enum ConnectionSource { Electrical, Gas }
            public ConnectionSource connectionSource; public IUtilityNetworkMgr ConnectionManager = new Network();
            public UtilityConnections Connections; public int Updates;
            public void UpdateConnections(UtilityConnections value){Connections=value;Updates++;}
        }
        public class Building { public BuildingDef Def; public Building(BuildingDef def){Def=def;} }
        public class BuildingComplete:Building { public BuildingComplete(BuildingDef def):base(def){} }
        public class BuildingPreview:Building { public BuildingPreview(BuildingDef def):base(def){} }
        public class PrimaryElement { public Element Element=new Element(); }
        public class Element { public Tag tag=new Tag("SandStone"); }
        public class PriorityScreen { public enum PriorityClass { basic=0,high=1,topPriority=2 } }
        public struct PrioritySetting {
            public PriorityScreen.PriorityClass priority_class; public int priority_value;
            public PrioritySetting(PriorityScreen.PriorityClass kind,int value){priority_class=kind;priority_value=value;}
        }
        public class Prioritizable {
            public PrioritySetting Priority=new PrioritySetting(PriorityScreen.PriorityClass.basic,5);
            public void SetMasterPriority(PrioritySetting value){Priority=value;}
        }
        public static class Grid {
            public const int WidthInCells=12; public static int[] WorldIdx=new int[144];
            public static float[] Temperature=Enumerable.Repeat(295f,144).ToArray();
            public static bool[] HasDoor=new bool[144]; public static GameObject[,] Objects=new GameObject[144,40];
            public enum SceneLayer { Building }
            public static bool IsValidCell(int cell)=>cell>=0&&cell<144;
            public static Vector3 CellToPosCBC(int cell,SceneLayer layer)=>new Vector3(cell%12,cell/12,0);
            public static int PosToCell(Vector3 pos)=>(int)pos.y*12+(int)pos.x;
        }
        public static class TileVisualizer { public static void RefreshCell(int cell,ObjectLayer tile,ObjectLayer replacement){} }
        public static class Assets { public static Dictionary<string,BuildingDef> Definitions=new Dictionary<string,BuildingDef>();
            public static BuildingDef GetBuildingDef(string id)=>Definitions.TryGetValue(id,out var value)?value:null; }
        public class BuildingDef {
            public string PrefabID; public bool isUtility=true; public PermittedRotations PermittedRotations;
            public BuildLocationRule BuildLocationRule=BuildLocationRule.NotInTiles;
            public ObjectLayer ObjectLayer=ObjectLayer.Wire,TileLayer=ObjectLayer.Wire,ReplacementLayer=ObjectLayer.Replacement;
            public GameObject BuildingComplete,BuildingUnderConstruction; public int Created;
            public BuildingDef(string id,int baseHash=100){PrefabID=id; BuildingComplete=Object(baseHash,true,-1);
                BuildingUnderConstruction=Object(baseHash+1,false,-1);}
            public GameObject Object(int hash,bool complete,int cell,bool preview=false){
                var go=new GameObject(hash); go.Components.Add(preview?(Building)new BuildingPreview(this):
                    complete?(Building)new BuildingComplete(this):new Building(this));
                go.Components.Add(new KAnimGraphTileVisualizer()); go.Components.Add(new PrimaryElement());
                go.Components.Add(new Prioritizable()); if(cell>=0)go.transform.Position=Grid.CellToPosCBC(cell,Grid.SceneLayer.Building);
                return go;
            }
            public bool IsValidPlaceLocation(GameObject src,int cell,Orientation orientation,bool replace,out string reason,bool restrict){
                reason="occupied";return Grid.Objects[cell,(int)TileLayer]==null
                    ||Grid.Objects[cell,(int)TileLayer].GetComponent<BuildingPreview>()!=null;}
            public GameObject TryPlace(GameObject src,Vector3 pos,Orientation orientation,IList<Tag> elements,string facade,bool restrict,int layer){
                int cell=Grid.PosToCell(pos);if(!IsValidPlaceLocation(src,cell,orientation,false,out _,restrict))return null;
                var result=Object(BuildingUnderConstruction.Hash,false,cell);result.GetComponent<PrimaryElement>().Element.tag=elements[0];
                Grid.Objects[cell,(int)TileLayer]=result;Created++;return result;}
            public GameObject Build(int cell,Orientation orientation,object storage,IList<Tag> elements,float temperature,string facade,bool sound,float time)
                =>Object(BuildingComplete.Hash,true,cell);
            public GameObject TryReplaceTile(GameObject src,Vector3 pos,Orientation orientation,IList<Tag> elements,string facade)
                =>TryPlace(src,pos,orientation,elements,facade,false,(int)ObjectLayer);
        }
        namespace ONI_Together.Multiplayer.Common.Protocol {
            public enum CommandScope { Entity,Building }
            public class SyncTargetId {
                public int WorldId,PrefabHash;public long NetId,LifecycleRevision;
                public static SyncTargetId Building(int world,long net,long rev,int hash)=>new SyncTargetId{WorldId=world,NetId=net,LifecycleRevision=rev,PrefabHash=hash};
                public static SyncTargetId Entity(int world,long net,long rev,int hash)=>Building(world,net,rev,hash);
                public override bool Equals(object obj)=>obj is SyncTargetId other&&WorldId==other.WorldId&&NetId==other.NetId
                    &&LifecycleRevision==other.LifecycleRevision&&PrefabHash==other.PrefabHash;
                public override int GetHashCode()=>HashCode.Combine(WorldId,NetId,LifecycleRevision,PrefabHash);
            }
        }
        namespace ONI_Together.Multiplayer.Common.Syncing {
            public interface ICommandPayload{} public interface ICommandProposal{} public interface IAuthorityPlanReservationCollector{}
            public class CommandExecutionContext { public Command Command=new Command(); }
            public class Command { public SyncTargetId Target; }
        }
        namespace ONI_Together.Multiplayer.GameBridge.Simulation {
            public enum NativeMutationAdmission { CommandExecution }
            public class NativeMutationGate {
                public object Current;
                public void Require(NativeMutationAdmission admission,string operation){
                    if(Current is not ExecutionMutationContext)throw new InvalidOperationException("missing command context");}
            }
            public class ExecutionMutationContext { public CommandExecutionContext CommandContext=new CommandExecutionContext(); }
        }
        namespace ONI_Together.Multiplayer.GameBridge.Entity {
            public interface INativeMaterializationObservation{void MarkObservableSideEffect();}
            public class EntityCreationMaterialization {
                public int Calls;
                class Observation:INativeMaterializationObservation{public void MarkObservableSideEffect(){}}
                public ExpectedBindingDescriptor Execute(EntityLifecycleIdentity identity,ExpectedBindingDescriptor expected,
                    Func<INativeMaterializationObservation,ExpectedBindingDescriptor> create){Calls++;return create(new Observation());}
            }
            public class EntityIdentityReservationResult {
                public IReadOnlyList<EntityLifecycleIdentity> Identities;
                public EntityIdentityReservationResult(IEnumerable<EntityLifecycleIdentity> identities){Identities=identities.ToArray();}
            }
            public interface IEntityIdentityReservationPort {
                EntityIdentityReservationResult Reserve(IEnumerable<EntityAllocationDescriptor> descriptors,IAuthorityPlanReservationCollector collector);
            }
        }
        namespace ONI_Together.Multiplayer.GameBridge.Native {
            public class NativeTargetHandlePort {
                public Dictionary<long,(EntityLifecycleIdentity Identity,GameObject Target)> Handles=new Dictionary<long,(EntityLifecycleIdentity,GameObject)>();
                public int Binds;
                public ExpectedBindingDescriptor Bind(EntityLifecycleIdentity identity,GameObject target){Handles[identity.NetId]=(identity,target);Binds++;return new ExpectedBindingDescriptor(identity);}
                public bool TryCapture(GameObject obj,CommandScope scope,out SyncTargetId target){
                    foreach(var handle in Handles.Values)if(ReferenceEquals(obj,handle.Target)&&!obj.Destroyed){target=handle.Identity.ToTarget(scope);return true;}
                    target=null;return false;
                }
                public GameObject Require(SyncTargetId id){
                    if(!Handles.TryGetValue(id.NetId,out var handle)||handle.Target.Destroyed
                        ||handle.Identity.Revision!=id.LifecycleRevision||handle.Identity.Descriptor.PrefabHash!=id.PrefabHash
                        ||handle.Identity.Descriptor.WorldId!=id.WorldId)throw new InvalidOperationException("stale identity");
                    return handle.Target;
                }
            }
        }
        public static class UtilityPathFixture {
            class Collector:IAuthorityPlanReservationCollector{}
            class Reservations:IEntityIdentityReservationPort {
                public int Calls,Count;public long Next=1000;
                public EntityIdentityReservationResult Reserve(IEnumerable<EntityAllocationDescriptor> descriptors,IAuthorityPlanReservationCollector collector){
                    var values=descriptors.ToArray();Calls++;Count+=values.Length;
                    return new EntityIdentityReservationResult(values.Select(value=>new EntityLifecycleIdentity(Next++,1,value)));
                }
            }
            class Observation:INativeMaterializationObservation{public void MarkObservableSideEffect(){}}
            static NativeTargetHandlePort Targets;static NativeBuildPlanningReadAdapter Planner;static NativeBuildingNativeAdapter Adapter;
            static BuildingMaterializer Materializer;static NativeMutationGate Gate;static EntityCreationMaterialization Creation;
            static BuildingDef Def;static long Next; static void Check(bool value,string message){if(!value)throw new Exception(message);}
            static void Reset(){
                Grid.Objects=new GameObject[144,40];Grid.WorldIdx=new int[144];Grid.HasDoor=new bool[144];Next=1;
                Def=new BuildingDef("Wire");Assets.Definitions.Clear();Assets.Definitions[Def.PrefabID]=Def;
                Targets=new NativeTargetHandlePort();Planner=new NativeBuildPlanningReadAdapter(Targets);Adapter=new NativeBuildingNativeAdapter(Targets);
                Gate=new NativeMutationGate();Creation=new EntityCreationMaterialization();Materializer=new BuildingMaterializer(Adapter,Creation,Gate);
            }
            static GameObject Existing(int cell,bool complete,int mask=0,bool preview=false){
                var go=Def.Object(complete?100:101,complete,cell,preview);
                go.GetComponent<KAnimGraphTileVisualizer>().Connections=(UtilityConnections)mask;
                Grid.Objects[cell,3]=go;if(!preview)Targets.Bind(new EntityLifecycleIdentity(Next++,1,
                    new EntityAllocationDescriptor(EntityFamily.Building,go.Hash,0)),go);return go;
            }
            static BuildProposal Proposal(int[] cells,bool utility=true)=>new BuildProposal(0,cells,BuildOrientation.Neutral,"Wire",
                new[]{"SandStone"},"DEFAULT_FACADE",0,7,utility);
            static BuildCommit[] Plan(int[] cells,out Reservations reservations,bool utility=true){
                var proposal=Proposal(cells,utility);var plan=Planner.Validate(proposal);reservations=new Reservations();
                var identities=new BuildingIdentityReservationPort(reservations).Reserve(proposal,plan,new Collector());
                return new BuildCommitPlanFactory().Create(proposal,plan,identities).ToArray();
            }
            static void Apply(IEnumerable<BuildCommit> commands){foreach(var command in commands){
                var execution=new ExecutionMutationContext();execution.CommandContext.Command.Target=command.Identity.ToTarget(CommandScope.Building);
                Gate.Current=execution;Materializer.Materialize(command);Gate.Current=null;
            }}
            static int Mask(int cell)=>(int)Grid.Objects[cell,3].GetComponent<KAnimGraphTileVisualizer>().Connections;
            static void Reject(Action action){try{action();}catch(ArgumentException){return;}catch(InvalidOperationException){return;}throw new Exception("invalid path accepted");}
            public static void Run(){
                // All-new, cornered path: only consecutive edges are created.
                Reset();var commands=Plan(new[]{13,14,26},out var reservations);Apply(commands);
                Check(Mask(13)==2&&Mask(14)==5&&Mask(26)==8,"new path has asymmetric or missing edges");
                Check(reservations.Count==3&&Def.Created==3&&Creation.Calls==3,"new path did not create exactly three blueprints");
                Check(commands.All(command=>command.Kind==BuildMaterializationKind.Queued&&!command.ExistingUtility),"path instantly completed buildings");
                Check(Grid.Objects[14,3].GetComponent<Prioritizable>().Priority.priority_value==7,"new path lost build priority");

                // Mixed completed, empty and queued cells preserve an existing branch.
                Reset();var left=Existing(13,true,4);var top=Existing(25,true,8);var right=Existing(15,false);
                commands=Plan(new[]{13,14,15},out reservations);Apply(commands);
                Check(Mask(13)==6&&Mask(14)==3&&Mask(15)==1&&Mask(25)==8,"mixed path removed branch or joined a path-external wire");
                Check(reservations.Count==1&&Def.Created==1&&Creation.Calls==1&&ReferenceEquals(Grid.Objects[13,3],left)
                    &&ReferenceEquals(Grid.Objects[15,3],right),"mixed path replaced existing identities");
                Check(left.GetComponent<Prioritizable>().Priority.priority_value==5,"existing wire priority changed");
                // Entirely existing paths require no allocation and are idempotent.
                commands=Plan(new[]{13,14,15},out reservations);int binds=Targets.Binds;int writes=left.GetComponent<KAnimGraphTileVisualizer>().Updates;
                Apply(commands);Apply(commands);
                Check(reservations.Calls==0&&Targets.Binds==binds&&Def.Created==1&&Creation.Calls==1
                    &&left.GetComponent<KAnimGraphTileVisualizer>().Updates==writes,"existing path was allocated or mutated twice");

                // Preview objects never become canonical targets or receive masks.
                Reset();var preview=Existing(14,false,8,true);commands=Plan(new[]{13,14},out reservations);Apply(commands);
                Check((int)preview.GetComponent<KAnimGraphTileVisualizer>().Connections==8
                    &&preview.GetComponent<KAnimGraphTileVisualizer>().Updates==0&&!preview.Destroyed
                    &&!ReferenceEquals(Grid.Objects[14,3],preview),"local preview was mutated or bound");
                Reset();commands=Plan(new[]{13},out reservations,false);Apply(commands);
                Check(Mask(13)==0&&commands[0].UtilityConnections==-1,"single ordinary build invented connections");

                Reset();Reject(()=>Planner.Validate(Proposal(new[]{13,15})));Reject(()=>Planner.Validate(Proposal(new[]{11,12})));
                Grid.WorldIdx[14]=1;Reject(()=>Planner.Validate(Proposal(new[]{13,14})));Grid.WorldIdx[14]=0;
                Grid.HasDoor[14]=true;Reject(()=>Planner.Validate(Proposal(new[]{13,14})));Grid.HasDoor[14]=false;
                Grid.Objects[14,9]=new GameObject(900);Reject(()=>Planner.Validate(Proposal(new[]{13,14})));Grid.Objects[14,9]=null;
                var foreign=Existing(14,true);foreign.Hash=999;Reject(()=>Planner.Validate(Proposal(new[]{13,14})));
                // An identity's captured prefab must also match the actual native object.
                Grid.Objects[14,3]=null;foreign=Existing(14,true);foreign.GetComponent<PrimaryElement>().Element.tag=new Tag("Copper");
                Reject(()=>Planner.Validate(Proposal(new[]{13,14})));foreign.GetComponent<PrimaryElement>().Element.tag=new Tag("SandStone");
                commands=Plan(new[]{14},out reservations);foreign.Destroyed=true;Reject(()=>Adapter.ApplyUtilityConnections(commands[0]));foreign.Destroyed=false;
                foreign.Hash=999;Reject(()=>Adapter.ApplyUtilityConnections(commands[0]));foreign.Hash=100;
                Grid.Objects[14,3]=null;Reject(()=>Adapter.ApplyUtilityConnections(commands[0]));
                Reset();Existing(14,false);Targets.Handles.Clear();Reject(()=>Planner.Validate(Proposal(new[]{13,14})));
                Check(Def.Created==0,"a missing existing identity created a replacement order");
                Reset();Def.BuildingComplete.GetComponent<KAnimGraphTileVisualizer>().connectionSource=KAnimGraphTileVisualizer.ConnectionSource.Gas;
                ((Network)Def.BuildingComplete.GetComponent<KAnimGraphTileVisualizer>().ConnectionManager).Allow=false;
                Reject(()=>Planner.Validate(Proposal(new[]{13,14})));Check(Def.Created==0,"invalid path created objects");
            }
        }
        """;
}
