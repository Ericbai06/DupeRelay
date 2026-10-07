using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Runs the production building adapter and prefab selector against native
/// stand-ins. Unity cannot create game objects in a headless process; the
/// stand-ins model placement and priority while preserving the actual adapter.
/// </summary>
internal static class CanonicalBuildPriorityRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS canonical build priority: local UI independence, all build kinds, existing orders and failure boundaries");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL canonical build priority: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        string native = Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native/Build");
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("BuildPriority_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(native,
                 "NativeBuildingNativeAdapter.cs"))),
             CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(native,
                 "NativeBuildPrefab.cs"))),
             CSharpSyntaxTree.ParseText(Fixture)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var emitted = compilation.Emit(bytes);
        if (!emitted.Success)
            throw new InvalidOperationException(string.Join("; ", emitted.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("BuildPriorityFixture")!
            .GetMethod("Run")!.Invoke(null, null);
    }

    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using ONI_Together.Multiplayer.GameBridge.Build;
        using ONI_Together.Multiplayer.GameBridge.Entity;
        using ONI_Together.Multiplayer.GameBridge.Native;
        using UnityEngine;

        namespace UnityEngine {
            public struct Vector3 { public Vector3(float x, float y, float z) { } }
            public class GameObject {
                public Tag Prefab; public Prioritizable Priority;
                public GameObject(int hash, bool prioritizable = true) {
                    Prefab = new Tag(hash); if (prioritizable) Priority = new Prioritizable();
                }
                public T GetComponent<T>() where T : class => Priority as T;
                public bool IsNullOrDestroyed() => false;
                public Tag PrefabID() => Prefab;
            }
        }
        public struct Tag {
            int hash; public Tag(string value) { hash = value.GetHashCode(); }
            public Tag(int hash) { this.hash = hash; }
            public override int GetHashCode() => hash;
        }
        public enum Orientation { Neutral }
        public class PriorityScreen {
            public enum PriorityClass { basic = 0, high = 1, topPriority = 2 }
            public static PrioritySetting LocalSelection;
        }
        public struct PrioritySetting {
            public PriorityScreen.PriorityClass priority_class; public int priority_value;
            public PrioritySetting(PriorityScreen.PriorityClass kind, int value) {
                priority_class = kind; priority_value = value;
            }
        }
        public class Prioritizable {
            public static bool Fail; public int Writes;
            public PrioritySetting Value = new PrioritySetting(PriorityScreen.PriorityClass.basic, 5);
            public void SetMasterPriority(PrioritySetting value) {
                Check(BuildPriorityFixture.Observed, "priority write must follow observable creation");
                Check(!BuildPriorityFixture.Bound, "priority must be set before identity binding");
                if (Fail) throw new ApplicationException("priority setter failed");
                Value = value; Writes++;
            }
            static void Check(bool valid, string message) { if (!valid) throw new Exception(message); }
        }
        public static class Assets {
            public static BuildingDef Definition;
            public static BuildingDef GetBuildingDef(string id) => Definition;
        }
        public class BuildingDef {
            public string PrefabID => "fixture";
            public GameObject BuildingComplete = new GameObject(101);
            public GameObject BuildingUnderConstruction = new GameObject(102);
            public GameObject Last; public bool AllowPlacement = true; public int Created;
            GameObject Create(GameObject prefab) {
                if (!AllowPlacement) return null;
                Last = new GameObject(prefab.PrefabID().GetHashCode(), prefab.Priority != null);
                Created++; return Last;
            }
            public GameObject Build(int cell, Orientation orientation, object storage,
                IList<Tag> elements, float temperature, string facade, bool sound, float time) => Create(BuildingComplete);
            public GameObject TryPlace(GameObject source, Vector3 position, Orientation orientation,
                IList<Tag> elements, string facade, bool restrict, int layer) => Create(BuildingUnderConstruction);
            public GameObject TryReplaceTile(GameObject source, Vector3 position, Orientation orientation,
                IList<Tag> elements, string facade) => Create(BuildingUnderConstruction);
        }
        namespace ONI_Together.Multiplayer.GameBridge.Entity {
            public class EntityLifecycleIdentity {
                public object ToTarget(ONI_Together.Multiplayer.Common.Protocol.CommandScope scope) => this;
            }
            public class ExpectedBindingDescriptor {
                public ExpectedBindingDescriptor() { }
                public ExpectedBindingDescriptor(EntityLifecycleIdentity identity) { }
            }
            public interface INativeMaterializationObservation { void MarkObservableSideEffect(); }
        }
        namespace ONI_Together.Multiplayer.Common.Protocol {
            public enum CommandScope { Building }
        }
        namespace ONI_Together.Multiplayer.GameBridge.Build {
            public enum BuildMaterializationKind { Completed = 1, Queued = 2, Replacement = 3 }
            public struct WorldPosition { public float X, Y, Z; }
            public struct BuildOrientation { public int Value; }
            public class BuildCommit {
                public BuildMaterializationKind Kind; public int Cell = 271;
                public WorldPosition Position; public BuildOrientation Orientation;
                public string BuildingDefId = "fixture"; public int PrefabHash;
                public float Temperature, TimeBuilt; public string FacadeId = "DEFAULT_FACADE";
                public int PriorityClass, PriorityValue, ObjectLayer;
                public int UtilityConnections = -1; public bool ExistingUtility;
                public EntityLifecycleIdentity Identity = new EntityLifecycleIdentity();
                public IList<string> CopySelectedElementIds() => new[] { "SandStone" };
            }
            public interface IBuildingNativeAdapter {
                ExpectedBindingDescriptor Materialize(BuildCommit commit, INativeMaterializationObservation observation);
            }
            public interface IUtilityBuildingNativeAdapter : IBuildingNativeAdapter {
                ExpectedBindingDescriptor ApplyUtilityConnections(BuildCommit commit);
            }
        }
        namespace ONI_Together.Multiplayer.GameBridge.Native {
            public class NativeTargetHandlePort {
                public GameObject Require(object target) => throw new Exception("unexpected existing target");
                public int Binds; public GameObject Target; public EntityLifecycleIdentity Identity;
                public ExpectedBindingDescriptor Bind(EntityLifecycleIdentity identity, GameObject result) {
                    BuildPriorityFixture.Check(BuildPriorityFixture.Observed, "binding must follow creation");
                    BuildPriorityFixture.Bound = true; Binds++; Target = result; Identity = identity;
                    return new ExpectedBindingDescriptor();
                }
            }
            internal static class NativeUtilityBuildingConnections {
                internal static void RequireUtilityDefinition(BuildingDef definition) => throw new Exception("unexpected utility path");
                internal static void RequireExisting(BuildingDef definition, GameObject target, BuildCommit commit) => throw new Exception("unexpected utility path");
                internal static void Apply(GameObject target, int connections) => throw new Exception("unexpected utility path");
            }
        }
        public static class BuildPriorityFixture {
            public static bool Observed, Bound;
            class Observation : INativeMaterializationObservation {
                public void MarkObservableSideEffect() { Check(!Observed, "observation repeated"); Observed = true; }
            }
            static void Reset() { Observed = Bound = false; Prioritizable.Fail = false; }
            public static void Check(bool valid, string message) { if (!valid) throw new Exception(message); }
            public static void Run() {
                foreach (BuildMaterializationKind kind in Enum.GetValues(typeof(BuildMaterializationKind)))
                    foreach (int priorityClass in new[] { 0, 1, 2 })
                        foreach (int localValue in new[] { 1, 5, 9 }) {
                            Reset(); Assets.Definition = new BuildingDef();
                            PriorityScreen.LocalSelection = new PrioritySetting(PriorityScreen.PriorityClass.basic, localValue);
                            var target = new NativeTargetHandlePort();
                            var adapter = new NativeBuildingNativeAdapter(target);
                            var commit = new BuildCommit { Kind = kind,
                                PrefabHash = kind == BuildMaterializationKind.Completed ? 101 : 102,
                                PriorityClass = priorityClass, PriorityValue = priorityClass == 2 ? 1 : 7 };
                            adapter.Materialize(commit, new Observation());
                            var order = target.Target; var priority = order.Priority.Value;
                            Check((int)priority.priority_class == commit.PriorityClass
                                && priority.priority_value == commit.PriorityValue, "local UI changed commit priority");
                            Check(order.Priority.Writes == 1 && target.Binds == 1
                                && ReferenceEquals(target.Identity, commit.Identity), "creation or identity changed");
                            Check(PriorityScreen.LocalSelection.priority_value == localValue, "local UI was overwritten");

                            // Existing construction orders fail placement validation;
                            // the adapter must leave that order and its binding alone.
                            // Instant completed Build bypasses placement validation.
                            if (kind != BuildMaterializationKind.Completed) {
                                Reset(); Assets.Definition.AllowPlacement = false;
                                try { adapter.Materialize(commit, new Observation()); throw new Exception("duplicate accepted"); }
                                catch (InvalidOperationException) { }
                                Check(Assets.Definition.Created == 1 && target.Binds == 1
                                    && order.Priority.Writes == 1 && !Observed && !Bound,
                                    "existing construction was mutated or duplicated");
                            }
                        }
                // A completed prefab without Prioritizable remains a valid build.
                Reset(); Assets.Definition = new BuildingDef();
                Assets.Definition.BuildingComplete = new GameObject(101, false);
                var handles = new NativeTargetHandlePort();
                new NativeBuildingNativeAdapter(handles).Materialize(new BuildCommit {
                    Kind = BuildMaterializationKind.Completed, PrefabHash = 101 }, new Observation());
                Check(handles.Binds == 1 && handles.Target.Priority == null, "unprioritized completed prefab failed");

                // A setter failure occurs after native creation and before binding,
                // allowing the lifecycle owner to treat it as terminal.
                Reset(); Assets.Definition = new BuildingDef(); Prioritizable.Fail = true;
                handles = new NativeTargetHandlePort();
                try { new NativeBuildingNativeAdapter(handles).Materialize(new BuildCommit {
                    Kind = BuildMaterializationKind.Queued, PrefabHash = 102 }, new Observation());
                    throw new Exception("setter failure swallowed"); }
                catch (ApplicationException) { }
                Check(Observed && !Bound && handles.Binds == 0 && Assets.Definition.Created == 1,
                    "setter failure did not retain native side-effect boundary");
            }
        }
        """;
}
