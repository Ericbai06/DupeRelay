using System.Reflection;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalUtilityInputsRegressionTests
{
    internal static void Verify()
    {
        using GameAssemblyResolver resolver = GameAssemblyResolver.Install();
        VerifyCore();
    }

    private static void VerifyCore()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        string Read(string file) => File.ReadAllText(Path.Combine(root, file));
        var tick = CSharpSyntaxTree.ParseText(Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs")).GetRoot();
        string Method(string name) => tick.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name).ToString();
        string entry = Method("SimEveryTickPrefix");
        Require(entry.IndexOf("SeedCanonicalRandom(NativeFrameSubStep)", StringComparison.Ordinal)
            < entry.IndexOf("DriveCanonicalUtilityInputs(dt)", StringComparison.Ordinal)
            && entry.IndexOf("DriveCanonicalUtilityInputs(dt)", StringComparison.Ordinal)
            < entry.IndexOf("DriveCanonicalCellChanges()", StringComparison.Ordinal), "world inputs must precede cell dispatch on the seeded tick");
        string fixture = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Reflection;
            using System.Runtime.CompilerServices;
            using System.Reflection.Emit;
            using HarmonyLib;
            using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
            public class FlowUtilityNetwork { }
            public class Vent { }
            public class SolidConduit { }
            public class UtilityNetworkManager<N,T> {
                public int Calls; public bool Fail;
                [MethodImpl(MethodImplOptions.NoInlining)] public void Update(){if(Fail)throw new ApplicationException("network failure");Calls++;}
            }
            public class SpeedControlScreen {public static SpeedControlScreen Instance=new();public bool IsPaused{get;set;}}
            public class CircuitManager {
                public int Calls;
                [MethodImpl(MethodImplOptions.NoInlining)] public void RenderEveryTick(float dt){if(ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyBootstrap.CanonicalWorldInputPrefix())Calls++;}
            }
            public class LogicCircuitManager {
                public int Ticks;float elapsed;public static Action<LogicCircuitManager,float> PatchedRefresh;
                [MethodImpl(MethodImplOptions.NoInlining)] public void RenderEveryTick(float dt){if(ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyBootstrap.CanonicalWorldInputPrefix())PatchedRefresh(this,dt);}
                [MethodImpl(MethodImplOptions.NoInlining)] private void Refresh(float dt){
                    if(!SpeedControlScreen.Instance.IsPaused){elapsed+=dt;while(elapsed>0.1f){elapsed-=0.1f;Ticks++;}}
                }
            }
            public class SolidConduitFlow {
                public int Calls;
                [MethodImpl(MethodImplOptions.NoInlining)] public void RenderEveryTick(float dt){if(ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyBootstrap.CanonicalWorldInputPrefix())Calls++;}
            }
            public class Game {
                public static Game Instance;
                public UtilityNetworkManager<FlowUtilityNetwork,Vent> gasConduitSystem=new(),liquidConduitSystem=new();
                public UtilityNetworkManager<FlowUtilityNetwork,SolidConduit> solidConduitSystem=new();
                public CircuitManager circuitManager=new();public LogicCircuitManager logicCircuitManager=new();public SolidConduitFlow solidConduitFlow=new();
                [MethodImpl(MethodImplOptions.NoInlining)] public void Update(){
                    gasConduitSystem.Update();liquidConduitSystem.Update();solidConduitSystem.Update();
                    circuitManager.RenderEveryTick(0.3f);logicCircuitManager.RenderEveryTick(0.3f);solidConduitFlow.RenderEveryTick(0.3f);
                }
                [MethodImpl(MethodImplOptions.NoInlining)] public void LateUpdate(){
                    gasConduitSystem.Update();liquidConduitSystem.Update();solidConduitSystem.Update();
                }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
                public class Runtime {public Simulation Simulation=new();}
                public class Simulation {public bool IsExecutingCanonicalTick;}
                public static class CanonicalSessionWindow {public static bool IsOpen;}
                public static class CanonicalSubStepWindow {public static bool IsDriving;public static void Open()=>IsDriving=true;public static void Close()=>IsDriving=false;}
                public static class NativeHarmonyBootstrap {
                    static Runtime _runtime=new();
                    static Action<Game> Render,Late;
            """ + Method("CanonicalWorldInputPrefix") + Method("CanonicalLogicIsPaused") + Method("DriveCanonicalUtilityInputs") + """
                    static void Check(bool value){if(!value)throw new Exception("utility input regression failed");}
                    static string RunSchedule(int renders,bool localPause) {
                        Game.Instance=new Game();CanonicalSessionWindow.IsOpen=true;SpeedControlScreen.Instance.IsPaused=localPause;
                        for(int tick=0;tick<40;tick++) {
                            for(int frame=0;frame<renders;frame++){Render(Game.Instance);Late(Game.Instance);}
                            _runtime.Simulation.IsExecutingCanonicalTick=true;
                            try{DriveCanonicalUtilityInputs(0.05f);}finally{_runtime.Simulation.IsExecutingCanonicalTick=false;}
                            Check(!CanonicalSubStepWindow.IsDriving);
                        }
                        var g=Game.Instance;
                        Check(g.gasConduitSystem.Calls==40 && g.liquidConduitSystem.Calls==40 && g.solidConduitSystem.Calls==40);
                        Check(g.circuitManager.Calls==40 && g.solidConduitFlow.Calls==40 && g.logicCircuitManager.Ticks>0);
                        return g.logicCircuitManager.Ticks.ToString();
                    }
                    // Execute the rewritten IL directly. The game's Mono-only
                    // Harmony emitter calls MarkSequencePoint, removed from .NET 8.
                    static Delegate Emit(MethodInfo original,IEnumerable<CodeInstruction> instructions,Type delegateType,params Type[] parameters) {
                        var method=new DynamicMethod("rewritten_"+original.Name,typeof(void),parameters,typeof(Game).Module,true);
                        var il=method.GetILGenerator();
                        var locals=original.GetMethodBody().LocalVariables.Select(local=>il.DeclareLocal(local.LocalType,local.IsPinned)).ToArray();
                        var labels=new Dictionary<Label,Label>();
                        Label Map(Label value){if(!labels.TryGetValue(value,out var target)){target=il.DefineLabel();labels[value]=target;}return target;}
                        foreach(var instruction in instructions) {
                            foreach(var label in instruction.labels)il.MarkLabel(Map(label));
                            var op=instruction.opcode;object value=instruction.operand;
                            if(value==null)il.Emit(op);
                            else if(value is Label label)il.Emit(op,Map(label));
                            else if(value is Label[] many)il.Emit(op,many.Select(Map).ToArray());
                            else if(value is FieldInfo field)il.Emit(op,field);
                            else if(value is MethodInfo call)il.Emit(op,call);
                            else if(value is ConstructorInfo ctor)il.Emit(op,ctor);
                            else if(value is LocalBuilder local)il.Emit(op,locals[local.LocalIndex]);
                            else if(value is int integer){if(op.OperandType==OperandType.ShortInlineVar)il.Emit(op,(byte)integer);else if(op.OperandType==OperandType.InlineVar)il.Emit(op,(short)integer);else il.Emit(op,integer);}
                            else if(value is byte small)il.Emit(op,small);
                            else if(value is sbyte signed)il.Emit(op,signed);
                            else if(value is short index)il.Emit(op,index);
                            else if(value is float real)il.Emit(op,real);
                            else if(value is double precise)il.Emit(op,precise);
                            else if(value is string text)il.Emit(op,text);
                            else if(value is Type type)il.Emit(op,type);
                            else throw new Exception("unsupported fixture IL operand "+value.GetType());
                        }
                        return method.CreateDelegate(delegateType);
                    }
                    public static void Run() {
                        MethodInfo update=NativeUtilityUpdateCallsites.TargetMethod(AccessTools.Method(typeof(Game),"Update"));
                        MethodInfo late=NativeUtilityUpdateCallsites.TargetMethod(AccessTools.Method(typeof(Game),"LateUpdate"));
                        Render=(Action<Game>)Emit(update,NativeUtilityUpdateCallsites.Transpiler(PatchProcessor.GetOriginalInstructions(update)),typeof(Action<Game>),typeof(Game));
                        Late=(Action<Game>)Emit(late,NativeUtilityUpdateCallsites.Transpiler(PatchProcessor.GetOriginalInstructions(late)),typeof(Action<Game>),typeof(Game));
                        MethodInfo refresh=NativeLogicPauseReadPatch.TargetMethod(AccessTools.Method(typeof(LogicCircuitManager),"Refresh"));
                        LogicCircuitManager.PatchedRefresh=(Action<LogicCircuitManager,float>)Emit(refresh,
                            NativeLogicPauseReadPatch.Transpiler(PatchProcessor.GetOriginalInstructions(refresh)),typeof(Action<LogicCircuitManager,float>),typeof(LogicCircuitManager),typeof(float));
                            Check(RunSchedule(0,false)==RunSchedule(9,true));
                            Check(RunSchedule(1,false)==RunSchedule(23,false));
                            // The generic body is never patched; callers outside the two render methods retain it.
                            int before=Game.Instance.gasConduitSystem.Calls;Game.Instance.gasConduitSystem.Update();
                            Check(Game.Instance.gasConduitSystem.Calls==before+1);
                            CanonicalSessionWindow.IsOpen=false;Render(Game.Instance);Late(Game.Instance);
                            Check(Game.Instance.gasConduitSystem.Calls==before+3);
                            SpeedControlScreen.Instance.IsPaused=true;before=Game.Instance.logicCircuitManager.Ticks;
                            Game.Instance.logicCircuitManager.RenderEveryTick(1f);Check(Game.Instance.logicCircuitManager.Ticks==before);
                            Game.Instance.gasConduitSystem.Fail=true;
                            try{DriveCanonicalUtilityInputs(0.05f);throw new Exception("missing callback failure");}
                            catch(ApplicationException){Check(!CanonicalSubStepWindow.IsDriving);}
                    }
                }
            }
            """;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var references = trusted.Append(typeof(Harmony).Assembly.Location).Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("UtilityInputs_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(Read("Harmony/NativeUtilityUpdateCallsites.cs")),
                CSharpSyntaxTree.ParseText(Read("Harmony/NativeLogicPauseReadPatch.cs")),
                CSharpSyntaxTree.ParseText(Read("Simulation/CanonicalGameplayPause.cs")), CSharpSyntaxTree.ParseText(fixture)],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        Require(result.Success, string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyBootstrap")!
            .GetMethod("Run")!.Invoke(null, null);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
