using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeWorldTransientStateRegressionTests
{
    private const string NativeNamespace = "ONI_Together.Multiplayer.GameBridge.Native";

    internal static int RunCli()
    {
        try
        {
            Verify();
            CanonicalNativeSeedRegressionTests.Verify();
            CanonicalElementChunkRegistrationRegressionTests.Verify();
            CanonicalSpawnClothesRefreshRegressionTests.Verify();
            CanonicalDissolvingInputsRegressionTests.Verify();
            CanonicalComponentLifecycleRegressionTests.Verify();
            Console.WriteLine("PASS native world retirement, seed, thermal payloads and related world-state regressions");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL native world transient state: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyInstalledStartBoundary();
        ControlledReloadCleanupRegressionTests.Verify();
        string[] destructionCalls = VerifyGameLoadBoundaries();
        VerifyProductionStateAcrossWorlds(destructionCalls);
    }

    internal static void VerifyInstalledStartBoundary()
    {
        using var assembly = AssemblyDefinition.ReadAssembly(
            new MemoryStream(ModAssemblyFixture.Load().PeImage));
        TypeDefinition bootstrap = assembly.MainModule.Types.Single(type =>
            type.FullName == NativeNamespace + ".Harmony.NativeHarmonyBootstrap");
        MethodDefinition prefix = bootstrap.Methods.Single(method => method.Name == "CanonicalNativeSeedPrefix");
        string[] calls = Calls(prefix).Select(method => method.FullName).ToArray();
        Require(calls.SequenceEqual(new[]
        {
            "System.Void " + NativeNamespace + ".NativeLifecyclePatchAdapter::ResetWorldTransientState()",
            "System.Void " + NativeNamespace + ".Simulation.CanonicalNativeSeed::BeforeStart()"
        }), "the built Sim.Start prefix must retire world state exactly once before setting the seed exactly once");

        TypeDefinition adapter = assembly.MainModule.Types.Single(type =>
            type.FullName == NativeNamespace + ".NativeLifecyclePatchAdapter");
        MethodDefinition reset = adapter.Methods.Single(method => method.Name == "ResetWorldTransientState");
        string[] expectedResetCalls =
        [
            "System.Void " + NativeNamespace + ".Harmony.NativeHarmonyBootstrap::ResetTerminalWorldForNativeWorldLifecycle()",
            "System.Void " + NativeNamespace + ".Simulation.CanonicalSpawnClothesRefresh::ResetWorld()",
            "System.Void " + NativeNamespace + ".Simulation.CanonicalElementChunkRegistration::ResetWorld()",
            "System.Void " + NativeNamespace + ".Simulation.CanonicalDissolvingInputs::ResetWorld()",
            "System.Void " + NativeNamespace + ".Simulation.CanonicalComponentLifecycle::ResetWorld()",
            "System.Void " + NativeNamespace + ".Simulation.LoadedPrefabIdentity::ResetWorld()",
            "System.Void " + NativeNamespace + ".NativeIdentity::ResetCraftViews()"
        ];
        Require(Calls(reset).Select(method => method.FullName).SequenceEqual(expectedResetCalls),
            "world retirement must reset the exact terminal barrier and six native-world owners without protocol/generation reset");
        MethodDefinition terminalReset = bootstrap.Methods.Single(method =>
            method.Name == "ResetTerminalWorldForNativeWorldLifecycle");
        Require(Calls(terminalReset).Select(method => method.FullName).SequenceEqual(new[]
        {
            "System.Void " + NativeNamespace + ".Simulation.NativeLoadedWorldTerminalBarrier::ResetWorld()"
        }), "terminal world retirement must clear only its world latch, never protocol or generation ownership");
        MethodDefinition cleanup = adapter.Methods.Single(method => method.Name == "OnCleanUpPrefix");
        Require(Calls(cleanup).Count(method => method.Name == "ResetWorldTransientState") == 1
                && Calls(cleanup).Count(method => method.Name == "ResetSessionAfterWorldUnload") == 1,
            "ordinary Game cleanup must reuse world retirement and retain its existing session-unload behavior");
    }

    private static string[] VerifyGameLoadBoundaries()
    {
        string libs = ModAssemblyFixture.ResolveGameLibs();
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(libs, "Assembly-CSharp.dll"));
        using var firstpass = AssemblyDefinition.ReadAssembly(Path.Combine(libs, "Assembly-CSharp-firstpass.dll"));
        MethodDefinition[] startCallers = AllTypes(game.MainModule.Types)
            .SelectMany(type => type.Methods)
            .Where(method => method.HasBody && Calls(method).Any(IsSimStart)).ToArray();
        Require(startCallers.Length == 3, "Sim.Start has new callers; review the world-state lifetime boundary");
        foreach (MethodDefinition caller in startCallers)
        {
            MethodReference[] calls = Calls(caller).ToArray();
            int start = Array.FindIndex(calls, IsSimStart);
            Require(calls.Count(IsSimStart) == 1, "a world loader now restarts Sim within one loading operation");
            if (caller.DeclaringType.FullName == "SaveLoader")
            {
                Require(caller.Name is "Load" or "LoadFromWorldGen", "unreviewed save-loader Start path");
                int prefabs = Array.FindIndex(calls, method => method.Name == "PostLoadPrefabs");
                Require(prefabs > start, "new-world prefab creation moved before the Start retirement boundary");
                if (caller.Name == "Load")
                {
                    int deserialize = Array.FindIndex(calls, method =>
                        method.DeclaringType.FullName == "SaveManager" && method.Name == "Load");
                    Require(deserialize > start, "saved identities or registrations exist before Sim.Start");
                }
                else
                {
                    Require(Array.FindIndex(calls, method => method.Name == "NewSaveGamePrefab") > start,
                        "generated-world objects exist before Sim.Start");
                }
            }
            else
            {
                Require(caller.DeclaringType.Name == "WorldGenSimUtil" && caller.Name == "DoSettleSim",
                    "unreviewed non-loader Sim.Start path");
                Require(!calls.Any(method => method.DeclaringType.Name is "SaveManager" or "KPrefabID"),
                    "offline native world generation now creates managed saved identities before Start");
            }
        }

        TypeDefinition app = firstpass.MainModule.Types.Single(type => type.FullName == "App");
        MethodDefinition loadScene = app.Methods.Single(method => method.Name == "LoadScene");
        Require(loadScene.Body.Instructions.Any(instruction => instruction.OpCode.Code == Code.Stsfld
                    && instruction.Operand is FieldReference field && field.FullName == "System.Boolean KMonoBehaviour::isLoadingScene"
                    && instruction.Previous.OpCode.Code == Code.Ldc_I4_1),
            "scene loading no longer marks KMonoBehaviour destruction as loading");
        MethodDefinition destroy = firstpass.MainModule.Types.Single(type => type.FullName == "KMonoBehaviour")
            .Methods.Single(method => method.Name == "OnDestroy");
        string[] callsOnLoad = FollowLoadingDestruction(destroy);
        Require(callsOnLoad.SequenceEqual(new[] { "OnForcedCleanUp", "OnLoadLevel" }),
            "the game's loading destruction no longer bypasses OnCleanUp; reassess the failure reproduction");
        MethodDefinition gameDestroy = game.MainModule.Types.Single(type => type.FullName == "Game")
            .Methods.Single(method => method.Name == "OnDestroy");
        Require(Calls(gameDestroy).Any(method => method.DeclaringType.FullName == "KMonoBehaviour" && method.Name == "OnDestroy"),
            "Game no longer reaches the loading-aware KMonoBehaviour destruction path");
        return callsOnLoad;
    }

    // Execute the actual firstpass branch instructions with the scene-loading
    // inputs. Calls on the selected path are observed, not invoked in Unity.
    private static string[] FollowLoadingDestruction(MethodDefinition method)
    {
        var stack = new Stack<object>();
        var calls = new List<string>();
        Instruction? instruction = method.Body.Instructions[0];
        for (int budget = 0; instruction != null && budget < 100; budget++)
        {
            Instruction? next = instruction.Next;
            switch (instruction.OpCode.Code)
            {
                case Code.Nop: break;
                case Code.Ldarg_0: stack.Push(new object()); break;
                case Code.Ldsfld:
                    string fieldName = ((FieldReference)instruction.Operand).FullName;
                    Require(fieldName is "System.Boolean KMonoBehaviour::isLoadingScene" or "System.Boolean App::IsExiting",
                        "unreviewed field on loading destruction path: " + fieldName);
                    stack.Push(fieldName == "System.Boolean KMonoBehaviour::isLoadingScene");
                    break;
                case Code.Call:
                case Code.Callvirt:
                    var called = (MethodReference)instruction.Operand;
                    if (called.DeclaringType.FullName == "App" && called.Name == "get_IsExiting") stack.Push(false);
                    else
                    {
                        Require(called.DeclaringType.FullName == "KMonoBehaviour"
                                && called.Name is "OnForcedCleanUp" or "OnLoadLevel" or "OnCleanUp",
                            "unreviewed call on loading destruction path: " + called.FullName);
                        stack.Pop();
                        calls.Add(called.Name);
                    }
                    break;
                case Code.Brfalse:
                case Code.Brfalse_S:
                    if (!(bool)stack.Pop()) next = (Instruction)instruction.Operand;
                    break;
                case Code.Brtrue:
                case Code.Brtrue_S:
                    if ((bool)stack.Pop()) next = (Instruction)instruction.Operand;
                    break;
                case Code.Br:
                case Code.Br_S: next = (Instruction)instruction.Operand; break;
                case Code.Ret: return calls.ToArray();
                default: throw new InvalidOperationException("unreviewed loading destruction opcode: " + instruction);
            }
            instruction = next;
        }
        throw new InvalidOperationException("loading destruction did not reach a bounded return");
    }

    private static void VerifyProductionStateAcrossWorlds(string[] destructionCalls)
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        string Extract(string file, string method) => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, file)))
            .GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == method).ToFullString();
        string boundary = """
            using System;
            using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
            namespace ONI_Together.Multiplayer.GameBridge.Native {
                public static class NativeIdentity {public static void ResetCraftViews(){}}
                public static class NativeLifecyclePatchAdapter {
            """ + Extract("NativeLifecyclePatchAdapter.cs", "ResetWorldTransientState") + """
                }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
                public static class NativeHarmonyBootstrap {
                    internal static readonly NativeLoadedWorldTerminalBarrier TerminalWorld = new();
                    private static Exception _terminalFailure;
                    private static bool _terminalPauseWarning;
            """ + Extract("Harmony/NativeHarmonyBootstrap.TerminalSimulation.cs", "ResetTerminalWorldForNativeWorldLifecycle")
                + Extract("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs", "CanonicalNativeSeedPrefix") + """
                }
            }
            """;
        string[] productionFiles =
        [
            "CanonicalElementChunkRegistration", "LoadedPrefabIdentity", "CanonicalSpawnClothesRefresh",
            "CanonicalDissolvingInputs", "CanonicalComponentLifecycle", "CanonicalSubStepWindow",
            "NativeLoadedWorldTerminalBarrier"
        ];
        var syntax = productionFiles.Select(file => CSharpSyntaxTree.ParseText(
            File.ReadAllText(Path.Combine(root, "Simulation", file + ".cs")))).ToList();
        syntax.Add(CSharpSyntaxTree.ParseText(boundary));
        syntax.Add(CSharpSyntaxTree.ParseText(Fixture));
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("NativeWorldRetirement_" + Guid.NewGuid(), syntax,
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "world lifetime fixture compilation failed: " + string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null, [destructionCalls]);
    }

    private static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types) =>
        types.SelectMany(type => new[] { type }.Concat(AllTypes(type.NestedTypes)));

    private static IEnumerable<MethodReference> Calls(MethodDefinition method) => method.Body.Instructions
        .Where(instruction => instruction.OpCode.Code is Code.Call or Code.Callvirt)
        .Select(instruction => (MethodReference)instruction.Operand);

    private static bool IsSimStart(MethodReference method) => method.DeclaringType.FullName == "Sim" && method.Name == "Start";

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
