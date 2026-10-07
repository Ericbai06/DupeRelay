using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeTerminalSimulationBarrierRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS native loaded-world terminal barrier, detached fallback and exact lease cleanup"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL native loaded-world terminal barrier: " + error); return 1; }
    }

    internal static void Verify()
    {
        string root = ModAssemblyFixture.RepositoryRoot();
        string Source(string relative) => File.ReadAllText(Path.Combine(root, "ONI_Together/Multiplayer/", relative));
        string bootstrap = Source("GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs");
        string ticks = Source("GameBridge/Native/Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        string failure = Source("GameBridge/Native/Harmony/NativeHarmonyBootstrap.FailureBoundary.cs");
        string Method(string source, string name) => CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single(x => x.Identifier.ValueText == name
                && (name != "HandleTerminate" || x.Parent is ClassDeclarationSyntax owner
                    && owner.Identifier.ValueText == "ProductionSessionActivationOwner")).ToFullString();
        string callback = Method(Source("Integration/Bootstrap/MultiplayerPersistentRoot.cs"), "HandleTransportFault");
        Require(callback.IndexOf("StopLoadedWorldAfterTerminalFailure", StringComparison.Ordinal)
            < callback.IndexOf("OnClientTransportFault", StringComparison.Ordinal), "transport latch must precede teardown observer");
        Require(callback.Contains("outcome.FaultCause, outcome.Inner", StringComparison.Ordinal), "transport cause/inner must survive into abort reason");
        string reset = Method(Source("GameBridge/Native/NativeLifecyclePatchAdapter.cs"), "ResetWorldTransientState");
        Require(reset.Contains("ResetTerminalWorldForNativeWorldLifecycle", StringComparison.Ordinal), "actual world reset must retire the latch");
        Require(Method(ticks, "CanonicalNativeSeedPrefix").Contains("ResetWorldTransientState", StringComparison.Ordinal), "Sim.Start must reset the previous native world latch");
        Require(Method(Source("GameBridge/Native/NativeLifecyclePatchAdapter.cs"), "OnCleanUpPrefix")
            .Contains("if (__instance is Game)", StringComparison.Ordinal), "world cleanup reset must be limited to Game lifecycle");
        Require(!Source("Integration/Runtime/GenerationAssemblyCoordinator.cs").Contains("ResetTerminalWorld", StringComparison.Ordinal), "session detach must not clear a loaded-world failure");
        Require(!Method(Source("Integration/Runtime/ProductionSessionActivationOwner.cs"), "HandleTerminate")
            .Contains("StopLoadedWorldAfterTerminalFailure", StringComparison.Ordinal), "voluntary termination must retain ordinary local semantics");
        Require(!bootstrap.Contains("#if DEBUG\n            EnsureTerminalWorldPaused", StringComparison.Ordinal), "terminal guard cannot depend on Debug");

        VerifyStockPause(ModAssemblyFixture.ResolveGameLibs());
        string partial = "using System; using ONI_Together.Multiplayer.GameBridge.Simulation; "
            + "using ONI_Together.Multiplayer.GameBridge.Native.Simulation; "
            + "using ONI_Together.Multiplayer.Integration.Bootstrap; "
            + "using ONI_Together.Multiplayer.Integration.Runtime; "
            + "namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony { public sealed partial class NativeHarmonyBootstrap {"
            + Method(ticks, "SimEveryTickPrefix") + Method(bootstrap, "GameUpdatePrefix")
            + Method(failure, "ContainModTerminalFailure") + "}}";
        string[] sources = {
            Source("GameBridge/Native/Simulation/NativeLoadedWorldTerminalBarrier.cs"),
            Source("GameBridge/Native/Harmony/NativeHarmonyBootstrap.TerminalSimulation.cs"),
            Source("Integration/Bootstrap/GenerationSimulationLoopBindingSlot.cs"),
            Source("Integration/Runtime/SessionRecovery.cs"),
            partial, Fixture
        };
        var compilation = CSharpCompilation.Create("TerminalWorldProbe_" + Guid.NewGuid(),
            sources.Select(s => CSharpSyntaxTree.ParseText(s)),
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Where(p => !Path.GetFileName(p).StartsWith("ONI_Together", StringComparison.Ordinal))
                .Select(p => MetadataReference.CreateFromFile(p)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        Require(result.Success, "real production barrier/prefix/loop-slot fixture did not compile: "
            + string.Join("; ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
    }

    private static void VerifyStockPause(string managed)
    {
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(managed, "Assembly-CSharp.dll"));
        var screen = game.MainModule.Types.Single(t => t.FullName == "SpeedControlScreen");
        var pause = screen.Methods.Single(m => m.Name == "Pause" && m.Parameters.Count == 2);
        Require(pause.Parameters.All(p => p.ParameterType.FullName == "System.Boolean"), "744825 native Pause signature changed");
        Require(pause.Body.Instructions.Any(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference f && f.Name == "pauseCount")
            && pause.Body.Instructions.Any(i => i.OpCode == OpCodes.Add), "native Pause must acquire its stock local hold");
        Require(!pause.Body.Instructions.Any(i => i.Operand is MethodReference m && m.Name is "TogglePause" or "SetSpeed"), "local Pause must not enter gameplay proposal or speed mutation");
        Require(game.MainModule.Types.Single(t => t.FullName == "Game").Methods.Any(m => m.Name == "SimEveryTick"), "actual native hard-stop target missing");
    }

    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
