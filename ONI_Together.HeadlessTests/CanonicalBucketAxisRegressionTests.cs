using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the sub-tick an entity is updated on to its updater's name, and pins
/// the two seams that reach it to shapes Mono can actually patch.
/// </summary>
/// <remarks>
/// Two registration counters decide the sub-tick --
/// <c>SimAndRenderScheduler.Entry.nextBucketIdx</c> and
/// <c>StateMachine.UpdateAction.nextBucketIdx</c>, the latter spent inside
/// <c>StateMachine&lt;,,,&gt;.GenericInstance.PushState</c> -- and both count
/// registrations in this process. A host that simulated into a colony and a
/// joiner that loaded the same colony register in different orders, which was
/// measured inside one canonical seal as a <c>Rot</c> instance in slot 8 against
/// slot 6, three <c>UpdateReachability</c> monitors one slot apart, and every
/// DivergentBeetle's calorie total differing by exactly one update's worth.
///
/// Neither counter is patchable: one lives in a generic method and the other on
/// a generic declaring type, and Mono shares one native code body across every
/// reference-type instantiation of both. Patching the first was tried and threw
/// InvalidCastException out of <c>Game.OnSpawn</c>, leaving the host in
/// HostLoading for ever. So this suite pins the indirect route instead -- the
/// bucket-array size both cursors are taken modulo, and the slot the one
/// remaining bucket is placed in -- and pins that neither of the two shapes
/// that failed has quietly come back.
/// </remarks>
internal static class CanonicalBucketAxisRegressionTests
{
    private const string FrameCountTargetId = "scheduler.frame-count";
    private const string SlotTargetId = "scheduler.bucket-slot";
    private const string PatchType = "CanonicalBucketAxis";

    internal static void Verify()
    {
        VerifyBothTargetsAreNonGenericAndTheCountersAreNot();
        VerifyTheFrameCountHasOnlyBucketSizingCallers();
        VerifyTheGroupStillExposesWhatThePatchesRead();
        VerifyTheSlotIsAFunctionOfTheBucketName();
        VerifyNoProcessSeededHashReachesTheSlot();
        VerifyBothPatchesInstallTogetherAndUngated();
        VerifyTheSlotRowsRideTheCanonicalSeal();
        VerifyTheRowBudgetsAreSpentInCanonicalOrder();
        VerifyEveryRowBudgetIsRespent();
    }

    /// <summary>
    /// Two peers that armed sampling at different times keep their expensive
    /// row payloads on the same canonical ticks.
    /// </summary>
    /// <remarks>
    /// This is the reading the probe could not produce. The retention budget
    /// had already been re-keyed on canonical coordinates and the row payloads
    /// inside each snapshot had not, so `withSlots` was decided once, at
    /// capture, from a rank taken against whatever that process had retained by
    /// then -- and a host that armed sampling before the join point had spent
    /// its two slot-row seals and its one ordinal-row seal before the joiner
    /// took any. The measured result was 0 host-only rows against 96, 210 and
    /// 28 client-only, at every rate, at every paired tick: the host returned
    /// an empty payload and the client a full one, which reads as a divergence
    /// in the colony and is a divergence in the probe.
    ///
    /// Driven, not asserted about. The budget arithmetic is extracted from the
    /// production source and run over two arming histories -- a host sampling
    /// from long before the join point and a joiner that arms a few seals
    /// before it -- and what is compared is which ticks came out carrying rows.
    /// A rule that re-introduces a per-process quantity fails here whatever it
    /// is called.
    /// </remarks>
    private static void VerifyTheRowBudgetsAreSpentInCanonicalOrder()
    {
        const long JoinPoint = 900;
        const long Cadence = 30;
        Type probe = CompileBudget();
        // The host has been sealing since it opened the colony; the joiner arms
        // three seals before the join point. Both then seal on the same
        // canonical ticks, because both seal on canonical ticks.
        string host = SpendBudget(probe, JoinPoint, Cadence, 30, 1500);
        string joiner = SpendBudget(probe, JoinPoint, Cadence, 810, 1500);
        Require(host == joiner,
            "the row budgets are still spent in an order that depends on when "
            + "a peer armed sampling: the host kept rows on " + host
            + " and the joiner on " + joiner
            + ". A payload present on one side only is worth nothing.");
        // And spent where the acceptance reading is taken: the earliest seals
        // at or after the join point, never before it.
        Require(host == "retained=900,930,960,990,1020,1050,1080,1110;"
                + "placements=900,930,960,990;slots=900,930;ordinals=900;dispatchOrder=900",
            "the row budgets are not spent on the earliest seals at or after "
            + "the join point: " + host);
        // A peer that never reaches a join point still keeps its earliest
        // seals, which is what the budgets did before there was an anchor.
        Require(SpendBudget(probe, 0, Cadence, 30, 400)
                == "retained=30,60,90,120,150,180,210,240;"
                + "placements=30,60,90,120;slots=30,60;ordinals=30;dispatchOrder=30",
            "an unanchored session no longer keeps its earliest seals");

        // The same comparison three seals after the join point, which is where
        // the reading is actually taken. Holding the pre-anchor seals costs
        // eight more seals before the retained set is the join point's
        // neighbourhood, and until then the two peers hold different sets.
        Require(SpendBudget(probe, JoinPoint, Cadence, 30, 960)
                == SpendBudget(probe, JoinPoint, Cadence, 810, 960),
            "the seals retained just after the join point still depend on when "
            + "each peer armed sampling");
        Require(SpendBudget(probe, JoinPoint, Cadence, 30, 960)
                == "retained=900,930,960;placements=900,930,960;"
                + "slots=900,930;ordinals=900;dispatchOrder=900",
            "the join point does not get the whole retention budget the moment "
            + "it lands, so the seals it is the anchor for wait behind seals "
            + "the joiner never took");

        // The ranking rule on its own, because the two guards that keep a
        // pre-anchor seal out of the order mask each other end to end: dropping
        // the seals cannot be observed while the rank ignores them, and the
        // rank ignoring them cannot be observed while the seals are dropped.
        // A seal before the join point is not in the order at all.
        Require((int)probe.GetMethod("Rank")!.Invoke(null,
                    [JoinPoint, 870L, new[] { 840L, 870L, 900L }])!
                == int.MaxValue,
            "a seal from before the join point is being ranked, and it has no "
            + "counterpart on the joiner to be compared with");
        // And a pre-anchor seal that is still retained must not push a
        // post-anchor seal down the order, or the rank is a function of when
        // this peer armed sampling all over again.
        Require((int)probe.GetMethod("Rank")!.Invoke(null,
                    [JoinPoint, 930L, new[] { 30L, 60L, 90L, 900L, 930L }])!
                == 1,
            "retained seals from before the join point are counted in the "
            + "order, so two peers that armed sampling at different times rank "
            + "the same canonical tick differently");
    }

    /// <summary>
    /// Runs one peer's sampling history through the extracted budget and
    /// reports which ticks came out holding each row payload.
    /// </summary>
    private static string SpendBudget(
        Type probe, long joinPoint, long cadence, long armedAt, long until)
    {
        probe.GetMethod("Reset")!.Invoke(null, null);
        for (long tick = armedAt; tick <= until; tick += cadence)
            probe.GetMethod("Capture")!.Invoke(null,
                // The anchor is 0 until the join point tick has been executed,
                // and both peers learn it at the same canonical tick -- the
                // client when it executes the join-point command, the host when
                // CanonicalCutCoordinator completes that same tick.
                [1L, tick, tick >= joinPoint ? joinPoint : 0L]);
        return (string)probe.GetMethod("Held")!.Invoke(null, null)!;
    }

    /// <summary>
    /// Every row payload a snapshot carries is re-spent, not just the ones
    /// somebody remembered.
    /// </summary>
    /// <remarks>
    /// The defect was one payload budget left behind when the retention budget
    /// moved, so the guard that matters is not "slots is re-spent" but "no
    /// payload is left out". Every key the capture writes conditionally has to
    /// appear in the pass that takes payloads away again.
    /// </remarks>
    private static void VerifyEveryRowBudgetIsRespent()
    {
        string probe = DebugTool("AgentControl/AgentBucketLayoutQuery.cs");
        string record = Uncommented(BudgetMethod(probe, "RecordCanonicalSnapshot"));
        string respend = Uncommented(BudgetMethod(probe, "RespendRowBudget"));
        foreach (string payload in new[] { "placements", "slots", "screens", "ordinals", "dispatchOrder" })
        {
            Require(record.Contains("[\"" + payload + "\"] = with",
                    StringComparison.Ordinal),
                "the capture no longer gates the " + payload + " payload");
            Require(respend.Contains("retained[\"" + payload + "\"] = null",
                    StringComparison.Ordinal),
                "the " + payload + " payload is decided once, at capture, and "
                + "never revisited -- which is exactly the defect: the anchor "
                + "moves, and a budget that is not re-spent stays spent on the "
                + "seals this process happened to reach first");
        }
        Require(!record.Contains("_canonicalSnapshots.Count", StringComparison.Ordinal)
                && !Uncommented(probe).Contains("_captures", StringComparison.Ordinal),
            "a per-process capture count reached the snapshot budget again");
        // The capture sequence itself, because the driver above repeats it and
        // therefore cannot fail when the production copy changes. Dropping the
        // pre-anchor seals is what hands the join point the whole retention
        // budget the moment it lands, instead of making the seals it is the
        // anchor for wait behind eight seals the joiner never took.
        Require(record.Contains("DropForeignGenerations(canonicalGeneration);",
                    StringComparison.Ordinal)
                && record.Contains("DropSealsBeforeAnchor(anchor);",
                    StringComparison.Ordinal)
                && record.IndexOf("DropSealsBeforeAnchor(anchor);",
                       StringComparison.Ordinal)
                   < record.IndexOf("SealsRankedBefore(anchor, tick)",
                       StringComparison.Ordinal),
            "the capture ranks a seal against a retained set it has not yet "
            + "narrowed to this generation and this anchor");
    }

    private static string BudgetMethod(string probe, string name)
        => DebugSyntax(probe).DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name)
            .ToString();

    /// <summary>
    /// The budget arithmetic, lifted out of the probe and out of the shared
    /// ranking rule, with a driver that spends it exactly as the capture does.
    /// </summary>
    /// <remarks>
    /// The driver repeats the three admission ternaries and nothing else: the
    /// ranking, the eviction, the re-spending and the constants are the
    /// production source's own, and those three lines are pinned textually in
    /// VerifyEveryRowBudgetIsRespent. Everything with a game type in it -- the
    /// bucket walk, the population, the ordinal reflection -- stays behind,
    /// because none of it decides which seal is kept.
    /// </remarks>
    private static Type CompileBudget()
    {
        string layout = DebugTool("AgentControl/AgentBucketLayoutQuery.cs");
        string distance = DebugTool("AgentControl/CanonicalSealDistance.cs");
        SyntaxNode syntax = DebugSyntax(layout);
        var members = new List<string>();
        foreach (string name in new[]
                 {
                     "CanonicalSnapshotLimit", "CanonicalPlacementLimit",
                     "CanonicalSlotRowLimit", "CanonicalOrdinalRowLimit",
                 })
            members.Add(syntax.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(field => field.Declaration.Variables
                    .Any(variable => variable.Identifier.ValueText == name))
                .ToString());
        members.Add("private static JArray _canonicalSnapshots = new JArray();");
        foreach (string name in new[]
                 {
                     "Distance", "SealsRankedBefore", "DropForeignGenerations",
                     "DropSealsBeforeAnchor", "EvictBeyondBudget",
                     "RespendRowBudget", "Retain",
                 })
            members.Add(BudgetMethod(layout, name));
        string shared = DebugSyntax(distance).DescendantNodes()
            .OfType<ClassDeclarationSyntax>().Single().ToString()
            .Replace("internal static", "public static", StringComparison.Ordinal);
        string source = "using System; using System.Linq; "
            + "using System.Collections.Generic; using Newtonsoft.Json.Linq;\n"
            + "namespace ONI_Together.DebugTools.AgentControl {\n"
            + shared + "\n"
            + "public static class Probe {\n"
            + string.Join("\n", members) + "\n"
            + BudgetDriver + "}}";
        string game = System.Xml.Linq.XDocument.Load("Directory.Build.props.user")
            .Descendants("GameLibsFolder").Single().Value;
        string json = Path.Combine(game, "Newtonsoft.Json.dll");
        Assembly.LoadFrom(json);
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Append(json).Distinct();
        var compilation = CSharpCompilation.Create("SnapshotBudget_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "snapshot budget extraction failed: "
            + string.Join("; ", result.Diagnostics.Where(
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
        return Assembly.Load(bytes.ToArray())
            .GetType("ONI_Together.DebugTools.AgentControl.Probe")!;
    }

    private const string BudgetDriver = """
        public static void Reset() { _canonicalSnapshots = new JArray(); }
        public static void Capture(long generation, long tick, long anchor) {
            DropForeignGenerations(generation);
            DropSealsBeforeAnchor(anchor);
            int rank = SealsRankedBefore(anchor, tick);
            if (rank >= CanonicalSnapshotLimit) return;
            bool withPlacements = rank < CanonicalPlacementLimit;
            bool withSlots = rank < CanonicalSlotRowLimit;
            bool withOrdinals = rank < CanonicalOrdinalRowLimit;
            Retain(new JObject {
                ["canonicalGeneration"] = generation, ["tick"] = tick,
                ["anchorTick"] = anchor,
                ["anchorDistance"] = Distance(anchor, tick),
                ["placements"] = withPlacements ? new JArray("p") : null,
                ["slots"] = withSlots ? new JArray("s") : null,
                ["screens"] = withSlots ? new JArray("u") : null,
                ["ordinals"] = withOrdinals ? new JArray("o") : null,
                ["dispatchOrder"] = withOrdinals ? new JArray("d") : null,
            }, anchor);
        }
        public static string Held() {
            return "retained=" + string.Join(",", _canonicalSnapshots
                    .Select(seal => (long)seal["tick"]).OrderBy(tick => tick))
                + ";" + string.Join(";",
                    new[] { "placements", "slots", "ordinals", "dispatchOrder" }
                .Select(payload => payload + "=" + string.Join(",",
                    _canonicalSnapshots
                        .Where(seal => seal[payload] != null
                            && seal[payload].Type != JTokenType.Null)
                        .Select(seal => (long)seal["tick"])
                        .OrderBy(tick => tick))));
        }
        public static int Rank(long anchor, long tick, long[] retained) {
            return CanonicalSealDistance.RowRank(anchor, tick,
                retained.Select(seal => (JToken)new JObject {
                    ["tick"] = seal }).ToArray());
        }
        """;

    /// <summary>
    /// Read from the installed assembly's metadata, not from the catalog:
    /// the catalog states which method it wants, and this states what that
    /// method actually is.
    /// </summary>
    private static void VerifyBothTargetsAreNonGenericAndTheCountersAreNot()
    {
        using AssemblyDefinition firstPass = ReadGameAssembly(
            "Assembly-CSharp-firstpass.dll");
        using AssemblyDefinition game = ReadGameAssembly("Assembly-CSharp.dll");

        MethodDefinition frameCount = Method(
            Type(firstPass, "StateMachineUpdater"), "GetFrameCount");
        RequirePatchableShape(frameCount, "StateMachineUpdater.GetFrameCount");

        TypeDefinition group = Nested(
            Type(firstPass, "StateMachineUpdater"), "BucketGroup");
        MethodDefinition addBucket = Method(group, "AddBucket");
        RequirePatchableShape(addBucket, "BucketGroup.AddBucket");
        // Harmony binds a prefix's arguments by name, and the catalog pins this
        // one, so a rename in the game has to fail at target resolution rather
        // than silently hand the prefix nothing.
        Require(addBucket.Parameters.Count == 1
                && addBucket.Parameters[0].Name == "bucket",
            "BucketGroup.AddBucket no longer takes a parameter named 'bucket'");

        // The other half of the pin: the two counters this repair reaches
        // indirectly must still be the shapes that cannot be reached directly,
        // or the indirection has become unnecessary complexity and someone will
        // reasonably remove it -- and rediscover the InvalidCastException.
        MethodDefinition schedule = Method(
            Type(firstPass, "SimAndRenderScheduler"), "Schedule");
        Require(schedule.HasGenericParameters,
            "SimAndRenderScheduler.Schedule is no longer a generic method, so "
            + "the bucket cursor could now be patched at its own seam");
        TypeDefinition instance = Nested(
            Type(game, "StateMachine`4"), "GenericInstance");
        Require(instance.DeclaringType.HasGenericParameters,
            "StateMachine.GenericInstance no longer sits on a generic declaring "
            + "type, so PushState could now be patched at its own seam");
        Require(instance.Methods.Any(method => method.Name == "PushState"),
            "StateMachine.GenericInstance.PushState is gone");
    }

    private static void RequirePatchableShape(MethodDefinition method, string name)
    {
        Require(!method.HasGenericParameters,
            name + " is a generic method, which Mono cannot patch per "
            + "instantiation");
        Require(!method.DeclaringType.HasGenericParameters,
            name + " sits on a generic declaring type, which Mono cannot patch "
            + "per instantiation");
        Require(method.HasBody,
            name + " has no IL body, so Harmony cannot rewrite it");
    }

    /// <summary>
    /// Replacing GetFrameCount's answer is only sound because every caller is
    /// sizing a bucket array. A third caller reading it as the group's sub-tick
    /// count would be handed 1 and be wrong.
    /// </summary>
    private static void VerifyTheFrameCountHasOnlyBucketSizingCallers()
    {
        using AssemblyDefinition firstPass = ReadGameAssembly(
            "Assembly-CSharp-firstpass.dll");
        using AssemblyDefinition game = ReadGameAssembly("Assembly-CSharp.dll");
        MethodDefinition frameCount = Method(
            Type(firstPass, "StateMachineUpdater"), "GetFrameCount");

        string[] callers = new[] { firstPass, game }
            .SelectMany(assembly => assembly.MainModule.Types)
            .SelectMany(AllTypes)
            .SelectMany(type => type.Methods)
            .Where(method => method.HasBody && method.Body.Instructions.Any(
                // Both opcodes: C# emits callvirt for an instance call even
                // when the method is not virtual, and matching only call found
                // no callers at all -- which read as "the claim is false"
                // rather than as "the scan is wrong".
                instruction => (instruction.OpCode == OpCodes.Call
                        || instruction.OpCode == OpCodes.Callvirt)
                    && instruction.Operand is MethodReference call
                    && call.Name == frameCount.Name
                    && call.DeclaringType.FullName
                        == frameCount.DeclaringType.FullName))
            .Select(method => method.DeclaringType.FullName + "." + method.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Require(callers.SequenceEqual(new[]
            {
                "GameStateMachine`4/State.InternalUpdate",
                "SimAndRenderScheduler.ManifestEntry"
            }),
            "StateMachineUpdater.GetFrameCount callers changed, so returning a "
            + "constant may no longer be confined to bucket-array sizing: "
            + string.Join(", ", callers));

        // The value the group actually dispatches on has to stay separate from
        // the value that sizes the arrays, or replacing the second would change
        // how often a rate runs. AdvanceOneSimSubTick reads subTickCount.
        MethodDefinition advance = Method(
            Type(firstPass, "StateMachineUpdater"), "AdvanceOneSimSubTick");
        Require(advance.Body.Instructions.All(
                instruction => instruction.Operand is not MethodReference call
                    || call.Name != frameCount.Name),
            "AdvanceOneSimSubTick now reads GetFrameCount, so the patched value "
            + "would change how often each rate is dispatched");
    }

    /// <summary>
    /// The three members the two prefixes read or write, as the installed
    /// assembly declares them.
    /// </summary>
    /// <remarks>
    /// <c>nextBucketFrame</c> is private, so the slot prefix reaches it through
    /// Harmony's <c>___name</c> injection rather than through the publicised
    /// reference assembly -- which means a rename here fails at patch install
    /// on a rig instead of at compile time. Checking it offline is the point.
    /// </remarks>
    private static void VerifyTheGroupStillExposesWhatThePatchesRead()
    {
        using AssemblyDefinition firstPass = ReadGameAssembly(
            "Assembly-CSharp-firstpass.dll");
        TypeDefinition updater = Type(firstPass, "StateMachineUpdater");
        TypeDefinition group = Nested(updater, "BucketGroup");
        TypeDefinition bucket = Nested(updater, "BaseUpdateBucket");

        FieldDefinition cursor = group.Fields.SingleOrDefault(
            field => field.Name == "nextBucketFrame")!;
        Require(cursor is { IsStatic: false }
                && cursor.FieldType.FullName == "System.Int32",
            "BucketGroup.nextBucketFrame is not an instance int, so the slot "
            + "prefix's ___nextBucketFrame injection would not bind");
        Require(group.Methods.Any(method => method.Name == "get_subTickCount"),
            "BucketGroup.subTickCount is gone, so the slot prefix has nothing "
            + "to take the hash modulo");
        Require(bucket.Methods.Any(method => method.Name == "get_name"),
            "BaseUpdateBucket.name is gone, so the slot has no canonical key");
        FieldDefinition frame = bucket.Fields.Single(
            field => field.Name == "frame");
        Require(frame.IsPublic && !frame.IsStatic,
            "BaseUpdateBucket.frame is no longer a public instance field, so "
            + "the evidence rows cannot read the slot dispatch uses");
    }

    /// <summary>
    /// The slot has to be a pure function of the bucket name, evaluated rather
    /// than read: a cursor and a hash look alike in source and behave nothing
    /// alike across two peers.
    /// </summary>
    private static void VerifyTheSlotIsAFunctionOfTheBucketName()
    {
        MethodDeclarationSyntax slotFor = PatchMethod("SlotFor");
        string body = Uncommented(slotFor.ToString());
        Require(!body.Contains("nextBucketFrame", StringComparison.Ordinal),
            "the slot is derived from the group's placement cursor again");
        Require(!body.Contains("Instance", StringComparison.Ordinal)
                && !body.Contains("Time.", StringComparison.Ordinal),
            "the slot reads something other than its two arguments");

        MethodDeclarationSyntax prefix = PatchMethod("BucketSlotPrefix");
        string install = Uncommented(prefix.ToString());
        Require(install.Contains("SlotFor(bucket.name, __instance.subTickCount)",
                StringComparison.Ordinal),
            "the placement cursor is not set from the bucket's own name");
        Require(!install.Contains("___nextBucketFrame + 1", StringComparison.Ordinal)
                && !install.Contains("% ", StringComparison.Ordinal),
            "the prefix advances the cursor instead of replacing it");

        MethodInfo slot = Compile(slotFor);
        // Pinned against two of the names the defect was measured on. These are
        // the game's own strings -- Rottable registers FastUpdate("Rot", ...)
        // and ReachabilityMonitor FastUpdate("UpdateReachability", ...) -- so a
        // changed hash shows up here as a changed number rather than as a live
        // rig that no longer agrees with the build before it.
        foreach ((string name, int subTicks, int expected) in new[]
                 {
                     ("Rot", 60, 2), ("Rot", 12, 2), ("Rot", 240, 62),
                     ("UpdateReachability", 60, 7),
                     ("UpdateReachability", 12, 7),
                     // A single-sub-tick group has one slot and no choice, which
                     // is why SIM_EVERY_TICK and RENDER_1000ms were already
                     // unaffected by load balancing.
                     ("Rot", 1, 0), ("Rot", 0, 0)
                 })
            Require((int)slot.Invoke(null, [name, subTicks])! == expected,
                $"the canonical slot for '{name}' over {subTicks} sub-ticks "
                + $"changed from {expected}");

        // Same input, same answer, and always inside the ring: the two
        // properties the whole repair rests on.
        Require((int)slot.Invoke(null, ["Rot", 60])!
                == (int)slot.Invoke(null, ["Rot", 60])!,
            "the slot is not a function of its arguments");
        foreach (int subTicks in new[] { 2, 12, 60, 240 })
            for (int index = 0; index < 200; index++)
            {
                int placed = (int)slot.Invoke(null, ["Bucket" + index, subTicks])!;
                Require(placed >= 0 && placed < subTicks,
                    "a bucket was placed outside its group's ring: " + placed
                    + " of " + subTicks);
            }
    }

    /// <summary>
    /// .NET randomises <c>string.GetHashCode</c> per process, so a slot taken
    /// from it would be exactly the per-process quantity being removed -- and
    /// would look correct on any single machine.
    /// </summary>
    private static void VerifyNoProcessSeededHashReachesTheSlot()
    {
        foreach (string relative in new[]
                 {
                     "Harmony/NativeCanonicalBucketAxisPatch.cs",
                     "Harmony/NativeHarmonyBootstrap.cs",
                     "Harmony/NativeHarmonyTargetCatalog.Abi.cs"
                 })
            Require(!Uncommented(Native(relative))
                    .Contains("GetHashCode", StringComparison.Ordinal),
                "a process-seeded hash reaches the bucket axis: " + relative);
    }

    /// <summary>
    /// Both or neither, and never behind a gate.
    /// </summary>
    /// <remarks>
    /// The frame count alone collapses a load-balanced name onto whichever slot
    /// a per-process counter had reached; the slot hash alone leaves the
    /// entity-to-bucket choice inside the generic bodies. And a gate cannot
    /// work in either direction: bucket placement is formed while a world
    /// loads, and the session window is recomputed from live status every
    /// SteamManager.Update, so it can open or close mid-Game and leave half a
    /// colony on hashed slots and half on counted ones.
    /// </remarks>
    private static void VerifyBothPatchesInstallTogetherAndUngated()
    {
        MethodDeclarationSyntax install = Syntax(
            Native("Harmony/NativeHarmonyBootstrap.cs")).DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method =>
                method.Identifier.ValueText == "PatchCanonicalBucketAxis");
        string body = Uncommented(install.ToString());
        foreach (string targetId in new[] { FrameCountTargetId, SlotTargetId })
            Require(body.Contains("catalog.Get(\"" + targetId + "\")",
                    StringComparison.Ordinal),
                "the bucket axis install does not patch " + targetId);
        Require(body.Contains("nameof(" + PatchType + ".FrameCountPrefix)",
                    StringComparison.Ordinal)
                && body.Contains("nameof(" + PatchType + ".BucketSlotPrefix)",
                    StringComparison.Ordinal),
            "the bucket axis install does not name both prefixes");
        Require(!body.Contains("CanonicalSessionWindow", StringComparison.Ordinal)
                && !body.Contains("NativeWorldReloadWindow", StringComparison.Ordinal)
                && !body.Contains("if ", StringComparison.Ordinal),
            "the bucket axis install is gated, and a gate that stands down for "
            + "a world load cannot form the placement it is meant to fix");
        foreach (string method in new[] { "FrameCountPrefix", "BucketSlotPrefix" })
            Require(!Uncommented(PatchMethod(method).ToString())
                    .Contains("CanonicalSessionWindow", StringComparison.Ordinal),
                "the " + method + " prefix stands down inside a window");

        string bootstrap = Uncommented(Native("Harmony/NativeHarmonyBootstrap.cs"));
        Require(Occurrences(bootstrap, "PatchCanonicalBucketAxis(harmony, catalog)")
                == 1,
            "the bucket axis is installed other than exactly once");

        string manifest = File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native/Abi/NativeGameAbiManifest.cs"));
        Require(manifest.Contains(
                "ExpectedInfrastructureTargetCount = 64", StringComparison.Ordinal),
            "the ABI infrastructure inventory does not count both bucket axis "
            + "targets");
        foreach (string targetId in new[] { FrameCountTargetId, SlotTargetId })
            Require(manifest.Contains("\"" + targetId + "\"", StringComparison.Ordinal),
                "the manifest has no fail-closed check naming " + targetId);
        Require(manifest.Contains(
                "Native canonical bucket axis infrastructure target is ",
                StringComparison.Ordinal),
            "the manifest does not fail closed on a missing bucket axis target");
    }

    /// <summary>
    /// The per-bucket (name, frame) rows have to be taken inside the same seal
    /// the rest of the canonical evidence rides, or two peers compare schedules
    /// they read at different instants.
    /// </summary>
    private static void VerifyTheSlotRowsRideTheCanonicalSeal()
    {
        string probe = DebugTool("AgentControl/AgentBucketLayoutQuery.cs");
        string code = Uncommented(probe);
        // Parsed with DEBUG defined: the whole probe is inside `#if DEBUG`, and
        // without the symbol Roslyn keeps it as disabled text and finds no
        // declarations at all -- which reads as "the method is gone".
        MethodDeclarationSyntax slots = DebugSyntax(probe).DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Slots");
        string body = Uncommented(slots.ToString());
        // One writer for the row format, three readers -- the slot rows, the
        // presentation rows and the ordinal keys. Those three are only
        // comparable to each other if they are literally the same string, and
        // they used to be three copies of one expression.
        Require(Uncommented(DebugSyntax(probe).DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Single(method => method.Identifier.ValueText == "SlotRow")
                    .ToString())
                .Contains(
                    "bucket.name + \"|\" + OwnerOf(bucket) + \"@\" + bucket.frame",
                    StringComparison.Ordinal),
            "the slot rows do not carry the name, its owner and the frame that "
            + "dispatch actually uses");
        Require(body.Contains("rows.Add(SlotRow(bucket))", StringComparison.Ordinal),
            "the slot rows no longer come from the one row writer");
        Require(Occurrences(code,
                    "bucket.name + \"|\" + OwnerOf(bucket) + \"@\" + bucket.frame")
                == 1,
            "the slot row format has been copied again, and a copy that drifts "
            + "turns a set subtraction into a set union with extra steps");
        // No counts: they move with the colony, so a row set carrying them
        // answers two questions at once and cannot say which failed.
        Require(!body.Contains("bucket.count", StringComparison.Ordinal),
            "the slot rows carry entry counts, so a population change reads as "
            + "a schedule change");
        // No occupancy filter: an empty bucket's slot is the slot its first
        // entity will inherit, and it is part of the schedule either way.
        Require(!body.Contains("occupiedOnly", StringComparison.Ordinal)
                && !body.Contains("Count > 0", StringComparison.Ordinal),
            "the slot rows drop empty buckets, whose slots are still schedule");
        Require(body.Contains("rows.Sort(StringComparer.Ordinal)",
                StringComparison.Ordinal),
            "the slot rows are unsorted, so two peers cannot be compared "
            + "set-for-set");

        Require(code.Contains("[\"slotDigest\"] = Digest(slots)",
                StringComparison.Ordinal),
            "the canonical summary does not carry the slot digest");
        // Leading space on purpose: MisplacedSlots(rate) is a different walk
        // over the same buckets and must not be counted as a third copy of
        // this one.
        Require(Occurrences(code, " Slots(rate)") == 2,
            "the slot walk is not shared between the summary and the snapshot");
        Require(code.Contains("[\"slots\"] = withSlots ? slots : null",
                StringComparison.Ordinal),
            "the canonical snapshot does not carry the slot rows");
        Require(code.Contains("MaximumSlotRows", StringComparison.Ordinal)
                && code.Contains("CanonicalSlotRowLimit", StringComparison.Ordinal),
            "the slot rows are unbounded, and the control response has a 1 MiB "
            + "ceiling this probe has already been pushed through");

        string watch = DebugTool("AgentControl/AgentCellSampleWatch.cs");
        Require(Uncommented(watch).Contains(
                "nameof(StateHashCollector.Collect)", StringComparison.Ordinal),
            "the canonical evidence no longer rides StateHashCollector.Collect");
        Require(Uncommented(watch).Contains(
                    "AgentBucketLayoutQuery.CaptureCanonicalSummary()",
                    StringComparison.Ordinal)
                && Uncommented(watch).Contains(
                    "AgentBucketLayoutQuery.RecordCanonicalSnapshot(",
                    StringComparison.Ordinal),
            "the slot evidence is not taken inside the seal");
    }

    private static MethodDeclarationSyntax PatchMethod(string name)
        => Syntax(Native("Harmony/NativeCanonicalBucketAxisPatch.cs"))
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name);

    /// <summary>
    /// Extracts one method and runs it, so the pinned slots are the source's
    /// answers rather than a second implementation's.
    /// </summary>
    private static MethodInfo Compile(MethodDeclarationSyntax method)
    {
        string source = "public static class Probe {"
            + method.ToString().Replace("internal static", "public static",
                StringComparison.Ordinal)
            + "}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create(
            "CanonicalBucketAxis_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success,
            "bucket axis extraction failed: "
            + string.Join("; ", result.Diagnostics));
        return Assembly.Load(bytes.ToArray()).GetType("Probe")!
            .GetMethod(method.Identifier.ValueText)!;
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

    private static int Occurrences(string source, string token)
    {
        int total = 0;
        for (int index = source.IndexOf(token, StringComparison.Ordinal);
             index >= 0;
             index = source.IndexOf(token, index + 1, StringComparison.Ordinal))
            total++;
        return total;
    }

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
    /// nextBucketFrame, GetHashCode, CanonicalSessionWindow -- and a test here
    /// once matched a doc comment and passed while the code said the opposite.
    /// One line, forwarding to <see cref="SourceCommentBlanking"/>; the copy
    /// that used to sit here blanked by text and had the inverse defect.
    /// </remarks>
    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
