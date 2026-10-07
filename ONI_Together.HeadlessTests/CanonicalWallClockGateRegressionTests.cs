using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins every wall-clock gate that reaches a chore or a cell to the canonical
/// clock, and pins the seams that reach them to shapes Mono can patch.
/// </summary>
/// <remarks>
/// Two clocks decided critter behaviour and neither survives a join.
/// <c>StateMachine&lt;,,,&gt;.GenericInstance.timeinstate</c> is
/// <c>Time.time - stateEnterTime</c> with both halves taken from this process's
/// uptime; the named critter monitors store a <c>Time.time</c> deadline and
/// compare it against a later <c>Time.time</c>. A joiner's uptime begins
/// thirteen seconds after the host reaches the same canonical tick, so both
/// families of authored threshold are crossed at different ticks on the two
/// peers.
///
/// What makes the repair small is a fact about the assembly rather than about
/// the design: all 23 <c>timeinstate</c> reads name the *non-generic*
/// <c>StateMachine.Instance::get_timeinstate</c>, so one <c>MethodInfo</c>
/// finds every consumer. This suite exists to keep that true, to keep the
/// substitution counts honest, and to keep the two shapes Mono cannot patch --
/// generic methods and methods on generic declaring types -- out of the target
/// set.
///
/// Do not score this work by the calorie column. The residual calorie
/// difference is a constant that steps once at the join boundary and then holds
/// (seven Pacu all at +70.00 across three consecutive seals), so no clock
/// substitution can move it and a flat calorie column is not evidence either
/// way. The dwell column added to the census row alongside it is what these
/// substitutions actually change.
/// </remarks>
internal static class CanonicalWallClockGateRegressionTests
{
    private const string EntryStampTargetId = "state.transition-register";
    private const string LiquidDecorTargetId = "water.liquid-top-decor";

    /// <summary>
    /// The eight state machines the critter substitution names, with how many
    /// clock reads and how many methods each contributes.
    /// </summary>
    private static readonly (string Type, int Reads, int Methods)[] GatedMonitors =
    [
        ("BeehiveCalorieMonitor", 3, 3),
        ("CallAdultMonitor", 2, 2),
        ("ClimbableTreeMonitor", 2, 2),
        ("CreatureCalorieMonitor", 3, 3),
        ("CritterEmoteMonitor", 1, 1),
        ("CritterEmoteStates", 2, 1),
        ("PoopStates", 2, 2),
        ("SeedPlantingMonitor", 2, 2),
        ("CreatureSimTemperatureTransfer", 4, 2),
        ("RunningWeightedAverage", 2, 2),
        ("SolidConduitFlow", 2, 2),
        ("MaskStation", 2, 2),
        ("SlipperyMonitor", 2, 2),
        ("ScaldingMonitor", 2, 1),
        ("Overheatable", 2, 2),
        ("MinimumOperatingTemperature", 2, 1),
        ("BipedTransitionLayer", 2, 2)
    ];

    /// <summary>
    /// The readers and the writers whose fields those readers subtract, named
    /// together.
    /// </summary>
    /// <remarks>
    /// This is the pairing assertion. <c>ReadyToPoop</c> without
    /// <c>OnCaloriesConsumed</c> and <c>Poop</c> would leave
    /// <c>lastMealOrPoopTime</c> stamped in wall-clock units and subtracted from
    /// a game-clock reading, which is worse than not having substituted at all
    /// -- it is wrong by whatever the two origins differ by, permanently, per
    /// entity, with nothing to surface it.
    ///
    /// Compiler-generated closures are deliberately absent: their names are
    /// <c>&lt;InitializeStates&gt;b__4_3</c>, which is not something to pin by
    /// hand. They are asserted structurally instead.
    /// </remarks>
    private static readonly string[] NamedClockGates =
    [
        "BeehiveCalorieMonitor::ReadyToPoop",
        "BeehiveCalorieMonitor/Instance::OnCaloriesConsumed",
        "BeehiveCalorieMonitor/Instance::Poop",
        "CallAdultMonitor::ShouldCallAdult",
        "CallAdultMonitor/Instance::RefreshCallTime",
        "ClimbableTreeMonitor/Instance::RefreshSearchTime",
        "ClimbableTreeMonitor/Instance::UpdateHasClimbable",
        "CreatureCalorieMonitor::ReadyToPoop",
        "CreatureCalorieMonitor/Instance::OnCaloriesConsumed",
        "CreatureCalorieMonitor/Instance::Poop",
        "PoopStates/Instance::ConsumeAttempt",
        "PoopStates/Instance::get_TimePassedSinceLastAttempt",
        "SeedPlantingMonitor::ShouldSearchForSeeds",
        "SeedPlantingMonitor/Instance::RefreshSearchTime",
        "CreatureSimTemperatureTransfer::get_LastTemperatureRecordIsReliable",
        "CreatureSimTemperatureTransfer::unsafeUpdateAverageKiloWattsExchanged",
        "RunningWeightedAverage::ValidRecordsInLastSeconds",
        "RunningWeightedAverage::GetAverageOfLastSeconds",
        "SolidConduitFlow::get_ContinuousLerpPercent",
        "SolidConduitFlow::Sim200ms",
        "MaskStation/OxygenMaskReactable::InternalBegin",
        "MaskStation/OxygenMaskReactable::Update",
        "SlipperyMonitor/SlipReactable::InternalBegin",
        "SlipperyMonitor/SlipReactable::Update",
        "ScaldingMonitor/Instance::TemperatureDamage",
        "Overheatable/StatesInstance::TryDoOverheatDamage",
        "MinimumOperatingTemperature::TestTemperature",
        "BipedTransitionLayer::BeginTransition",
        "BipedTransitionLayer::EndTransition"
    ];

    internal static void Verify()
    {
        VerifyEveryTimeInStateReadNamesTheNonGenericDeclaration();
        VerifyTheEntryStampSeamIsNonGenericAndReachedByPushState();
        VerifyTheNamedGatesPairReadersWithTheirWriters();
        VerifyReactionAndDamageDeadlinesUseSimulationProgress();
        VerifyTheLiquidDecorReadIsOneCameraCallOnTheParticlePath();
        VerifyTheNullClockPathReturnsTheSentinelAndNeverTimeTime();
        VerifyEverySubstitutionCountIsAssertedAndFailsClosed();
        VerifyTheScanHelperIsACopyAndSpawnOreIsUntouched();
        VerifyTheDwellRecordMeasuresFromTheStampNotFromTimeTime();
        VerifyTheInstallIsSingleUngatedAndPaired();
        VerifyTheCensusRowCarriesDwell();
        VerifyTheManifestCountsAndNamesBothSeams();
    }

    /// <summary>
    /// Read from the installed assembly's metadata, not from the catalog: the
    /// production code states which method it wants, and this states what the
    /// assembly actually contains.
    /// </summary>
    private static void VerifyEveryTimeInStateReadNamesTheNonGenericDeclaration()
    {
        using AssemblyDefinition game = ReadGameAssembly("Assembly-CSharp.dll");
        using AssemblyDefinition firstPass = ReadGameAssembly(
            "Assembly-CSharp-firstpass.dll");

        TypeDefinition instance = Nested(Type(game, "StateMachine"), "Instance");
        Require(!instance.HasGenericParameters
                && !Type(game, "StateMachine").HasGenericParameters,
            "StateMachine.Instance is no longer a non-generic nested type");
        MethodDefinition getter = Method(instance, "get_timeinstate");
        // Abstract, and therefore deliberately not a catalog target: every
        // catalog target is swept for patchability and Harmony cannot rewrite a
        // method with no body. It is a scan key here and nothing else.
        Require(getter.IsAbstract && !getter.HasBody,
            "StateMachine.Instance.timeinstate is no longer the abstract declaration");

        var readers = new List<MethodDefinition>();
        int reads = 0;
        int genericOverrideReads = 0;
        foreach (AssemblyDefinition assembly in new[] { game, firstPass })
        foreach (TypeDefinition type in assembly.MainModule.Types.SelectMany(AllTypes))
        foreach (MethodDefinition method in type.Methods)
        {
            if (!method.HasBody) continue;
            int found = 0;
            foreach (Instruction instruction in method.Body.Instructions)
            {
                if (instruction.Operand is not MethodReference callee
                    || callee.Name != "get_timeinstate")
                    continue;
                if (callee.DeclaringType.FullName == "StateMachine/Instance") found++;
                else genericOverrideReads++;
            }
            if (found == 0) continue;
            reads += found;
            readers.Add(method);
        }

        Require(genericOverrideReads == 0,
            genericOverrideReads + " timeinstate read(s) now name the generic "
            + "GenericInstance override, which one MethodInfo cannot cover");
        Require(reads == 23 && readers.Count == 23,
            "the timeinstate read inventory drifted: reads=" + reads
            + "/23, methods=" + readers.Count + "/23");
        foreach (MethodDefinition reader in readers)
            RequirePatchableShape(reader);

        // The production constants have to say the same numbers, or the install
        // would accept an inventory this suite has never seen.
        string patch = Uncommented(Native("Harmony/NativeStateDwellClockPatches.cs"));
        Require(patch.Contains("ExpectedTimeInStateCallCount = 23",
                    StringComparison.Ordinal)
                && patch.Contains("ExpectedTimeInStateTargetMethodCount = 23",
                    StringComparison.Ordinal),
            "the timeinstate substitution no longer pins 23 reads in 23 methods");
    }

    /// <summary>
    /// The entry stamp rides the one call `PushState` makes before it writes
    /// `stateEnterTime`.
    /// </summary>
    /// <remarks>
    /// Also pins why <c>stateEnterTime</c> itself is not used as a change
    /// detector, and why parameter transitions cannot take this path -- both of
    /// which are load-bearing for the fallback in
    /// <c>CanonicalStateDwell.TimeInState</c> and would otherwise read as
    /// arbitrary caution.
    /// </remarks>
    private static void VerifyTheEntryStampSeamIsNonGenericAndReachedByPushState()
    {
        using AssemblyDefinition game = ReadGameAssembly("Assembly-CSharp.dll");
        TypeDefinition stateMachine = Type(game, "StateMachine");
        TypeDefinition baseTransition = Nested(stateMachine, "BaseTransition");
        MethodDefinition register = Method(baseTransition, "Register");
        RequirePatchableShape(register);
        // Harmony binds a postfix's arguments by name and the catalog pins this
        // one, so a rename in the game has to fail at target resolution rather
        // than silently hand the postfix nothing.
        Require(register.Parameters.Count == 1
                && register.Parameters[0].Name == "smi"
                && register.Parameters[0].ParameterType.FullName
                    == "StateMachine/Instance",
            "StateMachine.BaseTransition.Register no longer takes one 'smi'");

        MethodDefinition pushState = Method(
            Nested(Type(game, "StateMachine`4"), "GenericInstance"), "PushState");
        Require(pushState.Body.Instructions.Any(instruction =>
                instruction.Operand is MethodReference callee
                && callee.Name == "PushTransitions"),
            "PushState no longer reaches the transitions it registers");
        // The trap this design exists around: stateEnterTime is written from
        // Time.time, which is constant for a whole Unity frame while ONI runs
        // several sim sub-steps inside one -- so two state entries in one frame
        // stamp the identical raw value and "it changed" never fires.
        Require(pushState.Body.Instructions.Any(instruction =>
                instruction.Operand is MethodReference callee
                && callee.DeclaringType.FullName == "UnityEngine.Time"
                && callee.Name == "get_time"),
            "PushState no longer stamps stateEnterTime from Time.time");

        // The two Register overrides that call base, which is what lets one
        // postfix cover the tag and event transition kinds. What it does *not*
        // cover, and what the design note here used to claim it did, is pinned
        // in CanonicalDwellStampRegressionTests against the assembly: the
        // builder named `.Transition` registers no transition at all.
        foreach (string overriding in new[]
                 {
                     "GameStateMachine`4/TagTransitionData",
                     "GameStateMachine`4/EventTransitionData"
                 })
            Require(CallsBaseRegister(game, overriding),
                overriding + ".Register no longer calls base, so the entry stamp "
                + "no longer covers it");
        // The parameter kind does not, and sits on a generic declaring type, so
        // it cannot be patched separately either. That is one of the two
        // documented lazy populations, and it stops being one the moment this
        // changes.
        TypeDefinition parameterTransition = Nested(
            Nested(Type(game, "StateMachine`4"), "Parameter`1"), "Transition");
        Require(parameterTransition.HasGenericParameters
                || parameterTransition.DeclaringType.HasGenericParameters,
            "Parameter<T>.Transition is no longer on a generic declaring type");
        Require(!CallsBaseRegister(game, parameterTransition.FullName),
            "Parameter<T>.Transition.Register now calls base, so the lazy "
            + "fallback in CanonicalStateDwell is dead code that should go");
    }

    private static void VerifyTheNamedGatesPairReadersWithTheirWriters()
    {
        using AssemblyDefinition game = ReadGameAssembly("Assembly-CSharp.dll");
        var found = new List<string>();
        int reads = 0;
        var perRoot = new Dictionary<string, (int Reads, int Methods)>(
            StringComparer.Ordinal);
        foreach ((string root, _, _) in GatedMonitors)
        foreach (TypeDefinition type in AllTypes(Type(game, root)))
        foreach (MethodDefinition method in type.Methods)
        {
            if (!method.HasBody) continue;
            int clocks = method.Body.Instructions.Count(instruction =>
                instruction.Operand is MethodReference callee
                && callee.DeclaringType.FullName == "UnityEngine.Time"
                && callee.Name is "get_time" or "get_timeSinceLevelLoad");
            if (clocks == 0) continue;
            RequirePatchableShape(method);
            reads += clocks;
            found.Add(type.FullName + "::" + method.Name);
            perRoot.TryGetValue(root, out (int Reads, int Methods) tally);
            perRoot[root] = (tally.Reads + clocks, tally.Methods + 1);
        }

        Require(reads == 37 && found.Count == 32,
            "the critter wall-clock inventory drifted: reads=" + reads
            + "/37, methods=" + found.Count + "/32");
        foreach ((string root, int expectedReads, int expectedMethods) in GatedMonitors)
        {
            perRoot.TryGetValue(root, out (int Reads, int Methods) tally);
            Require(tally.Reads == expectedReads && tally.Methods == expectedMethods,
                root + " wall-clock inventory drifted: reads=" + tally.Reads + "/"
                + expectedReads + ", methods=" + tally.Methods + "/" + expectedMethods);
        }

        foreach (string gate in NamedClockGates)
            Require(found.Contains(gate, StringComparer.Ordinal),
                "a named wall-clock gate is gone from the game: " + gate
                + " -- a reader without its writer, or the reverse, leaves the "
                + "field stamped in one unit and subtracted in the other");
        // The two the list does not name are the compiler-generated closures,
        // asserted structurally rather than by their mangled names.
        foreach (string closure in found.Where(
                     entry => !NamedClockGates.Contains(entry, StringComparer.Ordinal)))
            Require(closure.Contains("/<>", StringComparison.Ordinal)
                    && closure.Contains("::<", StringComparison.Ordinal),
                "an unnamed wall-clock gate appeared that is not a closure: " + closure);

        string patch = Uncommented(Native("Harmony/NativeCritterWallClockPatches.cs"));
        Require(patch.Contains("ExpectedClockReadCount = 37", StringComparison.Ordinal)
                && patch.Contains("ExpectedClockReadMethodCount = 32",
                    StringComparison.Ordinal),
            "the gameplay clock substitution no longer pins 37 reads in 32 methods");
        foreach ((string root, _, _) in GatedMonitors)
            Require(patch.Contains("typeof(" + root + ")", StringComparison.Ordinal),
                "the critter substitution no longer names " + root);
    }

    private static void VerifyReactionAndDamageDeadlinesUseSimulationProgress()
    {
        using AssemblyDefinition game = ReadGameAssembly("Assembly-CSharp.dll");
        MethodDefinition slip = Method(Nested(Type(game, "SlipperyMonitor"), "SlipReactable"), "Update");
        MethodDefinition overheat = Method(Nested(Type(game, "Overheatable"), "StatesInstance"), "TryDoOverheatDamage");
        MethodInfo clock = CompileClock(CSharpSyntaxTree.ParseText(Native("Simulation/CanonicalWallClock.cs")).GetRoot());
        float Now(float value) => (float)clock.Invoke(null, new object[] { true, value })!;
        foreach (MethodDefinition method in new[] { slip, overheat })
        {
            // Execute the installed game's actual IL up to its first effect.
            // Unequal render time used to release movement/apply damage while
            // both peers held the same simulation time during a join or pause.
            Require(!DeadlineReachesEffect(method, 100f, 100f)
                    && DeadlineReachesEffect(method, 250f, 100f),
                "the real wall-clock counterexample no longer reproduces for " + method.FullName);
            foreach (int renderedFrames in new[] { 0, 1, 2000 })
            {
                float simulationTime = 100f;
                for (int frame = 0; frame < renderedFrames; frame++)
                    Require(!DeadlineReachesEffect(method, Now(simulationTime), 100f),
                        "rendered frames advanced a held gameplay deadline");
            }
        }
        Require(!DeadlineReachesEffect(slip, Now(104.25f), 100f)
                && DeadlineReachesEffect(slip, Now(104.5f), 100f),
            "slip's authored duration changed");
        Require(!DeadlineReachesEffect(overheat, Now(107.25f), 100f)
                && DeadlineReachesEffect(overheat, Now(107.5f), 100f),
            "overheat's authored damage interval changed");
    }

    private static bool DeadlineReachesEffect(MethodDefinition method, float now, float stamp)
    {
        var stack = new Stack<float>();
        Instruction? instruction = method.Body.Instructions[0];
        for (int steps = 0; steps < 60 && instruction != null; steps++)
        {
            Instruction? next = instruction.Next;
            switch (instruction.OpCode.Code)
            {
                case Code.Nop: break;
                case Code.Ldarg_0: stack.Push(float.NaN); break;
                case Code.Ldfld:
                    Require(((FieldReference)instruction.Operand).Name is "startTime" or "lastOverheatDamageTime",
                        "deadline prelude reads an unaudited field");
                    stack.Pop(); stack.Push(stamp); break;
                case Code.Ldc_R4: stack.Push((float)instruction.Operand); break;
                case Code.Sub: { float right = stack.Pop(); stack.Push(stack.Pop() - right); break; }
                case Code.Add: { float right = stack.Pop(); stack.Push(stack.Pop() + right); break; }
                case Code.Call:
                case Code.Callvirt:
                    var target = (MethodReference)instruction.Operand;
                    if (target.DeclaringType.FullName == "UnityEngine.Time" && target.Name == "get_time")
                        stack.Push(now);
                    else return true;
                    break;
                case Code.Stfld: return true;
                case Code.Ret: return false;
                case Code.Ble_Un:
                case Code.Ble_Un_S:
                case Code.Bge_Un:
                case Code.Bge_Un_S:
                case Code.Blt:
                case Code.Blt_S:
                case Code.Bge:
                case Code.Bge_S:
                    float r = stack.Pop(), l = stack.Pop();
                    bool branch = instruction.OpCode.Code switch
                    {
                        Code.Ble_Un or Code.Ble_Un_S => l <= r || float.IsNaN(l) || float.IsNaN(r),
                        Code.Bge_Un or Code.Bge_Un_S => l >= r || float.IsNaN(l) || float.IsNaN(r),
                        Code.Blt or Code.Blt_S => l < r,
                        _ => l >= r
                    };
                    if (branch) next = (Instruction)instruction.Operand;
                    break;
                default: throw new InvalidOperationException("Unaudited deadline IL: " + instruction);
            }
            instruction = next;
        }
        throw new InvalidOperationException("Deadline did not reach an effect or return");
    }

    /// <summary>
    /// The fifth camera read into the simulation, and the one that picks a cell.
    /// </summary>
    private static void VerifyTheLiquidDecorReadIsOneCameraCallOnTheParticlePath()
    {
        using AssemblyDefinition game = ReadGameAssembly("Assembly-CSharp.dll");
        TypeDefinition water = Type(game, "FallingWater");
        MethodDefinition decor = Method(water, "SpawnLiquidTopDecor");
        RequirePatchableShape(decor);
        int cameraReads = decor.Body.Instructions.Count(instruction =>
            instruction.Operand is MethodReference callee
            && callee.DeclaringType.FullName == "CameraController"
            && callee.Name == "IsVisiblePos");
        Require(cameraReads == 1,
            "SpawnLiquidTopDecor no longer holds exactly one camera read: "
            + cameraReads);

        // The read is scoped to this call site because the other six callers of
        // IsVisiblePos are audio and FX culling, where a constant "not visible"
        // would silence the game.
        int assemblyWide = game.MainModule.Types.SelectMany(AllTypes)
            .SelectMany(type => type.Methods)
            .Where(method => method.HasBody)
            .Sum(method => method.Body.Instructions.Count(instruction =>
                instruction.Operand is MethodReference callee
                && callee.DeclaringType.FullName == "CameraController"
                && callee.Name == "IsVisiblePos"));
        Require(assemblyWide == 7,
            "the IsVisiblePos caller set changed: " + assemblyWide + "/7");

        // The particle path this boolean decides, and the fact that a critter
        // reaches it: PoopInStorage is why this sits in the critter step at all.
        MethodDefinition addParticle = water.Methods.Single(method =>
            method.Name == "AddParticle"
            && method.Parameters[0].ParameterType.FullName == "UnityEngine.Vector2");
        Require(addParticle.Body.Instructions.Count(instruction =>
                instruction.Operand is MethodReference callee
                && callee.Name == "SpawnLiquidTopDecor") == 2,
            "AddParticle no longer takes both decor booleans");
        Require(addParticle.Body.Instructions.Any(instruction =>
                instruction.Operand is MethodReference callee
                && callee.Name == "PosToCell"),
            "AddParticle no longer turns the shifted position into a cell");
        Require(Callers(game, "FallingWater", "AddParticle").Any(caller =>
                caller.StartsWith("CreatureCalorieMonitor/Stomach::PoopInStorage",
                    StringComparison.Ordinal)),
            "a critter no longer reaches the falling-particle path, so this "
            + "substitution has left the critter step");
    }

    /// <summary>
    /// The clock answers a sentinel when there is none, and never Time.time.
    /// </summary>
    /// <remarks>
    /// Extracted and executed rather than asserted about, because the whole
    /// point is what the code returns rather than what it says. The negative
    /// half is read over comment-stripped source: the remarks in that file name
    /// <c>Time.time</c> repeatedly to explain why it is refused, and an
    /// assertion matching a doc comment would pass while the code did the
    /// opposite.
    /// </remarks>
    private static void VerifyTheNullClockPathReturnsTheSentinelAndNeverTimeTime()
    {
        string clock = Native("Simulation/CanonicalWallClock.cs");
        Require(!Uncommented(clock).Contains("Time.", StringComparison.Ordinal),
            "the canonical wall clock reads a render clock");
        Require(!Uncommented(clock).Contains("CanonicalSessionWindow",
                    StringComparison.Ordinal),
            "the canonical wall clock is gated on the session window, which "
            + "would let a field be stamped in one unit and read in the other");

        MethodInfo sample = CompileClock(Syntax(clock));
        float withoutClock = (float)sample.Invoke(null, [false, 0f])!;
        Require(float.IsNegativeInfinity(withoutClock),
            "a missing GameClock no longer answers with the sentinel: " + withoutClock);
        Require((float)sample.Invoke(null, [true, 1234.5f])! == 1234.5f,
            "a present GameClock is no longer read through GetTime");

        MethodInfo reading = CompileIsReading(Syntax(clock));
        Require(!(bool)reading.Invoke(null, [float.NegativeInfinity])!,
            "a sentinel stamp is no longer recognisable as one afterwards");
        Require((bool)reading.Invoke(null, [0f])!
                && (bool)reading.Invoke(null, [600f])!,
            "a real clock reading is no longer recognised as one");
        // NaN was the other candidate and is refused on purpose: it poisons
        // irreversibly, so one unlucky load would latch an entity's timer off
        // for the rest of the session.
        Require(!Uncommented(clock).Contains("NaN", StringComparison.Ordinal),
            "the sentinel is NaN, which cannot be recovered from");
    }

    private static void VerifyEverySubstitutionCountIsAssertedAndFailsClosed()
    {
        foreach ((string file, string countGuard) in new[]
                 {
                     ("Harmony/NativeStateDwellClockPatches.cs",
                         "calls != ExpectedTimeInStateCallCount"),
                     ("Harmony/NativeCritterWallClockPatches.cs",
                         "reads != ExpectedClockReadCount")
                 })
        {
            string source = Uncommented(Native(file));
            Require(source.Contains(countGuard, StringComparison.Ordinal)
                    && source.Contains("throw new InvalidOperationException",
                        StringComparison.Ordinal),
                "a drifted callsite count no longer stops the install in " + file);
            // Per target, not "at least one": the scan records how many reads
            // each method held and the transpiler spends that number, so a
            // rewrite that missed one of a method's two reads fails too.
            Require(source.Contains("ExpectedReadsPerTarget[method.MetadataToken]",
                        StringComparison.Ordinal)
                    && source.Contains("replacements != expected",
                        StringComparison.Ordinal),
                "a transpiler no longer asserts how many reads it rewrote in " + file);
            Require(source.Contains("PatchProcessor.GetOriginalInstructions",
                        StringComparison.Ordinal),
                "the callsite count is not read out of the target's own IL in " + file);
            Require(source.Contains("RequireNonGenericShape", StringComparison.Ordinal)
                    && source.Contains("IsGenericMethod", StringComparison.Ordinal)
                    && source.Contains("IsGenericType", StringComparison.Ordinal),
                "generic targets are no longer refused by name in " + file);
        }

        string decor = Uncommented(Native("Harmony/NativeLiquidDecorVisibilityPatch.cs"));
        Require(decor.Contains("ExpectedVisibilityCallCount = 1", StringComparison.Ordinal)
                && decor.Contains("replacements != ExpectedVisibilityCallCount",
                    StringComparison.Ordinal)
                && decor.Contains("calls != ExpectedVisibilityCallCount",
                    StringComparison.Ordinal),
            "the liquid decor substitution no longer requires exactly one read");
        Require(decor.Contains("nameof(CanonicalLiquidDecorVisibility.Read)",
                    StringComparison.Ordinal),
            "the liquid decor substitute is not the canonical read");

        string answer = Uncommented(Native("Simulation/CanonicalLiquidDecorVisibility.cs"));
        Require(answer.Contains("!CanonicalSessionWindow.IsOpen", StringComparison.Ordinal)
                && answer.Contains("controller.IsVisiblePos(position)",
                    StringComparison.Ordinal),
            "the liquid decor answer no longer follows the session window");
    }

    /// <summary>
    /// The scan is a copy, so the spawn-ore counts cannot move by accident.
    /// </summary>
    /// <remarks>
    /// <c>DeterministicNativeSpawnOrePatch</c> hard-asserts 42 calls, 20
    /// discarded results and 20 target methods. Those numbers are the only thing
    /// between a game update and a substitution that rewrites the wrong
    /// instruction, and a shared helper edited for the dwell clock would move
    /// them silently.
    /// </remarks>
    private static void VerifyTheScanHelperIsACopyAndSpawnOreIsUntouched()
    {
        string spawnOre = Uncommented(Native("Harmony/NativeSpawnOrePatches.cs"));
        Require(spawnOre.Contains("ExpectedSpawnResourceCallCount = 42",
                    StringComparison.Ordinal)
                && spawnOre.Contains(
                    "ExpectedSpawnResourceDiscardedResultCallCount = 20",
                    StringComparison.Ordinal)
                && spawnOre.Contains("ExpectedSpawnResourceTargetMethodCount = 20",
                    StringComparison.Ordinal),
            "the spawn-ore substitution counts moved");
        Require(!spawnOre.Contains("DeterministicStateDwellClockPatch",
                    StringComparison.Ordinal)
                && !spawnOre.Contains("DeterministicCritterWallClockPatch",
                    StringComparison.Ordinal),
            "the spawn-ore patch now depends on the wall-clock patches");

        string dwell = Uncommented(Native("Harmony/NativeStateDwellClockPatches.cs"));
        Require(dwell.Contains("private static bool ContainsCallToken",
                    StringComparison.Ordinal)
                || dwell.Contains("internal static bool ContainsCallToken",
                    StringComparison.Ordinal),
            "the dwell-clock scan borrows the spawn-ore helper instead of owning "
            + "a copy of it");
        Require(!dwell.Contains("DeterministicNativeSpawnOrePatch",
                    StringComparison.Ordinal),
            "the dwell-clock scan calls into the spawn-ore patch, so editing "
            + "one now moves the other's asserted counts");
    }

    /// <summary>
    /// Dwell is measured from the canonical stamp, with a state-reference
    /// fallback and no reading of Time.time anywhere.
    /// </summary>
    private static void VerifyTheDwellRecordMeasuresFromTheStampNotFromTimeTime()
    {
        string source = Uncommented(Native("Simulation/CanonicalStateDwell.cs"));
        Require(!source.Contains("Time.", StringComparison.Ordinal)
                && !source.Contains("stateEnterTime", StringComparison.Ordinal),
            "the canonical dwell reads a render clock or the private field it "
            + "was written to replace");
        Require(source.Contains("CanonicalWallClock.Now", StringComparison.Ordinal),
            "the canonical dwell no longer stamps from the canonical clock");
        Require(source.Contains("ConditionalWeakTable", StringComparison.Ordinal),
            "the dwell records are no longer held weakly, so they now need a "
            + "Reset that nothing will call");
        Require(!source.Contains("static void Reset", StringComparison.Ordinal),
            "the dwell records grew a Reset entry point with no caller");
        // The fallback that covers parameter transitions. Its detector is the
        // current state's identity, never stateEnterTime -- see the remarks in
        // the production file for why the latter cannot work.
        Require(source.Contains("smi.GetCurrentState()", StringComparison.Ordinal)
                && source.Contains("ReferenceEquals(record.State, current)",
                    StringComparison.Ordinal),
            "the lazy fallback no longer detects a state change");
        // The diagnostic read must stay separate from the game's, and must not
        // create a record: TryGetValue rather than GetValue is the whole
        // difference between observing the colony and changing it.
        MethodDeclarationSyntax observe = Syntax(
                Native("Simulation/CanonicalStateDwell.cs"))
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Observe");
        string peek = Uncommented(observe.ToString());
        Require(peek.Contains("Records.TryGetValue(smi, out Record record)",
                    StringComparison.Ordinal)
                && !peek.Contains("Records.GetValue", StringComparison.Ordinal)
                && !peek.Contains("record.EnteredAt =", StringComparison.Ordinal)
                && !peek.Contains("record.State =", StringComparison.Ordinal)
                && !peek.Contains("record.AwaitingState =", StringComparison.Ordinal),
            "the diagnostic dwell read now mutates the records it reads");
        Require(source.Contains("CanonicalWallClock.IsReading", StringComparison.Ordinal),
            "a stamp taken without a clock is no longer detected before it is "
            + "subtracted");
    }

    private static void VerifyTheInstallIsSingleUngatedAndPaired()
    {
        string bootstrap = Uncommented(Native("Harmony/NativeHarmonyBootstrap.cs"));
        Require(bootstrap.Contains("PatchCanonicalWallClockGates(harmony, catalog);",
                    StringComparison.Ordinal),
            "the wall-clock substitutions are never installed");
        foreach (string fragment in new[]
                 {
                     "catalog.Get(\"" + EntryStampTargetId + "\")",
                     "catalog.Get(\"" + LiquidDecorTargetId + "\")",
                     "DeterministicStateDwellClockPatch.TargetMethods()",
                     "DeterministicCritterWallClockPatch.TargetMethods()",
                     "nameof(DeterministicStateDwellClockPatch.EntryStampPostfix)"
                 })
            Require(bootstrap.Contains(fragment, StringComparison.Ordinal),
                "the wall-clock install no longer contains " + fragment);

        // One method, so the writer and the readers cannot be installed apart.
        MethodDeclarationSyntax install = Syntax(
                Native("Harmony/NativeHarmonyBootstrap.cs"))
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method =>
                method.Identifier.ValueText == "PatchCanonicalWallClockGates");
        string body = Uncommented(install.ToString());
        Require(body.Contains("EntryStampPostfix", StringComparison.Ordinal)
                && body.Contains("DeterministicStateDwellClockPatch.Transpiler",
                    StringComparison.Ordinal)
                && body.Contains("DeterministicCritterWallClockPatch.Transpiler",
                    StringComparison.Ordinal)
                && body.Contains("DeterministicLiquidDecorVisibilityPatch.Transpiler",
                    StringComparison.Ordinal),
            "the entry stamp and its readers are no longer installed together");
        Require(!body.Contains("CanonicalSessionWindow", StringComparison.Ordinal),
            "the wall-clock install grew a session gate, which would let a "
            + "stamp and its subtraction land in different units");
    }

    /// <summary>
    /// The census row carries dwell, so "the patch worked" is distinguishable
    /// from "the patch moved the problem".
    /// </summary>
    /// <remarks>
    /// Parsed with DEBUG defined: the whole probe is inside <c>#if DEBUG</c>,
    /// and Roslyn treats an inactive branch as disabled text, so without the
    /// symbol every declaration below simply is not there.
    /// </remarks>
    private static void VerifyTheCensusRowCarriesDwell()
    {
        string watch = DebugTool("AgentControl/AgentCellSampleWatch.cs");
        SyntaxNode syntax = DebugSyntax(watch);
        MethodDeclarationSyntax describe = syntax.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "DescribeBehaviour");
        Require(Uncommented(describe.ToString())
                .Contains("DescribeDwell(navigator)", StringComparison.Ordinal),
            "the per-navigator census row no longer carries a dwell field");

        MethodDeclarationSyntax dwell = syntax.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "DescribeDwell");
        string body = Uncommented(dwell.ToString());
        // Through the canonical read, not through the property: the transpiler
        // rewrote the game's call sites and left the property alone, so asking
        // smi.timeinstate here would report the number the colony stopped using.
        Require(body.Contains("CanonicalStateDwell.Observe(", StringComparison.Ordinal)
                && body.Contains("out CanonicalDwellStamp stamp", StringComparison.Ordinal),
            "the census dwell is not read through the canonical replacement, or "
            + "no longer reports how the stamp it read was taken -- see "
            + "CanonicalDwellStampRegressionTests for why that marker is what "
            + "makes the residual difference attributable");
        Require(!body.Contains(".timeinstate", StringComparison.Ordinal),
            "the census dwell reads the raw wall-clock property");
        // And through the non-mutating one. TimeInState creates records, adopts
        // states and restamps; a probe calling it would advance the fallback
        // ahead of the game's next read, on whichever peer had sampling armed.
        Require(!body.Contains("TimeInState", StringComparison.Ordinal),
            "the census dwell uses the mutating read, so sampling changes the "
            + "colony it is sampling");
        // Cheap: this runs inside the canonical tick's critical path and an
        // audit already flagged the probe's weight.
        Require(!body.Contains("FindObjectsByType", StringComparison.Ordinal)
                && !body.Contains("GetSMI", StringComparison.Ordinal),
            "the census dwell added a scene scan to the canonical critical path");
        Require(body.Contains("TryGetComponent(out StateMachineController controller)",
                    StringComparison.Ordinal),
            "the census dwell no longer takes the navigator's own state machines");
    }

    private static void VerifyTheManifestCountsAndNamesBothSeams()
    {
        string manifest = File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native/Abi/NativeGameAbiManifest.cs"));
        Require(manifest.Contains("ExpectedInfrastructureTargetCount = 90",
                    StringComparison.Ordinal),
            "the ABI infrastructure inventory does not count both new seams");
        Require(manifest.Contains("\"" + EntryStampTargetId + "\"",
                    StringComparison.Ordinal)
                && manifest.Contains(
                    "Native StateMachine.BaseTransition.Register infrastructure target ",
                    StringComparison.Ordinal),
            "the manifest has no fail-closed check naming the entry stamp");
        Require(manifest.Contains("\"" + LiquidDecorTargetId + "\"",
                    StringComparison.Ordinal)
                && manifest.Contains(
                    "Native FallingWater.SpawnLiquidTopDecor infrastructure target ",
                    StringComparison.Ordinal),
            "the manifest has no fail-closed check naming the liquid decor read");

        string catalog = Uncommented(
            Native("Harmony/NativeHarmonyTargetCatalog.Abi.cs"));
        Require(catalog.Contains("\"" + EntryStampTargetId + "\"",
                    StringComparison.Ordinal)
                && catalog.Contains(".WithParameterNames(\"smi\")",
                    StringComparison.Ordinal),
            "the entry stamp target does not pin the argument Harmony binds by name");
        // The abstract getter must never become a catalog target: every catalog
        // target is swept for patchability and it has no body.
        Require(!catalog.Contains("timeinstate", StringComparison.Ordinal),
            "the abstract timeinstate declaration became a catalog target");
    }

    private static bool CallsBaseRegister(AssemblyDefinition game, string typeFullName)
    {
        TypeDefinition type = game.MainModule.Types.SelectMany(AllTypes)
            .SingleOrDefault(candidate => candidate.FullName == typeFullName)
            ?? throw new InvalidOperationException(typeFullName + " is gone");
        MethodDefinition register = Method(type, "Register");
        return register.Body.Instructions.Any(instruction =>
            instruction.OpCode == OpCodes.Call
            && instruction.Operand is MethodReference callee
            && callee.Name == "Register");
    }

    private static IEnumerable<string> Callers(
        AssemblyDefinition game, string declaringType, string methodName)
        => game.MainModule.Types.SelectMany(AllTypes)
            .SelectMany(type => type.Methods
                .Where(method => method.HasBody
                    && method.Body.Instructions.Any(instruction =>
                        instruction.Operand is MethodReference callee
                        && callee.Name == methodName
                        && callee.DeclaringType.FullName == declaringType))
                .Select(method => type.FullName + "::" + method.Name));

    /// <summary>
    /// Refuses the two shapes Mono shares one native code body across.
    /// </summary>
    private static void RequirePatchableShape(MethodDefinition method)
    {
        Require(method.HasBody, method.FullName + " has no IL to rewrite");
        Require(!method.HasGenericParameters,
            method.FullName + " is a generic method, which Mono shares one code "
            + "body for across instantiations");
        for (TypeDefinition declaring = method.DeclaringType;
             declaring != null;
             declaring = declaring.DeclaringType)
            Require(!declaring.HasGenericParameters,
                method.FullName + " is declared on generic " + declaring.FullName);
    }

    /// <summary>
    /// Extracts the clock's own property and runs it against a stub GameClock,
    /// so the pinned answers are the source's rather than a second
    /// implementation's.
    /// </summary>
    private static MethodInfo CompileClock(SyntaxNode clock)
    {
        PropertyDeclarationSyntax now = clock.DescendantNodes()
            .OfType<PropertyDeclarationSyntax>()
            .Single(property => property.Identifier.ValueText == "Now");
        // The sentinel travels with the property, because the whole assertion
        // is that the property answers with *that* value rather than with a
        // render clock -- a probe that redeclared it would be pinning the
        // test's own constant.
        FieldDeclarationSyntax unavailable = clock.DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Single(field => field.Declaration.Variables
                .Any(variable => variable.Identifier.ValueText == "Unavailable"));
        string source =
            "public class GameClock { public static GameClock Instance;"
            + "public float Value; public float GetTime() => Value; }"
            + "public static class Probe {"
            + Public(unavailable.ToString())
            + Public(now.ToString())
            + "public static float Sample(bool present, float value){"
            + "GameClock.Instance = present"
            + " ? new GameClock { Value = value } : null; return Now; } }";
        return Emit(source, "Sample");
    }

    private static MethodInfo CompileIsReading(SyntaxNode clock)
    {
        MethodDeclarationSyntax reading = clock.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "IsReading");
        return Emit(
            "public static class Probe {" + Public(reading.ToString()) + "}",
            "IsReading");
    }

    private static string Public(string member)
        => member.Replace("internal const", "public const", StringComparison.Ordinal)
            .Replace("internal static", "public static", StringComparison.Ordinal);

    private static MethodInfo Emit(string source, string entryPoint)
    {
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create(
            "CanonicalWallClock_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success,
            "wall-clock extraction failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod(entryPoint)!;
    }

    /// <summary>
    /// Read as metadata, not loaded: Cecil opens the file, so this neither
    /// pulls a Unity assembly into the test process nor needs the game to run.
    /// </summary>
    private static AssemblyDefinition ReadGameAssembly(string fileName)
    {
        string path = Path.Combine(ModAssemblyFixture.ResolveGameLibs(), fileName);
        Require(File.Exists(path),
            "the installed game assembly is not at " + path
            + "; point ONI_GAME_LIBS at the game's Managed folder");
        return AssemblyDefinition.ReadAssembly(path);
    }

    private static IEnumerable<TypeDefinition> AllTypes(TypeDefinition type)
        => new[] { type }.Concat(type.NestedTypes.SelectMany(AllTypes));

    private static TypeDefinition Type(AssemblyDefinition assembly, string name)
        => assembly.MainModule.GetType(name)
            ?? throw new InvalidOperationException(
                name + " is gone from " + assembly.Name.Name);

    private static TypeDefinition Nested(TypeDefinition declaring, string name)
        => declaring.NestedTypes.SingleOrDefault(type => type.Name == name)
            ?? throw new InvalidOperationException(
                declaring.FullName + " no longer declares " + name);

    private static MethodDefinition Method(TypeDefinition type, string name)
        => type.Methods.SingleOrDefault(method => method.Name == name)
            ?? throw new InvalidOperationException(
                type.FullName + " no longer declares exactly one " + name);

    private static string Native(string relative)
        => File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native", relative));

    private static string DebugTool(string relative)
        => File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/DebugTools", relative));

    private static SyntaxNode Syntax(string source)
        => CSharpSyntaxTree.ParseText(source).GetRoot();

    private static SyntaxNode DebugSyntax(string source)
        => CSharpSyntaxTree.ParseText(
                source, new CSharpParseOptions(preprocessorSymbols: ["DEBUG"]))
            .GetRoot();

    /// <summary>
    /// The same source with every comment replaced by whitespace.
    /// </summary>
    /// <remarks>
    /// Every negative assertion here reads this rather than the raw file. The
    /// remarks in these files quote the identifiers being asserted absent --
    /// Time.time, stateEnterTime, NaN, CanonicalSessionWindow -- and a test in
    /// this suite's neighbourhood once matched a doc comment and passed while
    /// the code said the opposite.
    /// </remarks>
    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
