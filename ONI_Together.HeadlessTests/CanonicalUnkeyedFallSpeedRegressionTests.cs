using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalUnkeyedFallSpeedRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS unkeyed fall speed: independent local ids, saved ids, exact gravity substitution and native landing path");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL unkeyed fall speed: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyIndependentLocalIdsAndExactSubstitution();
        VerifyActualGameLandingPath();
    }

    private static void VerifyIndependentLocalIdsAndExactSubstitution()
    {
        string native = Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native");
        var compilation = CSharpCompilation.Create("UnkeyedFall_" + Guid.NewGuid(),
            new[]
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(native,
                    "Simulation/CanonicalFallSpeedKey.cs"))),
                CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(native,
                    "Harmony/NativeGravityFallSpeedPatch.cs"))),
                CSharpSyntaxTree.ParseText(Fixture),
            },
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, string.Join("; ", result.Diagnostics));
        // Separate assemblies give the two simulated processes independent
        // production statics as well as unrelated Unity object-id histories.
        foreach (int localId in new[] { -72983, -240112 })
        {
            Assembly process = Assembly.Load(bytes.ToArray());
            process.GetType("Probe")!.GetMethod("Run")!.Invoke(null, new object[] { localId });
        }
    }

    private static void VerifyActualGameLandingPath()
    {
        using var game = ModuleDefinition.ReadModule(Path.Combine(
            ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        TypeDefinition gravity = game.Types.Single(type => type.FullName == "GravityComponents");
        MethodDefinition fixedUpdate = gravity.Methods.Single(method => method.Name == "FixedUpdate"
            && method.Parameters.Count == 1 && method.Parameters[0].ParameterType.FullName == "System.Single");
        MethodReference[] calls = Calls(fixedUpdate);
        Require(calls.Count(call => call.Name == "GetInstanceID"
            && call.DeclaringType.FullName == "UnityEngine.Object") == 1,
            "actual gravity target no longer has exactly one Unity-id operand");
        Require(calls.Any(call => call.Name == "IsVisiblyInLiquid" && call.DeclaringType.Name == "Grid")
            && calls.Any(call => call.Name == "SetPosition"),
            "actual gravity loop no longer connects liquid motion to object position");
        TypeDefinition ground = game.Types.Single(type => type.FullName == "UnstableGroundManager");
        MethodDefinition spawn = ground.Methods.Single(method => method.Name == "Spawn"
            && method.IsPublic && method.Parameters[0].ParameterType.FullName == "System.Int32");
        Require(spawn.Body.Instructions.Any(instruction => Equals(instruction.Operand, "Falling "))
            && Calls(spawn).Any(call => call.Name == "Add" && call.DeclaringType.Name == "GravityComponents"),
            "actual falling terrain no longer enters the gravity component manager");
        MethodDefinition landing = ground.Methods.Single(method => method.Name == "Update");
        Require(Calls(landing).Any(call => call.Name == "PosToCell" && call.DeclaringType.Name == "Grid")
            && Calls(landing).Any(call => call.Name == "AddRemoveSubstance" && call.DeclaringType.Name == "SimMessages"),
            "actual unstable-ground landing no longer writes its position and matter to the grid");
    }

    private static MethodReference[] Calls(MethodDefinition method) => method.Body.Instructions
        .Select(instruction => instruction.Operand).OfType<MethodReference>().ToArray();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Reflection;
        using System.Reflection.Emit;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
        using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
        namespace UnityEngine {
            public class Object {
                public int LocalId;
                public int GetInstanceID() { throw new Exception("local Unity identity was consulted: " + LocalId); }
            }
            public class Transform : Object {
                public string name = "Falling Snow";
                public KPrefabID Prefab;
                public bool TryGetComponent(out KPrefabID prefab) { prefab = Prefab; return prefab != null; }
            }
        }
        public class KPrefabID { public const int InvalidInstanceID = -1; public int InstanceID; }
        public class GravityComponents { public void FixedUpdate(float dt) {} }
        namespace ONI_Together.Diagnostics {
            public static class ProductionLog {
                public static readonly List<string> Warnings = new();
                public static void LogWarning(string text) { Warnings.Add(text); }
            }
        }
        namespace HarmonyLib {
            public static class AccessTools {
                public static MethodInfo Method(Type owner, string name, Type[] args = null) => args == null
                    ? owner.GetMethod(name, BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    : owner.GetMethod(name, BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, args, null);
            }
            public class CodeInstruction {
                public OpCode opcode; public object operand;
                public List<int> labels = new(); public List<int> blocks = new();
                public CodeInstruction(OpCode op, object arg) { opcode = op; operand = arg; }
                public bool Calls(MethodInfo method) => (opcode == OpCodes.Call || opcode == OpCodes.Callvirt) && Equals(operand, method);
            }
            public static class PatchProcessor {
                public static List<CodeInstruction> Instructions;
                public static IReadOnlyList<CodeInstruction> GetOriginalInstructions(MethodBase method) => Instructions;
            }
        }
        public static class Probe {
            static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
            static void Refuses(Action action) {
                try { action(); } catch (InvalidOperationException) { return; }
                throw new Exception("drifted gravity callsite was accepted");
            }
            public static void Run(int localId) {
                var transform = new UnityEngine.Transform { LocalId = localId };
                Check(CanonicalFallSpeedKey.Read(transform) == 0, "missing prefab jitter differs between processes");
                transform.Prefab = new KPrefabID { InstanceID = 0 };
                Check(CanonicalFallSpeedKey.Read(transform) == 0, "unassigned prefab used local identity");
                transform.Prefab.InstanceID = KPrefabID.InvalidInstanceID;
                Check(CanonicalFallSpeedKey.Read(transform) == 0, "invalid prefab used local identity");
                foreach (int savedId in new[] { 17, 1007, 2147483647 }) {
                    transform.Prefab.InstanceID = savedId;
                    Check(CanonicalFallSpeedKey.Read(transform) == savedId, "saved identity was changed");
                }
                Check(CanonicalFallSpeedKey.Read(null) == 0, "null transform failed");
                CanonicalFallSpeedKey.Reset();
                transform.Prefab = null;
                for (int i = 0; i < 20; i++) Check(CanonicalFallSpeedKey.Read(transform) == 0, "report budget changed physics");
                Check(ONI_Together.Diagnostics.ProductionLog.Warnings.Count == 11, "fallback report is no longer bounded/resettable");
                var target = typeof(GravityComponents).GetMethod("FixedUpdate");
                var localRead = typeof(UnityEngine.Object).GetMethod("GetInstanceID");
                var before = new HarmonyLib.CodeInstruction(OpCodes.Ldc_R4, 0.25f);
                var read = new HarmonyLib.CodeInstruction(OpCodes.Callvirt, localRead);
                read.labels.Add(7); read.blocks.Add(9);
                var after = new HarmonyLib.CodeInstruction(OpCodes.Rem, null);
                HarmonyLib.PatchProcessor.Instructions = new() { before, read, after };
                Check(Equals(DeterministicGravityFallSpeedPatch.TargetMethod(target), target), "gravity target was replaced");
                var rewritten = DeterministicGravityFallSpeedPatch.Transpiler(HarmonyLib.PatchProcessor.Instructions, target).ToArray();
                var replacement = typeof(CanonicalFallSpeedKey).GetMethod("Read", BindingFlags.NonPublic | BindingFlags.Static);
                Check(rewritten.Length == 3 && ReferenceEquals(before, rewritten[0]) && ReferenceEquals(after, rewritten[2]), "surrounding native gravity instructions changed");
                Check(rewritten[1].opcode == OpCodes.Call && Equals(rewritten[1].operand, replacement)
                    && rewritten[1].labels.SequenceEqual(read.labels) && rewritten[1].blocks.SequenceEqual(read.blocks), "identity substitution lost its control-flow metadata");
                foreach (int count in new[] { 0, 2 }) {
                    HarmonyLib.PatchProcessor.Instructions = Enumerable.Repeat(read, count).ToList();
                    Refuses(() => DeterministicGravityFallSpeedPatch.TargetMethod(target));
                    Refuses(() => DeterministicGravityFallSpeedPatch.Transpiler(HarmonyLib.PatchProcessor.Instructions, target).ToArray());
                }
            }
        }
        """;
}
