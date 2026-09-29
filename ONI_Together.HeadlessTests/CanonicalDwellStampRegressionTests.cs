using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Runs the canonical dwell record against a stand-in state machine, so that
/// how a stamp was taken -- and whether a record survives a world load -- are
/// executed facts rather than read ones.
/// </summary>
/// <remarks>
/// The join point closed the calorie half of its acceptance criterion and left
/// dwell differing on 20 of 35 navigators, no longer as one shared constant but
/// as small scattered differences in both directions. The obvious suspect is
/// the population the entry stamp cannot reach:
/// <c>StateMachine&lt;,,,&gt;.Parameter&lt;T&gt;.Transition.Register</c> is on
/// a generic declaring type and does not call base, and a state with no
/// transitions at all registers nothing either -- both fall back to a stamp
/// taken whenever something first read them, which is not an instant the two
/// peers share.
///
/// Suspecting it is not measuring it. What this suite pins is the instrument:
/// that the marker says Entry exactly when the Register postfix wrote the
/// stamp, Lazy exactly when a read did, and None when there is nothing to
/// report -- and that reading it changes nothing. The census row carries the
/// two counts per navigator, so one paired sample on the rig says whether the
/// navigators whose dwell differs are exactly the lazily-stamped ones.
///
/// The record table is also executed here rather than reasoned about. "A scene
/// load clears them" is the premise the whole acceptance reading rests on --
/// both peers' tables have to be empty at the join point or the comparison is
/// between one peer's fresh stamps and another's inherited ones -- and it is a
/// claim about a <see cref="ConditionalWeakTable{TKey,TValue}"/> holding no
/// strong reference back to its keys, which a comment cannot establish and a
/// GC can.
/// </remarks>
internal static class CanonicalDwellStampRegressionTests
{
    internal static void Verify()
    {
        Type probe = CompileProbe();
        VerifyTheEntryStampIsMarkedAsOne(probe);
        VerifyEveryOtherStampIsMarkedLazy(probe);
        VerifyObservingChangesNothing(probe);
        VerifyAWorldLoadEmptiesTheRecordTable(probe);
        VerifyWhichTransitionKindsReachTheEntryStamp();
        VerifyTheCensusRowCountsBothStampOrigins();
    }

    private const int None = 0;
    private const int Entry = 1;
    private const int Lazy = 2;

    /// <summary>
    /// A record stamped by the Register postfix reports Entry, and its dwell is
    /// measured from that instant.
    /// </summary>
    /// <remarks>
    /// Including across the state adoption: <c>PushTransitions</c> runs before
    /// the state stack names the new state, so the first read after an entry
    /// stamp adopts the state -- and that adoption must not be mistaken for a
    /// lazy restamp, or every entry-stamped record would report as lazy one
    /// read later and the census would be a constant.
    /// </remarks>
    private static void VerifyTheEntryStampIsMarkedAsOne(Type probe)
    {
        object smi = Invoke(probe, "Create", "idle")!;
        Set(probe, "Clock", 100f);
        Invoke(probe, "Enter", smi);
        Require(Stamp(probe, smi) == Entry,
            "an entry stamp does not report as one, so the census cannot "
            + "separate the population that must agree from the one that need "
            + "not");
        Set(probe, "Clock", 130f);
        Require(Dwell(probe, smi) == 30f,
            "dwell is not measured from the entry stamp");
        // The read that adopts the state.
        Invoke(probe, "GoTo", smi, "working");
        Require((float)Invoke(probe, "TimeInState", smi)! == 30f,
            "the entry stamp was discarded when its state was adopted");
        Require(Stamp(probe, smi) == Entry,
            "adopting the state after an entry stamp reports as a lazy "
            + "restamp, which would make every stamped record read lazy one "
            + "tick later");
    }

    /// <summary>
    /// Every stamp a read took reports Lazy: the first-read creation, the
    /// fallback restamp, and the recovery from a stamp taken with no clock.
    /// </summary>
    private static void VerifyEveryOtherStampIsMarkedLazy(Type probe)
    {
        // Created by a read. This is what a state entered through a parameter
        // transition, or a state with no transitions at all, gets.
        object first = Invoke(probe, "Create", "idle")!;
        Set(probe, "Clock", 200f);
        Invoke(probe, "TimeInState", first);
        Require(Stamp(probe, first) == Lazy,
            "a record created by a read reports as an entry stamp, which is "
            + "the exact confusion this marker exists to prevent");

        // The fallback: entered, adopted, then moved without any Register call.
        object fallback = Invoke(probe, "Create", "idle")!;
        Set(probe, "Clock", 300f);
        Invoke(probe, "Enter", fallback);
        Invoke(probe, "GoTo", fallback, "working");
        Invoke(probe, "TimeInState", fallback);
        Require(Stamp(probe, fallback) == Entry,
            "the adoption read was treated as a state change");
        Invoke(probe, "GoTo", fallback, "unregistered");
        Set(probe, "Clock", 340f);
        Require((float)Invoke(probe, "TimeInState", fallback)! == 0f,
            "the lazy fallback did not restamp a state it never saw entered");
        Require(Stamp(probe, fallback) == Lazy,
            "the lazy fallback restamped without saying it had, so the "
            + "population that can differ across a join point is invisible");

        // Stamped while there was no clock -- a world load -- then recovered.
        object loading = Invoke(probe, "Create", "idle")!;
        Set(probe, "Clock", float.NegativeInfinity);
        Invoke(probe, "Enter", loading);
        Require(Stamp(probe, loading) == Entry, "the no-clock stamp lost its origin");
        Set(probe, "Clock", 500f);
        Require((float)Invoke(probe, "TimeInState", loading)! == 0f,
            "a stamp taken with no clock was subtracted from a real reading");
        Require(Stamp(probe, loading) == Lazy,
            "the no-clock recovery restamps but still reports the origin it "
            + "no longer has");

        object missing = Invoke(probe, "Create", "idle")!;
        Require(Stamp(probe, missing) == None && Dwell(probe, missing) == 0f,
            "an instance with no record reports a stamp it never took");
    }

    /// <summary>
    /// Observing is a pure read: no record created, no state adopted, nothing
    /// restamped.
    /// </summary>
    /// <remarks>
    /// The defect this forecloses was caught once before it shipped. The
    /// game's own <c>TimeInState</c> mutates -- it creates, adopts and
    /// restamps -- so a probe calling it would advance the lazy fallback ahead
    /// of the game's next read, on whichever peer happened to have sampling
    /// armed. Measuring the colony would then change it, and the changed peer
    /// would be the one holding the evidence.
    /// </remarks>
    private static void VerifyObservingChangesNothing(Type probe)
    {
        Invoke(probe, "ClearRecords");
        object fresh = Invoke(probe, "Create", "idle")!;
        Set(probe, "Clock", 600f);
        for (int read = 0; read < 4; read++) Invoke(probe, "ObserveStamp", fresh);
        Require((int)Invoke(probe, "LiveRecords")! == 0,
            "observing an unstamped instance created a record, so sampling "
            + "starts the dwell it is supposed to be reading");

        object stale = Invoke(probe, "Create", "idle")!;
        Invoke(probe, "Enter", stale);
        Invoke(probe, "TimeInState", stale);
        Invoke(probe, "GoTo", stale, "unregistered");
        Set(probe, "Clock", 640f);
        Require(Dwell(probe, stale) == 0f && Stamp(probe, stale) == Lazy,
            "a stale record does not read as the pending lazy restamp it is");
        // And the game's own next read still starts from its own instant, not
        // from whenever the probe happened to look.
        Set(probe, "Clock", 700f);
        Require((float)Invoke(probe, "TimeInState", stale)! == 0f,
            "the observation restamped the record ahead of the game's read");
        Set(probe, "Clock", 710f);
        Require((float)Invoke(probe, "TimeInState", stale)! == 10f,
            "the game's read did not stamp from its own instant");
    }

    /// <summary>
    /// A world load leaves the table empty, because nothing holds the keys.
    /// </summary>
    /// <remarks>
    /// This is the premise the acceptance reading rests on: after a join point
    /// both peers reload, every state machine instance in the colony is a new
    /// object, and a record stamped at state entry therefore carries the same
    /// canonical instant on both. It holds only while the record keeps no
    /// strong reference back to the instance that keys it -- a record that
    /// referenced its own <c>smi</c> would resurrect the key and keep the whole
    /// previous colony alive with it -- so this is executed rather than argued.
    /// </remarks>
    private static void VerifyAWorldLoadEmptiesTheRecordTable(Type probe)
    {
        Invoke(probe, "ClearRecords");
        Set(probe, "Clock", 800f);
        Require((int)Invoke(probe, "RecordsWhileHeld", 32)! == 32,
            "records do not survive while their instances do, so the table "
            + "cannot measure anything across a tick");
        Invoke(probe, "ClearRecords");
        Require((int)Invoke(probe, "RecordsAfterTeardown", 32)! == 0,
            "dwell records outlive the state machine instances they describe, "
            + "so a joiner's table starts with the previous world's stamps in "
            + "it and the acceptance comparison is between two different worlds");

        // Structural, because a field is what would break it: a record that
        // named its instance would keep it reachable for ever.
        Type record = probe.Assembly.GetTypes()
            .Single(candidate => candidate.Name == "Record"
                && candidate.DeclaringType?.Name == "CanonicalStateDwell");
        foreach (FieldInfo field in record.GetFields(
                     BindingFlags.Instance | BindingFlags.Public
                     | BindingFlags.NonPublic))
            Require(field.FieldType.Name != "Instance",
                "a dwell record now names the state machine instance that keys "
                + "it, which makes the weak table permanent: " + field.Name);
    }

    /// <summary>
    /// Which transition kinds actually reach the patched body, measured
    /// against the installed assembly rather than inherited from the design
    /// note that introduced the seam.
    /// </summary>
    /// <remarks>
    /// The note said the postfix on `BaseTransition.Register` covered
    /// <c>.Transition</c>, <c>.TagTransition</c> and <c>.EventTransition</c>
    /// alike, and that only parameter transitions escaped it. Two of those
    /// three are right and the first is not, and the difference matters because
    /// it is the size of the population whose dwell two peers have no reason to
    /// agree on.
    ///
    /// What the assembly says: exactly three methods ever write into
    /// <c>BaseState.transitions</c>, and all three are builders on
    /// <c>GameStateMachine.State</c> -- <c>ParamTransition</c>,
    /// <c>TagTransition</c> and <c>EventTransition</c>. The class
    /// <c>StateMachine&lt;,,,&gt;.Transition</c> is constructed nowhere in the
    /// game, so the fact that it declares no <c>Register</c> override buys
    /// nothing: the builder that carries its name does not create one. It
    /// registers an enter action and a per-update poll that calls
    /// <c>smi.GoTo(state)</c>, and a state reached that way pushes an empty (or
    /// parameter-only) transition list and takes no entry stamp at all.
    ///
    /// So the entry stamp covers a state iff that state carries at least one
    /// tag or event transition. Everything else -- a state built only with
    /// <c>.Transition(...)</c> conditions, a state with only parameter
    /// transitions, a leaf state with no transitions -- is stamped lazily.
    /// That is a far larger population than the note implied, which is exactly
    /// why the census now counts it per navigator instead of assuming it.
    /// </remarks>
    private static void VerifyWhichTransitionKindsReachTheEntryStamp()
    {
        using AssemblyDefinition game = ReadGameAssembly();

        // Every method that so much as touches the transition list, named. The
        // stamp's coverage is a property of who can put something in it.
        var touching = new SortedSet<string>(StringComparer.Ordinal);
        foreach (TypeDefinition type in game.MainModule.GetTypes())
        foreach (MethodDefinition method in type.Methods)
        {
            if (!method.HasBody) continue;
            if (method.Body.Instructions.Any(instruction =>
                    instruction.Operand is FieldReference field
                    && field.Name == "transitions"
                    && field.DeclaringType.FullName == "StateMachine/BaseState"))
                touching.Add(type.FullName + "::" + method.Name);
        }
        string[] expected =
        [
            "GameStateMachine`4/State::EventTransition",
            "GameStateMachine`4/State::ParamTransition",
            "GameStateMachine`4/State::TagTransition",
            "StateMachine/BaseState::FreeResources",
            "StateMachine`4/GenericInstance::PopState",
            "StateMachine`4/GenericInstance::PopTransition",
            "StateMachine`4/GenericInstance::PushTransitions",
            "StateMachine`4/GenericInstance::TryEvaluateTransitions"
        ];
        Require(touching.SequenceEqual(expected, StringComparer.Ordinal),
            "the transition-list inventory drifted, so the entry stamp's "
            + "coverage is no longer the measured one: "
            + string.Join(", ", touching));

        // The two builders whose transitions do reach the patched body.
        foreach (string kind in new[] { "TagTransitionData", "EventTransitionData" })
        {
            TypeDefinition data = Nested(Type(game, "GameStateMachine`4"), kind);
            Require(data.BaseType?.Name == "Transition",
                kind + " no longer derives from the plain transition, so "
                + "'base.Register' no longer names the patched body");
            MethodDefinition register = data.Methods.Single(
                method => method.Name == "Register");
            Require(register.Body.Instructions.Any(instruction =>
                    instruction.OpCode == Mono.Cecil.Cil.OpCodes.Call
                    && instruction.Operand is MethodReference callee
                    && callee.Name == "Register"),
                kind + ".Register no longer calls base, so the entry stamp no "
                + "longer covers it");
        }
        TypeDefinition transition = Nested(Type(game, "StateMachine`4"), "Transition");
        Require(transition.BaseType?.FullName == "StateMachine/BaseTransition"
                && transition.Methods.All(method => method.Name != "Register"),
            "StateMachine<>.Transition changed shape, and it is what "
            + "'base.Register' resolves through for the tag and event kinds");

        // The third builder is not a transition registration at all. Nothing in
        // the game constructs the class it is named after.
        var constructed = new List<string>();
        foreach (TypeDefinition type in game.MainModule.GetTypes())
        foreach (MethodDefinition method in type.Methods)
        {
            if (!method.HasBody) continue;
            foreach (Mono.Cecil.Cil.Instruction instruction in method.Body.Instructions)
                if (instruction.OpCode == Mono.Cecil.Cil.OpCodes.Newobj
                    && instruction.Operand is MethodReference constructor
                    && constructor.DeclaringType.GetElementType().FullName
                        == "StateMachine`4/Transition")
                    constructed.Add(type.FullName + "::" + method.Name);
        }
        Require(constructed.Count == 0,
            "StateMachine<>.Transition is constructed again, at "
            + string.Join(", ", constructed.Distinct())
            + " -- which would widen the entry stamp's coverage, and the lazy "
            + "population the census counts should be re-measured rather than "
            + "assumed to have shrunk");
        MethodDefinition builder = Nested(Type(game, "GameStateMachine`4"), "State")
            .Methods.Single(method => method.Name == "Transition" && method.HasBody);
        Require(!builder.Body.Instructions.Any(instruction =>
                    instruction.Operand is FieldReference field
                    && field.Name == "transitions"),
            "GameStateMachine.State.Transition now registers a transition, so "
            + "the states built with it may take an entry stamp after all");
        Require(builder.Body.Instructions.Any(instruction =>
                instruction.Operand is MethodReference callee
                && callee.Name == "Enter"),
            "GameStateMachine.State.Transition no longer polls from an enter "
            + "action, so how the states built with it are entered -- and "
            + "therefore whether they are stamped -- has changed");

        // And the kind that overrides Register without calling base. Left
        // alone deliberately: its declaring type is generic, which
        // NativeAbiTargetFact refuses and Mono cannot give a separate code
        // body to.
        TypeDefinition parameter = Nested(
            Nested(Type(game, "StateMachine`4"), "Parameter`1"), "Transition");
        Require(parameter.HasGenericParameters
                || parameter.DeclaringType.HasGenericParameters,
            "Parameter<T>.Transition is no longer on a generic declaring type");
        MethodDefinition parameterRegister = parameter.Methods.Single(
            method => method.Name == "Register");
        Require(!parameterRegister.Body.Instructions.Any(instruction =>
                instruction.OpCode == Mono.Cecil.Cil.OpCodes.Call
                && instruction.Operand is MethodReference callee
                && callee.Name == "Register"),
            "Parameter<T>.Transition.Register now calls base, so the lazy "
            + "population just shrank and the census should say by how much");

        // The second, quieter lazy population: PushTransitions returns without
        // registering anything when a state has no transition list at all.
        MethodDefinition push = Nested(Type(game, "StateMachine`4"), "GenericInstance")
            .Methods.Single(method => method.Name == "PushTransitions");
        var body = push.Body.Instructions.ToList();
        int guard = body.FindIndex(instruction =>
            instruction.Operand is FieldReference field && field.Name == "transitions");
        Require(guard >= 0 && guard + 2 < body.Count
                && body[guard + 1].OpCode.FlowControl
                    == Mono.Cecil.Cil.FlowControl.Cond_Branch
                && body[guard + 2].OpCode == Mono.Cecil.Cil.OpCodes.Ret,
            "PushTransitions no longer returns immediately on a state with no "
            + "transition list, so the quieter of the two lazy populations -- "
            + "leaf states -- has changed shape and the census reading should "
            + "be re-interpreted rather than compared to the last one");
    }

    /// <summary>
    /// The census row reports both stamp counts, per navigator, from the walk
    /// that was already happening.
    /// </summary>
    private static void VerifyTheCensusRowCountsBothStampOrigins()
    {
        string watch = File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/DebugTools/AgentControl/AgentCellSampleWatch.cs"));
        string body = Uncommented(Between(watch,
            "private static string DescribeDwell(Navigator navigator)",
            "\n        }"));
        Require(body.Contains(
                    "CanonicalStateDwell.Observe(\n                    instance, out CanonicalDwellStamp stamp)",
                    StringComparison.Ordinal)
                || body.Contains(
                    "CanonicalStateDwell.Observe(instance, out CanonicalDwellStamp stamp)",
                    StringComparison.Ordinal),
            "the census no longer reads the stamp origin beside the dwell");
        Require(body.Contains("stamp == CanonicalDwellStamp.Entry", StringComparison.Ordinal)
                && body.Contains("stamp == CanonicalDwellStamp.Lazy",
                    StringComparison.Ordinal),
            "the census does not count the two stamp origins separately, so a "
            + "paired sample cannot say which population the residue is in");
        Require(body.Contains("+ \"/\" + entered + \"e\" + lazy + \"l\"",
                    StringComparison.Ordinal),
            "the stamp counts are not on the row, so they never reach a peer "
            + "comparison");
        // Cheap: one lookup, no second entry point, nothing else added to a
        // walk that runs inside the canonical tick's critical path.
        Require(!body.Contains("StampOrigin", StringComparison.Ordinal)
                && !body.Contains("TryGetValue", StringComparison.Ordinal),
            "the stamp is read through a second lookup, which doubles the table "
            + "work this walk does per state machine instance");
        Require(!body.Contains("TimeInState", StringComparison.Ordinal),
            "the census dwell uses the mutating read, so sampling changes the "
            + "colony it is sampling");
    }

    private static Type CompileProbe()
    {
        string dwell = File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/"
            + "CanonicalStateDwell.cs"));
        var compilation = CSharpCompilation.Create("DwellStamp_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(dwell),
                CSharpSyntaxTree.ParseText(StandInsAndProbe)],
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator).Distinct()
                .Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                // Release, so a local whose last use has passed is actually
                // collectable. Under Debug the JIT extends every local to the
                // end of its method and the teardown assertion would pass for
                // the wrong reason.
                .WithOptimizationLevel(OptimizationLevel.Release));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success,
            "dwell record extraction failed: "
            + string.Join("; ", result.Diagnostics
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
        return Assembly.Load(bytes.ToArray()).GetType("DwellProbe")!;
    }

    /// <summary>
    /// The two seams the record touches, and nothing else.
    /// </summary>
    /// <remarks>
    /// The state machine stand-in is two fields, because everything the record
    /// asks of a real one is <c>GetCurrentState()</c> returning a reference
    /// that changes when the state does. Compiling the production file verbatim
    /// against it is what makes the assertions above statements about the
    /// shipped code rather than about a paraphrase of it.
    /// </remarks>
    private const string StandInsAndProbe = """
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.Linq;
        using System.Reflection;
        using System.Runtime.CompilerServices;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

        public class StateMachine
        {
            public class BaseState { public string Name; }
            public class Instance
            {
                public BaseState Current;
                public BaseState GetCurrentState() => Current;
            }
        }

        namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
        {
            internal static class CanonicalWallClock
            {
                internal const float Unavailable = float.NegativeInfinity;
                internal static float Clock = 0f;
                internal static float Now => Clock;
                internal static bool IsReading(float sample) => sample >= 0f;
            }
        }

        public static class DwellProbe
        {
            public static float Clock
            {
                get => CanonicalWallClock.Clock;
                set => CanonicalWallClock.Clock = value;
            }

            public static object Create(string state)
                => new StateMachine.Instance
                { Current = new StateMachine.BaseState { Name = state } };

            public static void GoTo(object smi, string state)
                => ((StateMachine.Instance)smi).Current =
                    new StateMachine.BaseState { Name = state };

            public static void Enter(object smi)
                => CanonicalStateDwell.Enter((StateMachine.Instance)smi);

            public static float TimeInState(object smi)
                => CanonicalStateDwell.TimeInState((StateMachine.Instance)smi);

            public static float ObserveDwell(object smi)
                => CanonicalStateDwell.Observe(
                    (StateMachine.Instance)smi, out _);

            public static int ObserveStamp(object smi)
            {
                CanonicalStateDwell.Observe(
                    (StateMachine.Instance)smi, out CanonicalDwellStamp stamp);
                return (int)stamp;
            }

            private static IEnumerable Table()
                => (IEnumerable)typeof(CanonicalStateDwell)
                    .GetField("Records",
                        BindingFlags.NonPublic | BindingFlags.Static)
                    .GetValue(null);

            public static int LiveRecords() => Table().Cast<object>().Count();

            public static void ClearRecords()
            {
                MethodInfo clear = Table().GetType().GetMethod("Clear");
                if (clear != null) clear.Invoke(Table(), null);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static void StampAndDrop(int count)
            {
                for (int index = 0; index < count; index++)
                {
                    var smi = (StateMachine.Instance)Create("idle");
                    Enter(smi);
                    TimeInState(smi);
                }
            }

            public static int RecordsAfterTeardown(int count)
            {
                StampAndDrop(count);
                Collect();
                return LiveRecords();
            }

            public static int RecordsWhileHeld(int count)
            {
                var held = new List<object>();
                for (int index = 0; index < count; index++)
                {
                    object smi = Create("idle");
                    held.Add(smi);
                    Enter(smi);
                    TimeInState(smi);
                }
                Collect();
                int live = LiveRecords();
                GC.KeepAlive(held);
                return live;
            }

            private static void Collect()
            {
                for (int pass = 0; pass < 3; pass++)
                {
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
                    GC.WaitForPendingFinalizers();
                }
            }
        }
        """;

    private static int Stamp(Type probe, object smi)
        => (int)Invoke(probe, "ObserveStamp", smi)!;

    private static float Dwell(Type probe, object smi)
        => (float)Invoke(probe, "ObserveDwell", smi)!;

    private static void Set(Type probe, string property, float value)
        => probe.GetProperty(property)!.SetValue(null, value);

    private static object? Invoke(Type probe, string method, params object?[] arguments)
    {
        try
        {
            return probe.GetMethod(method)!.Invoke(null, arguments);
        }
        catch (TargetInvocationException error)
        {
            throw error.InnerException ?? error;
        }
    }

    private static string Between(string source, string start, string end)
    {
        int from = source.IndexOf(start, StringComparison.Ordinal);
        Require(from >= 0, "missing declaration: " + start);
        int to = source.IndexOf(end, from, StringComparison.Ordinal);
        Require(to >= 0, "unterminated declaration: " + start);
        return source.Substring(from, to - from);
    }

    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static AssemblyDefinition ReadGameAssembly()
        => AssemblyDefinition.ReadAssembly(Path.Combine(
            System.Xml.Linq.XDocument.Load("Directory.Build.props.user")
                .Descendants("GameLibsFolder").Single().Value,
            "Assembly-CSharp.dll"));

    private static TypeDefinition Type(AssemblyDefinition game, string name)
        => game.MainModule.Types.SingleOrDefault(type => type.Name == name)
            ?? throw new InvalidOperationException(name + " is gone from the game");

    private static TypeDefinition Nested(TypeDefinition type, string name)
        => type.NestedTypes.SingleOrDefault(nested => nested.Name == name)
            ?? throw new InvalidOperationException(
                type.FullName + "/" + name + " is gone from the game");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
