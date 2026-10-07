using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the two halves of the search-timer work: the per-entity key the three
/// critter monitors offset their first deadline by, and the per-window draw
/// count that says whether two peers took a different number of draws or the
/// same number of different kinds.
/// </summary>
/// <remarks>
/// The monitors are `CallAdultMonitor`, `SeedPlantingMonitor` and
/// `ClimbableTreeMonitor`. Each `Instance` constructor calls its own Refresh
/// method, and each Refresh takes one `UnityEngine.Random.value` to place a
/// deadline inside an authored interval. Construction is reflective and happens
/// at prefab init -- `KPrefabID.OnPrefabInit` reaches `CreateSMIS` -- so a
/// critter materialised by a world load used to take that draw from this
/// process's render-dependent stream. A finite canonical clock preserves the
/// divergent offset; an unavailable clock's negative infinity absorbs it.
/// Unassigned identities now use a fixed monitor offset, while assigned ones
/// retain the entity hash.
///
/// What this suite exists to keep true is narrower than that sentence, and
/// deliberately so. The substitution is gated on
/// CanonicalSubStepWindow.IsDriving, because inside a sub-step the shared
/// stream has already been reseeded from canonical coordinates and is the more
/// trustworthy of the two numbers: `KPrefabID.NextUniqueID` is seeded from
/// KPlayerPrefs one load late, so ids of entities created after a load are not
/// guaranteed equal across peers. Taking the seeded draw away from a critter
/// hatched during play would trade a canonical number for a possibly divergent
/// one. The gate is therefore load-bearing and is pinned here.
/// </remarks>
internal static class CanonicalSearchTimerOffsetRegressionTests
{
    private const string CallAdultTargetId = "critter.call-adult-refresh";
    private const string SeedPlantingTargetId = "critter.seed-search-refresh";
    private const string ClimbableTreeTargetId = "critter.tree-search-refresh";
    private const string RangeIntTargetId = "random.range-int";
    private const string UnitCircleTargetId = "random.inside-unit-circle";

    internal static void Verify()
    {
        VerifyTheDrawIsTakenFromTheConstructorAtPrefabInit();
        VerifyEachMonitorHoldsExactlyOneDrawAndItsAuthoredInterval();
        VerifyTheThreeTargetsArePatchableAndNonGeneric();
        VerifyTheSubstitutionIsExactAndFailsClosed();
        VerifyTheEntityKeyAndFixedUnassignedOffset();
        VerifyTheGateIsTheSubStepFlagAndNotTheSessionWindow();
        VerifyTheDerivedOffsetIsAUniformUnitInterval();
        VerifyOnlyTwoRandomEntryPointsHaveBodies();
        VerifyTheCountedTargetsArePatchableAndNonGeneric();
        VerifyCountingHappensOnlyInsideTheSubStepWindow();
        VerifyTheCountIsPerWindowAndReportOnly();
        VerifyTheManifestCountsAndNamesEveryNewSeam();
    }

    /// <summary>
    /// The reason the draw is not covered by any seeded window on the path that
    /// matters: it is taken from a constructor reached at prefab init.
    /// </summary>
    /// <remarks>
    /// Three IL facts, all read from the installed assembly rather than
    /// asserted from memory. `KPrefabID.OnPrefabInit` reaches `CreateSMIS`;
    /// `StateMachineController.CreateSMIS` reaches `CreateSMI`; and each
    /// monitor's `Instance..ctor` calls its own Refresh. The first is the one
    /// that makes this a load-time draw rather than a spawn-time one, and it is
    /// the fact a reader is most likely to assume the other way round.
    /// </remarks>
    private static void VerifyTheDrawIsTakenFromTheConstructorAtPrefabInit()
    {
        using AssemblyDefinition firstPass = ReadFirstPassAssembly();
        MethodDefinition prefabInit = Method(
            Type(firstPass, "KPrefabID"), "OnPrefabInit");
        Require(Calls(prefabInit, "CreateSMIS"),
            "KPrefabID.OnPrefabInit no longer reaches CreateSMIS, so the "
            + "search-timer draw may no longer be a prefab-init draw");

        using AssemblyDefinition game = ReadGameAssembly();
        MethodDefinition createSmis = Method(
            Type(game, "StateMachineController"), "CreateSMIS");
        Require(Calls(createSmis, "CreateSMI"),
            "StateMachineController.CreateSMIS no longer constructs the SMIs");

        foreach ((string monitor, string refresh) in Monitors())
        {
            TypeDefinition instance = Nested(Type(game, monitor), "Instance");
            MethodDefinition constructor = instance.Methods
                .Single(method => method.Name == ".ctor");
            Require(Calls(constructor, refresh),
                monitor + ".Instance no longer stamps its deadline from its "
                + "own constructor, so the world-load draw this repairs may be "
                + "gone or may have moved");
        }
    }

    /// <summary>
    /// One draw per monitor, and the interval around it is the game's own.
    /// </summary>
    /// <remarks>
    /// The substitution replaces the `Random.value` call and nothing else, so
    /// the range is preserved by construction rather than by restating it. What
    /// has to stay true for that to hold is that there is exactly one draw to
    /// replace and that the surrounding arithmetic still reads the monitor's
    /// own Def fields: [callMinInterval, callMaxInterval) = [120, 240) seconds
    /// for CallAdultMonitor, [searchMinInterval, searchMaxInterval) = [60, 300)
    /// for SeedPlantingMonitor and [60, 120) for ClimbableTreeMonitor.
    ///
    /// The authored numbers are checked too, from the Def field initialisers,
    /// because a range that moved is a behaviour change this repair must not be
    /// blamed for and must not hide.
    /// </remarks>
    private static void VerifyEachMonitorHoldsExactlyOneDrawAndItsAuthoredInterval()
    {
        using AssemblyDefinition game = ReadGameAssembly();
        foreach ((string monitor, string refresh) in Monitors())
        {
            MethodDefinition method = Method(
                Nested(Type(game, monitor), "Instance"), refresh);
            Require(DrawCount(method) == 1,
                monitor + "." + refresh + " no longer holds exactly one "
                + "UnityEngine.Random call, so the substitution cannot be "
                + "attributed to the search timer alone");
            Require(method.Body.Instructions.Any(instruction =>
                    instruction.Operand is MethodReference callee
                    && callee.DeclaringType.FullName == "UnityEngine.Random"
                    && callee.Name == "get_value"),
                monitor + "." + refresh + " no longer draws Random.value");
            Require(method.Body.Instructions.Any(instruction =>
                    instruction.Operand is FieldReference field
                    && field.Name.EndsWith("MinInterval", StringComparison.Ordinal))
                && method.Body.Instructions.Any(instruction =>
                    instruction.Operand is FieldReference field
                    && field.Name.EndsWith("MaxInterval", StringComparison.Ordinal)),
                monitor + "." + refresh + " no longer scales the draw by its "
                + "own authored interval");
        }

        AssertAuthoredInterval(game, "CallAdultMonitor",
            "callMinInterval", 120f, "callMaxInterval", 240f);
        AssertAuthoredInterval(game, "SeedPlantingMonitor",
            "searchMinInterval", 60f, "searchMaxInterval", 300f);
        AssertAuthoredInterval(game, "ClimbableTreeMonitor",
            "searchMinInterval", 60f, "searchMaxInterval", 120f);
    }

    /// <summary>
    /// The two shapes Mono shares one native code body across, refused for the
    /// three timer seams.
    /// </summary>
    /// <remarks>
    /// Not decoration. All three monitors derive from
    /// `GameStateMachine&lt;,,,&gt;`; what makes these methods patchable is
    /// that each `Instance` is its own non-generic nested class of its own
    /// non-generic monitor and declares the method itself. A refactor that
    /// pulled Refresh up into the generic base would leave a target Mono shares
    /// across every instantiation, which is the failure that once stalled this
    /// project's host in HostLoading forever.
    /// </remarks>
    private static void VerifyTheThreeTargetsArePatchableAndNonGeneric()
    {
        using AssemblyDefinition game = ReadGameAssembly();
        foreach ((string monitor, string refresh) in Monitors())
            RequirePatchableShape(
                Method(Nested(Type(game, monitor), "Instance"), refresh));

        string body = RegisterInfrastructureBody();
        foreach (string targetId in new[]
                 {
                     CallAdultTargetId, SeedPlantingTargetId, ClimbableTreeTargetId
                 })
            Require(body.Contains("\"" + targetId + "\"", StringComparison.Ordinal),
                targetId + " is not a catalog infrastructure target");
        Require(body.Contains("typeof(CallAdultMonitor.Instance)",
                    StringComparison.Ordinal)
                && body.Contains("typeof(SeedPlantingMonitor.Instance)",
                    StringComparison.Ordinal)
                && body.Contains("typeof(ClimbableTreeMonitor.Instance)",
                    StringComparison.Ordinal),
            "the timer targets are not declared on the three Instance types");

        string install = Uncommented(
            Native("Harmony/NativeHarmonyBootstrap.cs"));
        Require(install.Contains(
                    "PatchCanonicalSearchTimerOffsets(harmony, catalog);",
                    StringComparison.Ordinal),
            "the search-timer substitution is never installed");
        foreach (string targetId in new[]
                 {
                     CallAdultTargetId, SeedPlantingTargetId, ClimbableTreeTargetId
                 })
            Require(install.Contains("\"" + targetId + "\"", StringComparison.Ordinal),
                "the install does not take " + targetId + " from the catalog");
        Require(install.Contains("catalog.Get(targetId)", StringComparison.Ordinal),
            "the install resolves its targets outside the catalog");
    }

    /// <summary>
    /// Exactly one substitution per target, asserted at bind and again at
    /// rewrite.
    /// </summary>
    private static void VerifyTheSubstitutionIsExactAndFailsClosed()
    {
        string patch = Uncommented(
            Native("Harmony/NativeSearchTimerOffsetPatch.cs"));
        Require(patch.Contains("ExpectedDrawCallCount = 1", StringComparison.Ordinal),
            "the substitution no longer requires exactly one draw per target");
        Require(patch.Contains("PatchProcessor.GetOriginalInstructions",
                    StringComparison.Ordinal),
            "the bind no longer counts the draws in the original body");
        Require(patch.Contains("throw new InvalidOperationException", StringComparison.Ordinal)
                && patch.Contains("rewrote ", StringComparison.Ordinal),
            "the transpiler no longer fails the install when its substitution "
            + "count is wrong");
        Require(patch.Contains("IsGenericMethod", StringComparison.Ordinal)
                && patch.Contains("IsGenericType", StringComparison.Ordinal),
            "the bind no longer refuses the generic shapes Mono shares a code "
            + "body across");
        // The salts have to be literals in the emitted call: a hash keyed on a
        // metadata token or a reflection ordering would differ between two
        // machines that loaded the same colony.
        Require(patch.Contains("OpCodes.Ldc_I4, salt", StringComparison.Ordinal),
            "the monitor salt is no longer emitted as a literal");
    }

    /// <summary>
    /// Assigned ids retain their entity offset; unassigned ids use a fixed
    /// monitor offset without consuming the process's random stream.
    /// </summary>
    private static void VerifyTheEntityKeyAndFixedUnassignedOffset()
    {
        string offset = Uncommented(
            Native("Simulation/CanonicalSearchTimerOffset.cs"));
        Require(offset.Contains("prefab.InstanceID", StringComparison.Ordinal),
            "the search-timer offset no longer derives from "
            + "KPrefabID.InstanceID");
        Require(offset.Contains("KPrefabID.InvalidInstanceID", StringComparison.Ordinal)
                && offset.Contains("instanceId != 0", StringComparison.Ordinal),
            "the -1 sentinel and the unassigned 0 are no longer both refused");
        Require(!offset.Contains("GetInstanceID", StringComparison.Ordinal),
            "the offset fell back to Unity's per-process instance id, which is "
            + "the very quantity this replaces");
        MethodInfo sample = CompileTimerBranches();
        MethodInfo fraction = CompileFraction();
        foreach (int salt in new[] { 1, 2, 3 })
        {
            float fixedOffset = (float)fraction.Invoke(null, new object[] { 0, salt })!;
            float entityOffset = (float)fraction.Invoke(null, new object[] { 12345, salt })!;
            foreach (float nativeDraw in new[] { 0.125f, 0.875f })
            {
                foreach (int id in new[] { 0, -1 })
                {
                    var unassigned = (float[])sample.Invoke(null,
                        new object[] { false, id, salt, nativeDraw })!;
                    Require(unassigned[0] == fixedOffset && unassigned[1] == 0f
                            && unassigned[2] == 1f,
                        "unassigned timer consumed process random or lost its fixed monitor offset");
                }
                var keyed = (float[])sample.Invoke(null,
                    new object[] { false, 12345, salt, nativeDraw })!;
                Require(keyed[0] == entityOffset && keyed[1] == 0f && keyed[2] == 0f,
                    "assigned entity timer lost its hash or consumed process random");
                foreach (int id in new[] { 0, 12345 })
                {
                    var driving = (float[])sample.Invoke(null,
                        new object[] { true, id, salt, nativeDraw })!;
                    Require(driving[0] == nativeDraw && driving[1] == 1f
                            && driving[2] == 0f,
                        "canonical substep must consume exactly one original random draw");
                }
            }
        }
        Require(offset.Contains("_unkeyedReports >= 8", StringComparison.Ordinal),
            "the unkeyed report is no longer bounded");
        Require(Uncommented(Native("NativeWorldLifecycleAdapter.cs"))
                .Contains("CanonicalSearchTimerOffset.Reset();",
                    StringComparison.Ordinal),
            "the report budget is no longer reset per world");
    }

    /// <summary>
    /// The gate, and the one it must never be.
    /// </summary>
    /// <remarks>
    /// CanonicalSessionWindow.IsOpen is true throughout a joiner's world load,
    /// which is precisely when these constructors run. Treating that as a
    /// driving window would keep the process random draw during loading even
    /// though no canonical substep has seeded it. Only the substep flag permits
    /// consuming that stream; outside it an unassigned id uses the fixed offset.
    /// </remarks>
    private static void VerifyTheGateIsTheSubStepFlagAndNotTheSessionWindow()
    {
        string offset = Uncommented(
            Native("Simulation/CanonicalSearchTimerOffset.cs"));
        Require(offset.Contains("CanonicalSubStepWindow.IsDriving",
                    StringComparison.Ordinal),
            "the search-timer offset is no longer gated on the sub-step window");
        Require(!offset.Contains("CanonicalSessionWindow", StringComparison.Ordinal),
            "the search-timer offset is gated on the session window, which is "
            + "true throughout a world load");
        string count = Uncommented(Native("Simulation/CanonicalDrawCount.cs"));
        Require(count.Contains("CanonicalSubStepWindow.IsDriving",
                    StringComparison.Ordinal)
                && !count.Contains("CanonicalSessionWindow", StringComparison.Ordinal),
            "the draw counter is gated on something other than the sub-step "
            + "window");
    }

    /// <summary>
    /// The derived number is a unit interval and spreads across it, run against
    /// the production hash.
    /// </summary>
    /// <remarks>
    /// Extracted and compiled rather than restated, so a change to the mix or
    /// to the 24-bit width is measured here rather than discovered as a
    /// population of critters whose timers cluster. The spread check is coarse
    /// on purpose: it is a smoke test for a hash that collapsed, not a
    /// statistical claim.
    /// </remarks>
    private static void VerifyTheDerivedOffsetIsAUniformUnitInterval()
    {
        MethodInfo fraction = CompileFraction();
        var buckets = new int[8];
        for (int id = 1; id <= 4096; id++)
        {
            var value = (float)fraction.Invoke(null, new object[] { id, 1 })!;
            Require(value >= 0f && value < 1f,
                "the derived search-timer offset left [0, 1): " + value);
            buckets[(int)(value * 8f)]++;
        }
        Require(buckets.All(count => count > 4096 / 32),
            "the derived search-timer offset collapsed into part of its range: "
            + string.Join(", ", buckets));
        // Salted per monitor, so one entity's three timers are not the same
        // fraction of three different intervals.
        var first = (float)fraction.Invoke(null, new object[] { 12345, 1 })!;
        var second = (float)fraction.Invoke(null, new object[] { 12345, 2 })!;
        var third = (float)fraction.Invoke(null, new object[] { 12345, 3 })!;
        Require(first != second && second != third && first != third,
            "the monitor salt no longer separates one entity's three timers");
    }

    /// <summary>
    /// Which UnityEngine.Random entry points can be counted at all.
    /// </summary>
    /// <remarks>
    /// This is the assertion behind the coverage claim, and it is the one a
    /// reader should distrust most, so it is read from the installed
    /// UnityEngine.CoreModule rather than asserted. `Range(int, int)` and the
    /// `insideUnitCircle` getter have managed bodies. `value` and
    /// `Range(float, float)` are InternalCall with no body: Harmony has no IL
    /// to rewrite and NativeAbiTargetFact refuses them as
    /// "native-or-internal-call". The game calls exactly these four, so the
    /// counter sees 205 of 376 call sites and cannot see the other 171 -- which
    /// is why a matching count is not evidence of agreement and only a
    /// differing count is evidence of disagreement.
    /// </remarks>
    private static void VerifyOnlyTwoRandomEntryPointsHaveBodies()
    {
        using AssemblyDefinition core = ReadUnityCoreAssembly();
        TypeDefinition random = Type(core, "UnityEngine.Random");
        Require(Method(random, "Range", 2, "System.Int32").HasBody,
            "UnityEngine.Random.Range(int, int) lost its managed body, so the "
            + "draw counter can no longer be installed on it");
        Require(Method(random, "get_insideUnitCircle", 0).HasBody,
            "UnityEngine.Random.insideUnitCircle lost its managed body");
        Require(!Method(random, "get_value", 0).HasBody,
            "UnityEngine.Random.value gained a managed body -- the counter's "
            + "coverage claim is now understated and 56 call sites could be "
            + "counted");
        Require(!Method(random, "Range", 2, "System.Single").HasBody,
            "UnityEngine.Random.Range(float, float) gained a managed body -- "
            + "115 more call sites could now be counted");

        // The call-site census the coverage claim is stated from, recomputed so
        // that a game update which moved it fails here rather than leaving a
        // stale percentage in a comment.
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (AssemblyDefinition assembly in new[]
                 { ReadGameAssembly(), ReadFirstPassAssembly() })
            using (assembly)
                foreach (TypeDefinition type in assembly.MainModule.GetTypes())
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    foreach (Mono.Cecil.Cil.Instruction instruction
                             in method.Body.Instructions)
                    {
                        if (instruction.Operand is not MethodReference callee
                            || callee.DeclaringType.FullName != "UnityEngine.Random")
                            continue;
                        string key = callee.Name + "/" + callee.Parameters.Count;
                        counts[key] = counts.TryGetValue(key, out int seen)
                            ? seen + 1 : 1;
                    }
                }
        Require(counts.Keys.OrderBy(key => key, StringComparer.Ordinal)
                .SequenceEqual(new[]
                {
                    "Range/2", "get_insideUnitCircle/0", "get_value/0"
                }),
            "the game now calls a UnityEngine.Random entry point this coverage "
            + "claim has not been reasoned about: "
            + string.Join(", ", counts.Keys.OrderBy(k => k, StringComparer.Ordinal)));
    }

    private static void VerifyTheCountedTargetsArePatchableAndNonGeneric()
    {
        using AssemblyDefinition core = ReadUnityCoreAssembly();
        TypeDefinition random = Type(core, "UnityEngine.Random");
        RequirePatchableShape(Method(random, "Range", 2, "System.Int32"));
        RequirePatchableShape(Method(random, "get_insideUnitCircle", 0));

        string body = RegisterInfrastructureBody();
        foreach (string targetId in new[] { RangeIntTargetId, UnitCircleTargetId })
            Require(body.Contains("\"" + targetId + "\"", StringComparison.Ordinal),
                targetId + " is not a catalog infrastructure target");
        Require(body.Contains(".AsPropertyGetter()", StringComparison.Ordinal),
            "the insideUnitCircle target is not declared as a property getter, "
            + "so an exact resolve cannot match the compiler's accessor");

        string install = Uncommented(Native("Harmony/NativeHarmonyBootstrap.cs"));
        Require(install.Contains("PatchCanonicalDrawCount(harmony, catalog);",
                    StringComparison.Ordinal),
            "the draw counter is never installed");
        Require(install.Contains("nameof(CanonicalDrawCountPrefix)",
                    StringComparison.Ordinal),
            "the draw counter is installed without its prefix");
    }

    /// <summary>
    /// The counter's own gate and bracket test, run against stand-ins.
    /// </summary>
    /// <remarks>
    /// Compiled from the production body rather than restated. Two properties
    /// matter and neither is visible from the source text alone: a rendered
    /// frame counts nothing, and a draw the presentation bracket is about to
    /// rewind counts nothing either -- that draw leaves the window's closing
    /// state untouched, so counting it would report a count difference with no
    /// state difference behind it, which is the one conclusion this observation
    /// exists to support.
    /// </remarks>
    private static void VerifyCountingHappensOnlyInsideTheSubStepWindow()
    {
        MethodInfo sample = CompileCounter();
        Require(Counted(sample, driving: false, bracketed: false)[0] == 0,
            "a rendered frame now pays for counted draws");
        Require(Counted(sample, driving: true, bracketed: true)[0] == 0,
            "draws the presentation bracket rewinds are being counted");
        int[] inside = Counted(sample, driving: true, bracketed: false);
        Require(inside[0] == 5,
            "draws inside a canonical sub-step are no longer counted");
        // The second take on the same probe, so one window's draws cannot be
        // handed to the next.
        Require(inside[1] == 0, "the counter no longer zeroes on take");
    }

    /// <summary>
    /// The count is per window, and it is an observation rather than a verdict.
    /// </summary>
    private static void VerifyTheCountIsPerWindowAndReportOnly()
    {
        string observation = Uncommented(
            Native("Simulation/CanonicalRandomWindowObservation.cs"));
        Require(observation.Contains(
                    "private static readonly int[] Counts = new int[MaxWindowsPerTick];",
                    StringComparison.Ordinal),
            "the draw counts are no longer kept per window slot");
        Require(observation.Contains("int drawn = CanonicalDrawCount.Take();",
                    StringComparison.Ordinal),
            "the window close no longer takes the window's draw count");
        // Taken before the saturation return, so a dropped fourteenth window
        // cannot hand its draws to the next tick's first one.
        int take = observation.IndexOf("int drawn = CanonicalDrawCount.Take();",
            StringComparison.Ordinal);
        int saturate = observation.IndexOf("if (_count >= MaxWindowsPerTick) return;",
            StringComparison.Ordinal);
        Require(take > 0 && saturate > take,
            "the draw count is taken after the saturation return, so a dropped "
            + "window's draws leak into the next one");

        string port = Uncommented(
            Native("Simulation/NativeCanonicalSimulationStatePort.cs"));
        int observations = port.IndexOf("ObservationContributors", StringComparison.Ordinal);
        int split = port.IndexOf("SplitContributors", StringComparison.Ordinal);
        Require(observations > 0 && split > observations,
            "the contributor lists moved, so this suite can no longer tell "
            + "which one the window entries are in");
        string between = port.Substring(observations, split - observations);
        Require(between.Contains("CanonicalRandomWindowObservation.Contributors",
                    StringComparison.Ordinal),
            "the window entries -- and with them the draw count -- are no "
            + "longer in the report-only observation channel, so a differing "
            + "count would now end the session");
    }

    private static void VerifyTheManifestCountsAndNamesEveryNewSeam()
    {
        string manifest = File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native/Abi/NativeGameAbiManifest.cs"));
        Require(manifest.Contains("ExpectedInfrastructureTargetCount = 90",
                    StringComparison.Ordinal),
            "the ABI infrastructure inventory does not count the three timer "
            + "seams and the two counted draws");
        foreach (string targetId in new[]
                 {
                     CallAdultTargetId, SeedPlantingTargetId, ClimbableTreeTargetId,
                     RangeIntTargetId, UnitCircleTargetId
                 })
            Require(manifest.Contains("\"" + targetId + "\"", StringComparison.Ordinal),
                "the manifest does not require " + targetId + " by name");
        Require(manifest.Contains(
                    "Native critter search-timer infrastructure target is ",
                    StringComparison.Ordinal)
                && manifest.Contains(
                    "Native counted draw infrastructure target is ",
                    StringComparison.Ordinal),
            "the manifest has no fail-closed check for the new seams");
        // Patchability by name, not merely presence: a target that quietly
        // became an internal call would leave a counter reporting zero, and
        // zero reads as agreement.
        Require(manifest.Contains("is unpatchable: ", StringComparison.Ordinal),
            "the manifest no longer refuses an unpatchable new seam");
    }

    private static void AssertAuthoredInterval(
        AssemblyDefinition game,
        string monitor,
        string minField,
        float minimum,
        string maxField,
        float maximum)
    {
        TypeDefinition def = Nested(Type(game, monitor), "Def");
        MethodDefinition constructor = def.Methods
            .Single(method => method.Name == ".ctor");
        float? min = null;
        float? max = null;
        float? pending = null;
        foreach (Mono.Cecil.Cil.Instruction instruction in constructor.Body.Instructions)
        {
            if (instruction.OpCode == Mono.Cecil.Cil.OpCodes.Ldc_R4)
                pending = (float)instruction.Operand;
            else if (instruction.Operand is FieldReference field && pending.HasValue)
            {
                if (field.Name == minField) min = pending;
                if (field.Name == maxField) max = pending;
                pending = null;
            }
        }
        Require(min == minimum && max == maximum,
            monitor + "'s authored interval moved from [" + minimum + ", "
            + maximum + ") to [" + min + ", " + max + "); the substitution "
            + "preserves whatever range the game declares, so this is a "
            + "behaviour change to account for rather than to inherit");
    }

    private static int[] Counted(MethodInfo sample, bool driving, bool bracketed)
        => (int[])sample.Invoke(null, new object[] { driving, bracketed, 5 })!;

    /// <summary>
    /// The production hash, compiled on its own.
    /// </summary>
    private static MethodInfo CompileFraction()
    {
        SyntaxNode offset = Read("Simulation/CanonicalSearchTimerOffset.cs");
        string source =
            "public static class Probe {"
            + Public(Member(offset, "Fraction"))
            + Public(Member(offset, "Mix"))
            + " }";
        return Emit(source, "Fraction");
    }

    // Extracts the production branch logic and hash. Only the environment
    // (window, Unity random, identity lookup and logger) is represented by stubs.
    private static MethodInfo CompileTimerBranches()
    {
        SyntaxNode offset = Read("Simulation/CanonicalSearchTimerOffset.cs");
        string source = """
            public static class CanonicalSubStepWindow { public static bool IsDriving; }
            public static class Random {
                public static float Next; public static int Draws;
                public static float value { get { Draws++; return Next; } }
            }
            public class StateMachine { public class Instance { public int Id; } }
            public static class Probe {
                private static int reports;
                private static bool TryReadInstanceId(StateMachine.Instance smi, out int id) {
                    id = smi.Id; return id != 0 && id != -1;
                }
                private static void Report(StateMachine.Instance smi, int salt) { reports++; }
                public static float[] Sample(bool driving, int id, int salt, float next) {
                    CanonicalSubStepWindow.IsDriving = driving;
                    Random.Next = next; Random.Draws = 0; reports = 0;
                    float value = UnitInterval(new StateMachine.Instance { Id = id }, salt);
                    return new[] { value, (float)Random.Draws, (float)reports };
                }
            """
            + Public(Member(offset, "UnitInterval"))
            + Public(Member(offset, "Fraction"))
            + Public(Member(offset, "Mix")) + "}";
        return Emit(source, "Sample");
    }

    /// <summary>
    /// The counter's own body, over stand-in gates.
    /// </summary>
    private static MethodInfo CompileCounter()
    {
        SyntaxNode count = Read("Simulation/CanonicalDrawCount.cs");
        string field = count.DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Single(declaration => declaration.Declaration.Variables
                .Any(variable => variable.Identifier.ValueText == "_drawn"))
            .ToString();
        string source =
            "public static class CanonicalSubStepWindow { public static bool IsDriving; }"
            + "public static class CanonicalPresentationDrawBracket {"
            + " public static bool IsBracketed; }"
            + "public static class Probe {"
            + Public(field)
            + Public(Member(count, "Note"))
            + Public(Member(count, "Take"))
            + " public static int[] Sample(bool driving, bool bracketed, int draws){"
            + "  _drawn = 0;"
            + "  CanonicalSubStepWindow.IsDriving = driving;"
            + "  CanonicalPresentationDrawBracket.IsBracketed = bracketed;"
            + "  for (int index = 0; index < draws; index++) Note();"
            + "  return new[]{ Take(), Take() }; } }";
        return Emit(source, "Sample");
    }

    private static (string Monitor, string Refresh)[] Monitors()
        => new[]
        {
            ("CallAdultMonitor", "RefreshCallTime"),
            ("SeedPlantingMonitor", "RefreshSearchTime"),
            ("ClimbableTreeMonitor", "RefreshSearchTime"),
        };

    private static string RegisterInfrastructureBody()
        => Uncommented(CSharpSyntaxTree
            .ParseText(Native("Harmony/NativeHarmonyTargetCatalog.Abi.cs"))
            .GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method =>
                method.Identifier.ValueText == "RegisterInfrastructureTargets")
            .ToString());

    private static bool Calls(MethodDefinition method, string calleeName)
        => method.HasBody && method.Body.Instructions.Any(instruction =>
            instruction.Operand is MethodReference callee
            && callee.Name == calleeName);

    private static int DrawCount(MethodDefinition method)
        => !method.HasBody
            ? 0
            : method.Body.Instructions.Count(instruction =>
                instruction.Operand is MethodReference callee
                && callee.DeclaringType.FullName == "UnityEngine.Random");

    private static void RequirePatchableShape(MethodDefinition method)
    {
        Require(method.HasBody, method.FullName + " has no IL to patch");
        Require(!method.HasGenericParameters,
            method.FullName + " is a generic method, which Mono shares one "
            + "code body for across instantiations");
        for (TypeDefinition? declaring = method.DeclaringType;
             declaring != null;
             declaring = declaring.DeclaringType)
            Require(!declaring.HasGenericParameters,
                method.FullName + " is declared on generic " + declaring.FullName);
    }

    private static string Member(SyntaxNode node, string name)
        => node.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name)
            .ToString();

    private static string Public(string member)
        => member.Replace("private const", "public const", StringComparison.Ordinal)
            .Replace("private static", "public static", StringComparison.Ordinal)
            .Replace("internal const", "public const", StringComparison.Ordinal)
            .Replace("internal static", "public static", StringComparison.Ordinal);

    private static MethodInfo Emit(string source, string entryPoint)
    {
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create(
            "CanonicalSearchTimerOffset_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success,
            "search-timer extraction failed: "
            + string.Join("; ", result.Diagnostics));
        return Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod(entryPoint)!;
    }

    private static AssemblyDefinition ReadGameAssembly()
        => ReadAssembly("Assembly-CSharp.dll");

    private static AssemblyDefinition ReadFirstPassAssembly()
        => ReadAssembly("Assembly-CSharp-firstpass.dll");

    private static AssemblyDefinition ReadUnityCoreAssembly()
        => ReadAssembly("UnityEngine.CoreModule.dll");

    private static AssemblyDefinition ReadAssembly(string fileName)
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

    private static TypeDefinition Nested(TypeDefinition type, string name)
        => type.NestedTypes.SingleOrDefault(nested => nested.Name == name)
            ?? throw new InvalidOperationException(
                type.FullName + " no longer declares a nested " + name);

    private static MethodDefinition Method(TypeDefinition type, string name)
        => type.Methods.SingleOrDefault(method => method.Name == name)
            ?? throw new InvalidOperationException(
                type.FullName + " no longer declares exactly one " + name);

    private static MethodDefinition Method(
        TypeDefinition type, string name, int parameterCount)
        => type.Methods.SingleOrDefault(method =>
                method.Name == name && method.Parameters.Count == parameterCount)
            ?? throw new InvalidOperationException(
                type.FullName + " no longer declares exactly one " + name
                + " taking " + parameterCount + " argument(s)");

    private static MethodDefinition Method(
        TypeDefinition type, string name, int parameterCount, string parameterType)
        => type.Methods.SingleOrDefault(method =>
                method.Name == name
                && method.Parameters.Count == parameterCount
                && method.Parameters.All(parameter =>
                    parameter.ParameterType.FullName == parameterType))
            ?? throw new InvalidOperationException(
                type.FullName + " no longer declares exactly one " + name
                + " taking " + parameterCount + " " + parameterType);

    private static string Native(string relative)
        => File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native", relative));

    private static SyntaxNode Read(string relative)
        => CSharpSyntaxTree.ParseText(Native(relative)).GetRoot();

    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
