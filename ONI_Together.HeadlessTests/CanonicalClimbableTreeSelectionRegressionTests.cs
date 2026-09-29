using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalClimbableTreeSelectionRegressionTests
{
    internal static void Verify()
    {
        VerifyInstalledCallSite();
        string source = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalClimbableTreeSelection.cs"));
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("TreeSelection_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(Driver) },
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "tree selection extraction failed: " + string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Exercise")!.Invoke(null, null);
    }

    private static void VerifyInstalledCallSite()
    {
        using AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(
            Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        TypeDefinition instance = assembly.MainModule.GetType("ClimbableTreeMonitor")
            .NestedTypes.Single(type => type.Name == "Instance");
        MethodDefinition method = instance.Methods.Single(candidate =>
            candidate.Name == "FindClimbableTree" && candidate.Parameters.Count == 0);
        Require(method.IsPrivate && !method.IsStatic && !method.HasGenericParameters
                && !instance.HasGenericParameters && method.ReturnType.FullName == "System.Void",
            "tree selection target is no longer a private non-generic void method");
        MethodReference[] calls = method.Body.Instructions.Select(instruction => instruction.Operand)
            .OfType<MethodReference>().ToArray();
        Require(calls.Count(call => call.Name == "get_Item"
                && call.DeclaringType.FullName == "System.Collections.Generic.List`1<KMonoBehaviour>") == 1,
            "tree selection no longer has exactly one List<KMonoBehaviour> getter");
        Require(calls.Count(call => call.DeclaringType.FullName == "UnityEngine.Random"
                && call.Name == "Range" && call.Parameters.Count == 2
                && call.Parameters[0].ParameterType.FullName == "System.Int32") == 1,
            "tree selection random draw changed; preserving its existing index requires review");
    }

    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }

    // The full production helper is compiled. Stubs supply shared grid and
    // component state; they contain no selection, ordering, or collision logic.
    private const string Driver = """
        using System;
        using System.Collections.Generic;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
        namespace UnityEngine {
            public struct Vector3 { public float x, y; }
            public class Transform { public Vector3 position; }
            public class GameObject {
                public int Cell; public Transform transform = new Transform();
                public KPrefabID Prefab; public ForestTreeSeedMonitor Tree;
                public StorageLocker Locker;
                public T GetComponent<T>() where T : class {
                    if (typeof(T) == typeof(KPrefabID)) return Prefab as T;
                    if (typeof(T) == typeof(ForestTreeSeedMonitor)) return Tree as T;
                    if (typeof(T) == typeof(StorageLocker)) return Locker as T;
                    return null;
                }
            }
        }
        public class KMonoBehaviour {
            public UnityEngine.GameObject gameObject;
            public UnityEngine.Transform transform => gameObject.transform;
            public T GetComponent<T>() where T : class => gameObject.GetComponent<T>();
        }
        public class KPrefabID { public Tag PrefabTag; }
        public class Tag { public string Name; }
        public class ForestTreeSeedMonitor {}
        public class StorageLocker {}
        public static class Grid {
            public static int[] WorldIdx = new int[128];
            public static int PosToCell(KMonoBehaviour target) => target.gameObject.Cell;
            public static bool IsValidCell(int cell) => cell >= 0 && cell < 128;
        }
        namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
            public static class CanonicalSessionWindow { public static bool IsOpen; }
        }
        public static class Probe {
            private static KMonoBehaviour Tree(int cell, float x) {
                return new KMonoBehaviour { gameObject = new UnityEngine.GameObject {
                    Cell = cell, Prefab = new KPrefabID { PrefabTag = new Tag { Name = "ForestTree" } },
                    Tree = new ForestTreeSeedMonitor(),
                    transform = new UnityEngine.Transform { position = new UnityEngine.Vector3 { x = x, y = 2 } }
                }};
            }
            private static void Check(bool value, string message) {
                if (!value) throw new Exception(message);
            }
            public static void Exercise() {
                var a = Tree(10, 10); var b = Tree(20, 20); var c = Tree(30, 30);
                var forward = new List<KMonoBehaviour> { a, b, c };
                var reverse = new List<KMonoBehaviour> { c, b, a };
                // Removal by swap leaves another history-dependent permutation.
                var history = new List<KMonoBehaviour> { b, Tree(40,40), c, a };
                history[1] = history[3]; history.RemoveAt(3);
                CanonicalSessionWindow.IsOpen = true;
                for (int i = 0; i < 3; i++) {
                    Check(ReferenceEquals(CanonicalClimbableTreeSelection.Select(forward, i),
                        CanonicalClimbableTreeSelection.Select(reverse, i)), "reverse order changed choice");
                    Check(ReferenceEquals(CanonicalClimbableTreeSelection.Select(forward, i),
                        CanonicalClimbableTreeSelection.Select(history, i)), "swap removal history changed choice");
                }
                var peer = new List<KMonoBehaviour> { Tree(30, 30), Tree(10, 10), Tree(20, 20) };
                for (int i = 0; i < 3; i++)
                    Check(CanonicalClimbableTreeSelection.Select(peer, i).gameObject.Cell
                        == CanonicalClimbableTreeSelection.Select(forward, i).gameObject.Cell,
                        "different peer objects with shared state chose different targets");
                Check(ReferenceEquals(reverse[0], c), "selection mutated pooled source list");
                var weighted = new List<KMonoBehaviour> { b, a, a };
                Check(ReferenceEquals(CanonicalClimbableTreeSelection.Select(weighted, 0), a)
                    && ReferenceEquals(CanonicalClimbableTreeSelection.Select(weighted, 1), a)
                    && ReferenceEquals(CanonicalClimbableTreeSelection.Select(weighted, 2), b), "duplicate object lost weight");
                bool refused = false;
                try { CanonicalClimbableTreeSelection.Select(new List<KMonoBehaviour> { a, Tree(10, 10) }, 0); }
                catch (InvalidOperationException error) { refused = error.Message.Contains("same structural key"); }
                Check(refused, "distinct indistinguishable targets were not refused");
                var nearby = Tree(10, 10.25f);
                Check(ReferenceEquals(CanonicalClimbableTreeSelection.Select(new List<KMonoBehaviour> { nearby, a }, 0), a),
                    "same-cell distinct root positions were not distinguished");
                CanonicalSessionWindow.IsOpen = false;
                Check(ReferenceEquals(CanonicalClimbableTreeSelection.Select(reverse, 0), c), "singleplayer order changed");
                // Singleplayer does not read or validate structural state.
                Check(ReferenceEquals(CanonicalClimbableTreeSelection.Select(new List<KMonoBehaviour> { a, Tree(10, 10) }, 0), a),
                    "singleplayer unexpectedly rejected structural ties");
            }
        }
        """;
}
