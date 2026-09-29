using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalWorkCompletionClockRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS paired work-completion clock, real game timeout branch and worker lifetime"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL work-completion clock: " + error); return 1; }
    }

    internal static void Verify()
    {
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        TypeDefinition worker = game.MainModule.GetType("StandardWorker");
        MethodDefinition reader = worker.Methods.Single(m => m.Name == "Work");
        MethodDefinition writer = worker.Methods.Single(m => m.Name == "StartPlayingPostAnim");
        VerifyGamePair(game, worker, reader, writer);
        Type probe = CompileProduction(reader, writer);
        Invoke(probe, "CheckRewrite");

        // Execute the installed game's actual PendingCompletion IL, stopping at
        // its return. Effect calls are recorded, not replaced with a new branch.
        var oldHost = RunGameBranch(reader, () => 187.870071f, 177.770447f, false, true);
        var oldClient = RunGameBranch(reader, () => 171.569122f, 161.618866f, false, true);
        Require(oldHost.Result == 0 && oldClient.Result == 1,
            "the captured 10.099624 / 9.950256 second timeout counterexample stopped reproducing");
        Require(oldHost.Effects.SequenceEqual(new[] { "TryPlayingIdle", "CompleteWork" }), "completion effect order changed");

        object host = Invoke(probe, "Worker")!;
        object client = Invoke(probe, "Worker")!;
        Set(probe, true, true, 100f, 177.770447f); float hostStamp = Sample(probe, "Stamp", host);
        Set(probe, true, true, 100f, 161.618866f); float clientStamp = Sample(probe, "Stamp", client);
        Require(hostStamp == clientStamp && hostStamp == 100f, "paired wait origins depend on local uptime");
        foreach (float gameTime in new[] { 102.416665f, 110f, 110.033333f })
        {
            Set(probe, true, true, gameTime, 187.870071f);
            var h = RunGameBranch(reader, () => Sample(probe, "Read", host), hostStamp, false, true);
            Set(probe, true, true, gameTime, 171.569122f);
            var c = RunGameBranch(reader, () => Sample(probe, "Read", client), clientStamp, false, true);
            Require(h.Result == c.Result && h.Effects.SequenceEqual(c.Effects), "same game time completed different work branches");
            Require(h.Result == (gameTime > 110f ? 0 : 1), "strict greater-than ten-second threshold changed");
        }
        Set(probe, true, true, 100.1f, 5000f);
        Require(RunGameBranch(reader, () => Sample(probe, "Read", host), hostStamp, true, true).Result == 0,
            "animation-stop OR condition no longer completes before timeout");
        var failed = RunGameBranch(reader, () => Sample(probe, "Read", host), hostStamp, true, false);
        Require(failed.Result == 2 && failed.Effects.SequenceEqual(new[] { "TryPlayingIdle", "StopWork" }), "failed-work stop order changed");
        Require(RunGameBranch(reader, () => throw new Exception("Completing must not read the timer"), 0f, false, true, 3).Result == 0,
            "the no-wait Completing state acquired a timer dependency");
        VerifyDomainsAndLifetime(probe);
        VerifyBootstrap();
    }

    private static void VerifyGamePair(AssemblyDefinition game, TypeDefinition worker, MethodDefinition reader, MethodDefinition writer)
    {
        foreach (MethodDefinition method in new[] { reader, writer })
            Require(Calls(method).Count(IsUnityTime) == 1, method.Name + " must have exactly one reviewed Unity time read");
        Require(worker.Methods.Where(m => m.HasBody && Calls(m).Any(IsUnityTime)).Select(m => m.Name)
            .OrderBy(n => n).SequenceEqual(new[] { "StartPlayingPostAnim", "Work" }), "another worker timer needs review");
        foreach (string field in new[] { "state", "workPendingCompletionTime" })
            Require(worker.Fields.Single(f => f.Name == field).CustomAttributes.All(a => a.AttributeType.Name != "Serialize"),
                "a runtime wait is now serialized across world reconstruction");
        MethodDefinition init = worker.Methods.Single(m => m.Name == "OnPrefabInit");
        Instruction setIdle = init.Body.Instructions.Single(i => i.OpCode.Code == Code.Stfld && i.Operand is FieldReference f && f.Name == "state");
        Require(setIdle.Previous.OpCode.Code == Code.Ldc_I4_0, "new workers no longer start Idle");
        MethodDefinition[] pendingWriters = worker.Methods.Where(m => m.HasBody && m.Body.Instructions.Any(i =>
            i.OpCode.Code == Code.Stfld && i.Operand is FieldReference f && f.Name == "state" && i.Previous.OpCode.Code == Code.Ldc_I4_2)).ToArray();
        Require(pendingWriters.Length == 1 && pendingWriters[0] == writer, "PendingCompletion has an entry without the paired stamp");
        TypeDefinition[] direct = game.MainModule.Types.Where(t => t.BaseType?.FullName == "WorkerBase").ToArray();
        Require(direct.Length == 1 && direct[0] == worker, "another concrete WorkerBase implementation needs coverage review");
        TypeDefinition remote = game.MainModule.GetType("RemoteWorker");
        Require(remote.BaseType.FullName == "StandardWorker" && remote.Methods.All(m => m.Name is not "Work" and not "StartPlayingPostAnim"),
            "RemoteWorker bypasses the shared completion timer");
        // Two concrete workables with different completion conditions reach the
        // same generic WorkChore -> ToggleWork -> WorkerBase.Work dispatch.
        foreach (string type in new[] { "ManualGenerator", "Diggable" })
        {
            TypeDefinition workable = game.MainModule.GetType(type);
            Require(workable.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions).Any(i =>
                i.Operand is MethodReference m && m.DeclaringType is GenericInstanceType generic
                && generic.ElementType.Name == "WorkChore`1" && generic.GenericArguments.Any(a => a.Name == type)),
                type + " no longer uses the common WorkChore path");
        }
        TypeDefinition machine = game.MainModule.Types.Single(t => t.Name == "GameStateMachine`4");
        MethodDefinition[] workDelegates = AllTypes(machine).SelectMany(t => t.Methods)
            .Where(m => m.HasBody && Calls(m).Any(c => c.DeclaringType.FullName == "WorkerBase" && c.Name == "Work")).ToArray();
        Require(workDelegates.Any(m => m.Name.Contains("ToggleWork", StringComparison.Ordinal)), "shared ToggleWork delegate no longer dispatches WorkerBase.Work");
    }

    private static void VerifyDomainsAndLifetime(Type probe)
    {
        object solo = Invoke(probe, "Worker")!;
        Set(probe, false, false, 0f, 40f);
        Require(Sample(probe, "Stamp", solo) == 40f, "single-player stamp requires or substitutes game time");
        Set(probe, true, true, 4000f, 45f);
        Require(Sample(probe, "Read", solo) == 45f, "session activation mixed the units of an existing local wait");
        Sample(probe, "Stamp", solo);
        Set(probe, false, true, 4001f, 10000f);
        Require(Sample(probe, "Read", solo) == 4001f, "session deactivation mixed the units of an existing game wait");
        Sample(probe, "Stamp", solo);
        Require(Sample(probe, "Read", solo) == 10000f, "a new single-player wait retained the previous wait's game domain");
        object fresh = Invoke(probe, "Worker")!;
        Throws(() => Sample(probe, "Read", fresh), "unstamped wait silently fell back to a local clock");
        Set(probe, true, false, 0f, 60f);
        Throws(() => Sample(probe, "Stamp", fresh), "canonical wait accepted a missing game clock");
        Throws(() => Sample(probe, "Read", fresh), "failed stamp created a live domain");
        // Failure before timestamp return leaves a preceding timer/domain intact.
        Throws(() => Sample(probe, "Stamp", solo), "missing clock unexpectedly succeeded");
        Require(Sample(probe, "Read", solo) == 60f, "failed stamp replaced the preceding wait's domain");
        Set(probe, true, true, 20f, 70f); Sample(probe, "Stamp", fresh);
        Set(probe, false, false, 0f, 71f);
        Throws(() => Sample(probe, "Read", fresh), "canonical timer silently switched to local time when its world vanished");
        Set(probe, false, false, 0f, 80f);
        var weak = (WeakReference)Invoke(probe, "MakeWeak")!;
        for (int i = 0; i < 3 && weak.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        Require(!weak.IsAlive, "clock-domain table keeps a retired worker alive");
        Throws(() => Sample(probe, "Read", Invoke(probe, "Worker")!), "a fresh worker inherited an old world's wait domain");
    }

    private static (int Result, string[] Effects) RunGameBranch(MethodDefinition method, Func<float> now,
        float stamp, bool stopped, bool success, int state = 2)
    {
        var stack = new Stack<object>(); var locals = new Dictionary<int, object>(); var effects = new List<string>();
        Instruction? instruction = method.Body.Instructions[0];
        for (int step = 0; step < 100 && instruction != null; step++)
        {
            Instruction? next = instruction.Next;
            switch (instruction.OpCode.Code)
            {
                case Code.Ldarg_0: stack.Push("worker"); break;
                case Code.Ldc_I4_0: stack.Push(0); break;
                case Code.Ldc_I4_1: stack.Push(1); break;
                case Code.Ldc_I4_2: stack.Push(2); break;
                case Code.Ldc_I4_3: stack.Push(3); break;
                case Code.Ldc_R4: stack.Push((float)instruction.Operand); break;
                case Code.Ldfld:
                    stack.Pop(); stack.Push(((FieldReference)instruction.Operand).Name switch {
                        "state" => state, "workPendingCompletionTime" => stamp,
                        "successFullyCompleted" => success ? 1 : 0,
                        var other => throw new InvalidOperationException("Unreviewed field " + other) }); break;
                case Code.Sub: { float right = Convert.ToSingle(stack.Pop()); stack.Push(Convert.ToSingle(stack.Pop()) - right); break; }
                case Code.Cgt: { float right = Convert.ToSingle(stack.Pop()); stack.Push(Convert.ToSingle(stack.Pop()) > right ? 1 : 0); break; }
                case Code.Stloc_1: locals[1] = stack.Pop(); break;
                case Code.Ldloc_1: stack.Push(locals[1]); break;
                case Code.Or: stack.Push(Convert.ToInt32(stack.Pop()) | Convert.ToInt32(stack.Pop())); break;
                case Code.Bne_Un_S: if (Convert.ToInt32(stack.Pop()) != Convert.ToInt32(stack.Pop())) next = (Instruction)instruction.Operand; break;
                case Code.Brfalse_S: if (Convert.ToInt32(stack.Pop()) == 0) next = (Instruction)instruction.Operand; break;
                case Code.Call:
                case Code.Callvirt:
                    var called = (MethodReference)instruction.Operand;
                    if (IsUnityTime(called)) stack.Push(now());
                    else if (called.Name == "GetComponent") { stack.Pop(); stack.Push("controller"); }
                    else if (called.Name == "IsStopped") { stack.Pop(); stack.Push(stopped ? 1 : 0); }
                    else if (called.Name is "TryPlayingIdle" or "CompleteWork" or "StopWork") { stack.Pop(); effects.Add(called.Name); }
                    else throw new InvalidOperationException("Unreviewed work effect " + called.FullName);
                    break;
                case Code.Ret: return (Convert.ToInt32(stack.Pop()), effects.ToArray());
                default: throw new InvalidOperationException("Unreviewed work branch instruction " + instruction);
            }
            instruction = next;
        }
        throw new InvalidOperationException("Work branch did not return within its reviewed instruction bound");
    }

    private static Type CompileProduction(MethodDefinition reader, MethodDefinition writer)
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        string fixture = Fixture.Replace("READER_BODY", InstructionSource(reader), StringComparison.Ordinal)
            .Replace("WRITER_BODY", InstructionSource(writer), StringComparison.Ordinal);
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("WorkerClock_" + Guid.NewGuid(),
            new[] { "Simulation/CanonicalWallClock.cs", "Simulation/CanonicalWorkCompletionClock.cs", "Harmony/NativeWorkCompletionClockPatch.cs" }
                .Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, file))))
                .Append(CSharpSyntaxTree.ParseText(fixture)),
            trusted.Select(path => MetadataReference.CreateFromFile(path)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream(); var result = compilation.Emit(output);
        Require(result.Success, "production worker-clock fixture failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(output.ToArray()).GetType("Probe")!;
    }

    private static string InstructionSource(MethodDefinition method)
    {
        var text = new StringBuilder();
        foreach (Instruction instruction in method.Body.Instructions)
        {
            string operand = instruction.Operand switch {
                MethodReference m when IsUnityTime(m) => "TimeGetter",
                FieldReference f when f.DeclaringType.Name == "StandardWorker" && f.Name == "workPendingCompletionTime" => "StampField",
                float f => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "f",
                null => "null",
                _ => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(instruction.Operand.ToString()!, true)
            };
            text.Append("body.Add(new CodeInstruction(OpCodes.").Append(instruction.OpCode.Code).Append(", ").Append(operand).AppendLine("));");
        }
        return text.ToString();
    }

    private static void VerifyBootstrap()
    {
        using var built = AssemblyDefinition.ReadAssembly(new MemoryStream(ModAssemblyFixture.Load().PeImage));
        int calls = built.MainModule.Types.SelectMany(AllTypes).SelectMany(t => t.Methods).Where(m => m.HasBody)
            .SelectMany(Calls).Count(m => m.DeclaringType.Name == "NativeWorkCompletionClockPatch" && m.Name == "Install");
        Require(calls == 1, "paired worker clock must be installed exactly once by production bootstrap");
    }

    private static IEnumerable<TypeDefinition> AllTypes(TypeDefinition type) => new[] { type }.Concat(type.NestedTypes.SelectMany(AllTypes));
    private static IEnumerable<MethodReference> Calls(MethodDefinition method) => method.Body.Instructions.Where(i => i.OpCode.Code is Code.Call or Code.Callvirt).Select(i => (MethodReference)i.Operand);
    private static bool IsUnityTime(MethodReference method) => method.DeclaringType.FullName == "UnityEngine.Time" && method.Name == "get_time";
    private static object? Invoke(Type probe, string name, params object[] args) => probe.GetMethod(name)!.Invoke(null, args);
    private static float Sample(Type probe, string method, object worker) => (float)Invoke(probe, method, worker)!;
    private static void Set(Type probe, bool session, bool game, float time, float unity) => Invoke(probe, "Set", session, game, time, unity);
    private static void Throws(Action action, string message)
    {
        try { action(); }
        catch (TargetInvocationException error) when (error.InnerException is InvalidOperationException) { return; }
        throw new InvalidOperationException(message);
    }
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
        namespace UnityEngine { public static class Time { public static float Value; public static float time => Value; } }
        public class GameClock { public static GameClock Instance; public float Value; public float GetTime() => Value; }
        public class StandardWorker { public float workPendingCompletionTime; public void Work(float dt) {} private void StartPlayingPostAnim() {} }
        namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation { public static class CanonicalSessionWindow { public static bool IsOpen; } }
        namespace HarmonyLib {
            public sealed class CodeInstruction {
                public OpCode opcode; public object operand; public List<int> labels = new(); public List<int> blocks = new();
                public CodeInstruction(OpCode code, object value=null) { opcode=code; operand=value; }
                public bool Calls(MethodInfo method) => opcode == OpCodes.Call && Equals(operand,method);
            }
            public static class AccessTools {
                public static MethodInfo DeclaredMethod(Type type,string name,Type[] args) => type.GetMethod(name,BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly,null,args,null);
                public static MethodInfo Method(Type type,string name) => type.GetMethod(name,BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
                public static FieldInfo Field(Type type,string name) => type.GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                public static MethodInfo PropertyGetter(Type type,string name) => type.GetProperty(name,BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).GetMethod;
            }
            public sealed class HarmonyMethod { public HarmonyMethod(MethodInfo method) {} }
            public sealed class Harmony { public List<MethodInfo> Patched=new(); public void Patch(MethodInfo method,HarmonyMethod transpiler) { Patched.Add(method); } }
            public static class PatchProcessor { public static List<CodeInstruction> GetOriginalInstructions(MethodInfo method) => Probe.Body(method.Name == "StartPlayingPostAnim"); }
        }
        public static class Probe {
            static readonly MethodInfo TimeGetter=AccessTools.PropertyGetter(typeof(UnityEngine.Time),"time");
            static readonly FieldInfo StampField=AccessTools.Field(typeof(StandardWorker),"workPendingCompletionTime");
            static void Check(bool value,string reason) { if(!value)throw new Exception(reason); }
            public static object Worker() => new StandardWorker();
            public static void Set(bool session,bool present,float game,float unity) {
                CanonicalSessionWindow.IsOpen=session; GameClock.Instance=present ? new GameClock {Value=game} : null; UnityEngine.Time.Value=unity;
            }
            public static float Stamp(object worker) => CanonicalWorkCompletionClock.Stamp((StandardWorker)worker);
            public static float Read(object worker) => CanonicalWorkCompletionClock.Read((StandardWorker)worker);
            [MethodImpl(MethodImplOptions.NoInlining)] public static WeakReference MakeWeak() { var worker=new StandardWorker(); Stamp(worker); return new WeakReference(worker); }
            public static List<CodeInstruction> Body(bool writer) {
                var body=new List<CodeInstruction>();
                if(writer) { WRITER_BODY } else { READER_BODY }
                return body;
            }
            public static void CheckRewrite() {
                var harmony=new HarmonyLib.Harmony(); NativeWorkCompletionClockPatch.Install(harmony);
                Check(harmony.Patched.Select(m=>m.Name).SequenceEqual(new[]{"StartPlayingPostAnim","Work"}),"timer pair installation order changed");
                foreach(bool writer in new[]{true,false}) {
                    var method=AccessTools.DeclaredMethod(typeof(StandardWorker),writer?"StartPlayingPostAnim":"Work",writer?Type.EmptyTypes:new[]{typeof(float)});
                    var body=Body(writer); int clock=body.FindIndex(i=>i.Calls(TimeGetter));
                    body[clock].labels.Add(37); body[clock].blocks.Add(41);
                    var replacement=AccessTools.Method(typeof(CanonicalWorkCompletionClock),writer?"Stamp":"Read");
                    var rewritten=NativeWorkCompletionClockPatch.Transpiler(body,method).ToArray();
                    Check(rewritten.Length==body.Count+1 && rewritten.Count(i=>i.Calls(TimeGetter))==0 && rewritten.Count(i=>i.Calls(replacement))==1,"real game body was not rewritten exactly once");
                    Check(rewritten[clock].opcode==OpCodes.Ldarg_0 && rewritten[clock].labels.SequenceEqual(new[]{37}) && rewritten[clock].blocks.SequenceEqual(new[]{41}),"branch/exception metadata was lost");
                    for(int i=0;i<body.Count;i++) if(i!=clock) Check(ReferenceEquals(body[i],rewritten[i<clock?i:i+1]),"non-clock game instruction changed");
                    var malformed=Body(writer);malformed.RemoveAt(clock);bool refused=false;
                    try { NativeWorkCompletionClockPatch.Transpiler(malformed,method).ToArray(); } catch(InvalidOperationException) {refused=true;}
                    Check(refused,"missing clock substitution was accepted");
                    malformed=Body(writer);malformed.Add(new CodeInstruction(OpCodes.Call,TimeGetter));refused=false;
                    try { NativeWorkCompletionClockPatch.Transpiler(malformed,method).ToArray(); } catch(InvalidOperationException) {refused=true;}
                    Check(refused,"unreviewed extra clock read was accepted");
                }
            }
        }
        """;
}
