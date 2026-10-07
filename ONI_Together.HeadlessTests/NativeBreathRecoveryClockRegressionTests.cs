using System.Reflection;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;

internal static class NativeBreathRecoveryClockRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS native breath recovery dual registration, canonical cadence, unchanged Enter/local/load, exact native IL and terminal hold"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL breath recovery clock: " + error); return 1; }
    }

    internal static void Verify()
    {
        using var resolver = GameAssemblyResolver.Install();
        VerifyNativeAndBehavior();
    }

    private static void VerifyNativeAndBehavior()
    {
        string libs = ModAssemblyFixture.ResolveGameLibs();
        Assembly game = Assembly.LoadFrom(Path.Combine(libs, "Assembly-CSharp.dll"));
        Assembly mod = Assembly.Load(ModAssemblyFixture.Load().PeImage);
        Type native = game.GetType("BreathMonitor", true)!;
        MethodInfo initialize = native.GetMethods().Single(method => method.Name == "InitializeStates");
        Type helper = mod.GetType("ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeBreathRecoveryClockPatch", true)!;
        var original = PatchProcessor.GetOriginalInstructions(initialize).ToList();
        helper.GetMethod("Validate", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [initialize, original]);
        var replaced = ((IEnumerable<CodeInstruction>)helper.GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [original, initialize])!).ToList();
        Check(replaced.Count(instruction => instruction.operand is MethodInfo method && method.DeclaringType == helper && method.Name == "Register") == 1,
            "actual 744825 exactly one periodic registration must be replaced");
        Check(replaced.Count == original.Count && replaced.Zip(original).Count(pair => pair.First.opcode != pair.Second.opcode || !Equals(pair.First.operand, pair.Second.operand)) == 1,
            "actual native Enter and every other original instruction must remain unchanged");
        int index = original.FindIndex(instruction => instruction.opcode == System.Reflection.Emit.OpCodes.Callvirt && instruction.operand is MethodInfo method && method.Name == "Update");
        var bad = original.Select(instruction => new CodeInstruction(instruction)).ToList();
        bad[index - 1] = new CodeInstruction(System.Reflection.Emit.OpCodes.Ldc_I4_0);
        bool rejected = false;
        try { helper.GetMethod("Validate", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [initialize, bad]); }
        catch (TargetInvocationException error) when (error.InnerException is InvalidOperationException) { rejected = true; }
        Check(rejected, "changed native periodic shape must fail closed");
        using var built = AssemblyDefinition.ReadAssembly(new MemoryStream(ModAssemblyFixture.Load().PeImage));
        int installs = built.MainModule.Types.SelectMany(AllTypes).SelectMany(type => type.Methods).Where(method => method.HasBody)
            .SelectMany(method => method.Body.Instructions).Count(instruction => instruction.Operand is MethodReference called
                && called.DeclaringType.Name == "NativeBreathRecoveryClockPatch" && called.Name == "Install");
        Check(installs == 1, "runtime bootstrap must install this target exactly once");
        string source = File.ReadAllText(Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native/Harmony/NativeBreathRecoveryClockPatch.cs"));
        Check(!source.Contains("RunQuery(") && !source.Contains("GetRecoverCell(") && !source.Contains("Time."), "must reuse original callback and scheduler rather than query or wall time");
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => !Path.GetFileName(path).StartsWith("ONI_Together", StringComparison.Ordinal)).Append(typeof(HarmonyLib.Harmony).Assembly.Location)
            .Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("BreathRecovery_" + Guid.NewGuid(),
            new[] { source, Fixture }.Select(text => CSharpSyntaxTree.ParseText(text)), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream(); var result = compilation.Emit(image);
        Check(result.Success, string.Join("\n", result.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(image.ToArray()).GetType("Probe", true)!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null) { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
    }

    private static IEnumerable<TypeDefinition> AllTypes(TypeDefinition type)
        => new[] { type }.Concat(type.NestedTypes.SelectMany(AllTypes));
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

    private const string Fixture = """
using System;
using System.Collections.Generic;
using System.Reflection;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
public enum UpdateRate { RENDER_1000ms=8, SIM_1000ms=3 }
public interface IStateMachineTarget { }
public class StateMachine { public class BaseState { } }
public class GameStateMachine<T,U,V,W> {
 public class State : StateMachine.BaseState {
  public List<(Action<U,float> action,UpdateRate rate,bool balanced)> callbacks=new(); public bool active;
  public State Update(Action<U,float> callback,UpdateRate rate,bool balanced){callbacks.Add((callback,rate,balanced));return this;}
  public void Dispatch(U actor,UpdateRate rate,float dt){if(active)foreach(var entry in callbacks)if(entry.rate==rate)entry.action(actor,dt);}
 }
}
public class BreathMonitor : GameStateMachine<BreathMonitor,BreathMonitor.Instance,IStateMachineTarget,object> {
 public class Instance {public int Queries,Cache,RandomDraws; public float LastDt; public bool CanRecover=true; public Exception Failure;}
 public static Action<Instance,float> Periodic => UpdateRecoverBreathCell;
 public static void Enter(Instance smi)=>UpdateRecoverBreathCell(smi);
 private static void UpdateRecoverBreathCell(Instance smi,float dt){smi.LastDt=dt;UpdateRecoverBreathCell(smi);}
 private static void UpdateRecoverBreathCell(Instance smi){if(!smi.CanRecover)return;if(smi.Failure!=null)throw smi.Failure;smi.Queries++;smi.RandomDraws++;smi.Cache=100+smi.Queries;}
 public void InitializeStates(out StateMachine.BaseState state){state=null;}
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
 internal static class CanonicalSessionWindow {internal static bool IsOpen;}
 internal static class CanonicalSubStepWindow {internal static bool IsDriving;}
}
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
 public class NativeHarmonyBootstrap {internal static bool Terminal;internal static bool IsExecutingCanonicalTick;internal static bool TerminalWorldBlocksSimulation()=>Terminal;}
}
public static class Probe {
 static void Assert(bool value,string message){if(!value)throw new Exception(message);}
 public static void Run(){
  var state=new BreathMonitor.State();var actor=new BreathMonitor.Instance();
  var returned=NativeBreathRecoveryClockPatch.Register(state,BreathMonitor.Periodic,UpdateRate.RENDER_1000ms,true);
  Assert(ReferenceEquals(returned,state)&&state.callbacks.Count==2&&state.callbacks[0].rate==UpdateRate.RENDER_1000ms&&state.callbacks[1].rate==UpdateRate.SIM_1000ms&&state.callbacks.TrueForAll(x=>x.balanced),"dual native registrations/identity/load balance");
  state.active=true;BreathMonitor.Enter(actor);Assert(actor.Queries==1,"original Enter initializes once");
  state.Dispatch(actor,UpdateRate.RENDER_1000ms,.73f);state.Dispatch(actor,UpdateRate.SIM_1000ms,1f);
  Assert(actor.Queries==2&&actor.LastDt==.73f,"local Render keeps original dt; SIM inert");
  CanonicalSessionWindow.IsOpen=true;
  for(int frame=0;frame<200;frame++)state.Dispatch(actor,UpdateRate.RENDER_1000ms,.011f);
  Assert(actor.Queries==2,"paused multiplayer render cannot mutate cache");
  BreathMonitor.Enter(actor);Assert(actor.Queries==3,"load/state Enter original once even in session");
  int before=actor.Queries;bool badScope=false;
  try{state.Dispatch(actor,UpdateRate.SIM_1000ms,1f);}catch(InvalidOperationException){badScope=true;}
  Assert(badScope&&actor.Queries==before,"out of canonical callback scope rejected before query");
  CanonicalSubStepWindow.IsDriving=false;NativeHarmonyBootstrap.IsExecutingCanonicalTick=true;
  state.Dispatch(actor,UpdateRate.SIM_1000ms,1f);state.Dispatch(actor,UpdateRate.RENDER_1000ms,1f);
  Assert(actor.Queries==before+1&&actor.LastDt==1f&&actor.RandomDraws==actor.Queries,"original SIM bucket executes after driver scope closes, native lease still active, same callback/dt once");
  state.active=false;state.Dispatch(actor,UpdateRate.SIM_1000ms,1f);Assert(actor.Queries==before+1,"state exit stops both native subscriptions");
  state.active=true;actor.CanRecover=false;state.Dispatch(actor,UpdateRate.SIM_1000ms,1f);Assert(actor.Queries==before+1,"original callback guard retained");actor.CanRecover=true;
  var failure=new Exception("original SafetyQuery failure");actor.Failure=failure;Exception seen=null;
  try{state.Dispatch(actor,UpdateRate.SIM_1000ms,1f);}catch(Exception e){seen=e;}Assert(ReferenceEquals(seen,failure),"original exception unchanged");actor.Failure=null;
  NativeHarmonyBootstrap.Terminal=true;CanonicalSessionWindow.IsOpen=false;CanonicalSubStepWindow.IsDriving=false;NativeHarmonyBootstrap.IsExecutingCanonicalTick=false;
  state.Dispatch(actor,UpdateRate.RENDER_1000ms,1f);CanonicalSessionWindow.IsOpen=true;state.Dispatch(actor,UpdateRate.SIM_1000ms,1f);
  Assert(actor.Queries==before+1,"sticky terminal blocks callbacks after detach and in session");
  NativeHarmonyBootstrap.Terminal=false;CanonicalSessionWindow.IsOpen=false;state.Dispatch(actor,UpdateRate.RENDER_1000ms,.9f);
  Assert(actor.Queries==before+2&&actor.LastDt==.9f,"world cleanup restores local periodic behavior without re-registering definition");
  CanonicalSessionWindow.IsOpen=true;CanonicalSubStepWindow.IsDriving=false;NativeHarmonyBootstrap.IsExecutingCanonicalTick=true;state.Dispatch(actor,UpdateRate.SIM_1000ms,1f);
  Assert(actor.Queries==before+3,"same menu-created definition works after reconnect");
  var loaded=new BreathMonitor.Instance {Cache=884};BreathMonitor.Enter(loaded);state.Dispatch(loaded,UpdateRate.SIM_1000ms,1f);
  Assert(loaded.Queries==2&&loaded.Cache==102,"native restored instance follows Enter plus one scheduled callback, no custom cache recovery");
  bool rejected=false;try{NativeBreathRecoveryClockPatch.Register(new BreathMonitor.State(),BreathMonitor.Periodic,UpdateRate.SIM_1000ms,true);}catch(InvalidOperationException){rejected=true;}Assert(rejected,"unexpected registration rejected");
 }
}
""";
}
