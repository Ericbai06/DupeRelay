using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class CellSampleWatchRegressionTests
{
    private const int RingCapacity = 128;

    internal static void Verify()
    {
        Type probe = CompileProbe();
        VerifySelection(probe);
        VerifyCadence(probe);
        VerifyBuffer(probe);
        VerifyTheSampledCellNamesBothElementSources();
        VerifyTheSampleDumpStaysUnderTheControlResponseCap();
    }

    /// <summary>
    /// A sampled cell's element is read from both of its sources.
    /// </summary>
    /// <remarks>
    /// The field used to be <c>Grid.Element[cell]?.id</c> and that was the only
    /// reader of the managed mirror in the whole evidence chain: the band
    /// digest, the solid write trace and the world-grid snapshot port all read
    /// the raw <c>Grid.ElementIdx</c> buffer, and nothing compared the two. So
    /// every element mismatch this project has reported -- 13 of 185 on one
    /// run, 0 of 210 on the next, 33 of 235 on the one after -- had two
    /// readings that could not be told apart, and the one that started the
    /// investigation, cell 144483 holding Oxygen against ContaminatedOxygen,
    /// is one of them.
    ///
    /// So the row has to be built out of both reads. Asserted on the
    /// uncommented source, because the remarks around this code quote the very
    /// identifiers being asserted present and a previous contract test in this
    /// repository passed on its own doc comment.
    /// </remarks>
    private static void VerifyTheSampledCellNamesBothElementSources()
    {
        string capture = Uncommented(Body(
            DebugFile("AgentControl/AgentCellSampleWatch.cs"),
            "CaptureCell").ToString());
        Require(capture.Contains("Grid.ElementIdx[cell]", StringComparison.Ordinal)
                && capture.Contains("Grid.Element[cell]", StringComparison.Ordinal),
            "the sampled cell no longer reads both element sources, so a "
            + "mismatch on these rows cannot be told from a stale mirror");
        Require(capture.Contains("AgentGridDigestProbe.ElementSources(",
                    StringComparison.Ordinal),
            "the sampled cell spells its element disagreement itself instead "
            + "of sharing the spelling with the per-band skew rows, and two "
            + "spellings of a disagreement are two formats");
        string sources = Uncommented(Body(
            DebugFile("AgentControl/AgentGridDigestProbe.cs"),
            "ElementSources").ToString());
        Require(sources.Contains("ElementLoader.elements", StringComparison.Ordinal)
                || Uncommented(Body(
                        DebugFile("AgentControl/AgentGridDigestProbe.cs"),
                        "ElementAt").ToString())
                    .Contains("ElementLoader.elements", StringComparison.Ordinal),
            "the sim buffer's index is never resolved against the loaded "
            + "element table, so the row reports one source twice");
        Require(sources.Contains("!=", StringComparison.Ordinal),
            "the disagreeing form no longer marks itself, so a row carrying "
            + "two indices reads as an element id");
    }

    private static object? Invoke(Type probe, string method, params object?[] arguments)
        => probe.GetMethod(method)!.Invoke(null, arguments);

    private static void VerifySelection(Type probe)
    {
        Require(((int[])Invoke(probe, "ParseJson", "{\"cells\":[7,1,3]}")!)
            .SequenceEqual(new[] { 1, 3, 7 }), "watch selection changed explicit cells");
        Require(((int[])Invoke(probe, "ParseJson", "{\"cells\":[]}")!).Length == 0,
            "empty selection must disable the watch");
        Require(((int[])Invoke(probe, "ParseJson", "{\"cells\":[0,1,2,3,4,5,6,7]}")!).Length == 8,
            "eight valid cells must be accepted");
        foreach (string invalid in new[] { "{}", "null", "{\"cells\":null}",
            "{\"cells\":[0,1,2,3,4,5,6,7,8]}", "{\"cells\":[1,1]}",
            "{\"cells\":[-1]}", "{\"cells\":[true]}", "{\"cells\":[1.5]}",
            "{\"cells\":[\"1\"]}", "{\"cells\":[2147483648]}",
            "{\"cells\":[],\"other\":1}" })
            RequireArgumentFailure(() => Invoke(probe, "ParseJson", invalid));
    }

    private static void VerifyCadence(Type probe)
    {
        foreach (long tick in new long[] { 0, 30, 60, 7680 })
            Require((bool)Invoke(probe, "SampleAt", tick, true)!, "cadence tick was omitted");
        foreach (long tick in new long[] { 1, 29, 31, 59 })
            Require(!(bool)Invoke(probe, "SampleAt", tick, true)!, "watch samples every tick");
        Require(!(bool)Invoke(probe, "SampleAt", 30L, false)!, "PreExecution was sampled");
        Require(!(bool)Invoke(probe, "NullSeal")!, "null seal was sampled");
    }

    private static void VerifyBuffer(Type probe)
    {
        Invoke(probe, "Reset");
        for (int tick = 0; tick <= RingCapacity; tick++) Invoke(probe, "Record", 1L, (long)tick);
        using (JsonDocument output = JsonDocument.Parse((string)Invoke(probe, "ReadJson")!))
        {
            Require(output.RootElement.GetArrayLength() == RingCapacity, "sample ring is unbounded");
            Require(output.RootElement[0].GetProperty("tick").GetInt64() == 1,
                "ring did not evict its oldest observation");
            Require(output.RootElement[RingCapacity - 1].GetProperty("tick").GetInt64() == RingCapacity,
                "ring lost its newest observation");
        }
        RequireArgumentFailure(() => Invoke(probe, "Record", 1L, (long)RingCapacity));
        RequireArgumentFailure(() => Invoke(probe, "Record", 1L, (long)RingCapacity - 1));
        Invoke(probe, "Record", 2L, 0L);
        Require((int)Invoke(probe, "Count")! == 1, "new generation retained stale observations");
        Invoke(probe, "Reset");
        Require((int)Invoke(probe, "Count")! == 0, "clear retained observations");
        Require((bool)Invoke(probe, "DeepCopyWorks")!, "buffer leaks mutable sample references");
    }


    /// <summary>
    /// The cell-sample dump still fits inside the control CLI's 1 MiB response.
    /// </summary>
    /// <remarks>
    /// The same guard `state_hash_seals` already has, and for the same reason:
    /// the CLI refuses an oversized response whole, so the failure arrives as
    /// zero evidence on the one run that took two machines and ten minutes to
    /// produce. This one is owed a stronger version of that guard, because this
    /// surface has already crossed the ceiling twice -- once from a duplicated
    /// session-start block, and once measured at 1,439,773 bytes against
    /// 1,048,576 with nothing duplicated at all.
    ///
    /// Two things make the projection below trustworthy rather than a magic
    /// number. Every multiplier is a declared constant read out of the
    /// production source, so moving the ring capacity or the band count without
    /// re-pricing fails here. And every *field* is priced by name against the
    /// key set parsed out of the JObject that builds it, so a field added to
    /// any of the seven objects in this response fails here too, rather than
    /// silently spending 128 copies of itself.
    ///
    /// The per-field byte figures are measured, not modelled, in the same sense
    /// the seal channel's 548 is: they are the compact-JSON widths of a
    /// captured host/client pair's values, rounded up. The three population
    /// figures -- navigators, duplicants, active sim regions -- are the one
    /// input that is a property of the colony rather than of the payload, and
    /// they are priced above the rig's measured 35 / 12 / 1.
    /// </remarks>
    private static void VerifyTheSampleDumpStaysUnderTheControlResponseCap()
    {
        const int ResponseCapBytes = 1024 * 1024;
        // Held back so the next field added anywhere in this response is
        // affordable, exactly as the seal channel holds 128 KiB back.
        const int ReserveBytes = 128 * 1024;
        // The colony, not the payload. Measured at 35 navigators, 12
        // duplicants and one active sim region on the two-machine rig; priced
        // above all three, because a bigger colony is not a code change and
        // must not be a refused response.
        const int PricedNavigators = 48;
        const int PricedMinions = 24;
        const int PricedActiveRegions = 2;

        SyntaxNode watch = DebugFile("AgentControl/AgentCellSampleWatch.cs");
        SyntaxNode buffer = DebugFile("AgentControl/AgentCellSampleBuffer.cs");
        SyntaxNode grid = DebugFile("AgentControl/AgentGridDigestProbe.cs");
        SyntaxNode trace = DebugFile("AgentControl/AgentNativeFrameTrace.cs");
        SyntaxNode layout = DebugFile("AgentControl/AgentBucketLayoutQuery.cs");

        int ringCapacity = Constant(buffer, "Capacity");
        int maximumCells = Constant(watch, "MaximumCells");
        int detailedCaptures = Constant(watch, "DetailedCaptureLimit");
        int bands = Constant(grid, "Bands");
        int initialSubmissions = Constant(trace, "InitialSubmissionLimit");
        int simRates = SimRateCount(layout);
        // The element id was priced at a flat 32 for as long as it existed,
        // which is `"element":"` plus nineteen characters plus `",` -- so the
        // bound was already assumed and nothing enforced it. It is a declared
        // clamp now, and the price is derived from it, so widening the field
        // means moving a constant this arithmetic multiplies rather than
        // quietly spending eight cells of 128 samples.
        int elementIdLimit = Constant(grid, "ElementIdCharacterLimit");
        // Two five-digit table indices and the separator between them. The
        // agreeing form of the field is an id and the disagreeing form is this
        // pair, and the wider of the two is what the price has to cover.
        const int ElementSourcePairWidth = 12;
        Require(elementIdLimit >= ElementSourcePairWidth,
            "the element id clamp is narrower than the `simIdx!=mirrorIdx` "
            + "form the same field carries on a mismatch, so the priced width "
            + "is not the widest thing written: " + elementIdLimit
            + " against " + ElementSourcePairWidth);

        // One `id|prefab|world|cell|navType/moving|choreType#id|calories|dwell`
        // row. Measured at 102 bytes with the dwell stamp counts on it.
        const int NavigatorRowBytes = 112;

        int cell = SumPrices("a sampled cell", Body(watch, "CaptureCell"),
        [
            ("cell", 20), ("worldId", 16),
            // `"element":"` + the clamped id + `",`. Derived rather than
            // written down, so the clamp and the price cannot drift apart.
            ("element", elementIdLimit + 13),
            ("mass", 24),
            ("temperature", 32), ("solid", 20), ("foundation", 24),
            ("building", 36), ("digPlaced", 22),
            // Only present on a door, and priced as though every selected cell
            // were one: the selection is the caller's, and eight doors is a
            // selection the probe accepts.
            ("doorOpen", 20), ("doorControlState", 34), ("doorAnimPercent", 32),
        ]);
        int gridBlock = SumPrices("the banded grid", Body(grid, "Capture"),
        [
            ("digest", 26), ("bands", bands * 19), ("bandMass", bands * 22),
            ("bandTemperature", bands * 22), ("bandOccupied", bands * 7),
            // Hundredths of a row as an integer, so five digits and a comma at
            // the top of a 380-row grid; priced at twice that.
            ("bandFluidRow", bands * 12),
            // The same centroid along the other axis, priced the same way: a
            // 240-column grid tops out at five digits and a comma, and it would
            // take a world ten thousand columns wide to reach even the honest
            // width, let alone this one. It is the last per-sample field the
            // reserve affords -- 194 bytes a sample is 24,832 across the ring,
            // against 30,254 of headroom -- which is why the per-band named
            // cells went to their own query instead.
            ("bandFluidColumn", bands * 12),
            ("occupiedCells", 22), ("massTotal", 28), ("temperatureTotal", 36),
        ]);
        int bucketRow = SumPrices("a bucket summary row",
            Body(layout, "CaptureCanonicalSummary"),
        [
            ("rate", 26), ("names", 16), ("entries", 18), ("digest", 28),
            ("buckets", 18), ("slotDigest", 32), ("ordinalDigest", 34),
        ]);
        int navigatorBlock = SumPrices("the navigator census",
            Body(watch, "CaptureNavigatorIdentities"),
        [
            ("navigators", 20), ("invalidIds", 18), ("duplicateIds", 20),
            ("netIdBound", 18), ("nextUniqueId", 24), ("digest", 28),
            ("microseconds", 24),
            // The rows themselves are priced separately: they ride only the
            // first DetailedCaptureLimit samples, and this key is `null` on
            // every other one.
            ("rows", 12),
        ]);
        int counters = SumPrices("the native frame counters",
            Body(trace, "Capture", "AgentNativeFrameCounters"),
        [
            ("issued", 24), ("positiveIssued", 32), ("processed", 24),
            ("prepareCalls", 28), ("lastBatch", 24), ("lastDt", 24),
        ]);
        int nativeFrames = counters + SumPrices("the native frame trace",
            Body(trace, "Capture", "AgentNativeFrameTrace"),
        [
            ("error", 16), ("regions", PricedActiveRegions * 96),
            // Cycle, seconds, phase and the seven-field scheduler sub-object.
            ("submittedClock", 240), ("currentClock", 240),
        ]);

        int perSample = SumPrices("a cell sample", Body(watch, "Postfix"),
        [
            ("canonicalGeneration", 24), ("tick", 16),
            ("lastExecutedSequence", 32), ("phase", 24), ("joinPointTick", 24),
            ("nativeFrames", nativeFrames),
            ("buckets", simRates * bucketRow),
            // One total across the five sim rates, and zero on a peer whose
            // bucket axis is canonical. The per-rate split lives on the
            // `bucket_layout` query, which is on demand rather than paid 128
            // times over.
            ("slotMisplaced", 20),
            ("fallingWaterParticles", 32),
            ("minionCells", PricedMinions * 8),
            ("navigators", navigatorBlock),
            ("grid", gridBlock),
            ("cells", maximumCells * cell),
        ]);
        int sessionStart = SumPrices("the session start block",
            Body(trace, "CaptureSessionStart"),
        [
            ("initialSubmissions", initialSubmissions * 576),
            ("initialClockUpdates", initialSubmissions * 448),
        ]);
        int envelope = SumPrices("the cell_samples response",
            Body(watch, "Read"),
        [
            ("cells", maximumCells * 10), ("error", 96), ("count", 16),
            // Priced below, because these two are what the whole guard is for.
            ("samples", 0), ("sessionStart", 0),
        ]);

        int projected = envelope + sessionStart
            + perSample * ringCapacity
            + detailedCaptures * PricedNavigators * NavigatorRowBytes;
        Require(projected < ResponseCapBytes,
            "the cell_samples response would exceed the control CLI's 1 MiB cap "
            + "at a full ring: " + projected + " bytes. The CLI refuses the "
            + "whole response, so this fails here rather than on a two-machine "
            + "run.");
        Require(projected < ResponseCapBytes - ReserveBytes,
            "the cell_samples response is within 128 KiB of the cap: "
            + projected + " bytes, leaving no room for another field -- and "
            + "every field here is paid " + ringCapacity + " times over");

        // The two trims that bought the room, pinned so neither is undone
        // without this arithmetic being redone.
        Require(ringCapacity <= 128,
            "the sample ring grew back past 128, which is the term this "
            + "response's size is dominated by");
        string read = Uncommented(Body(watch, "Read").ToString());
        Require(!read.Contains("CaptureCanonicalSnapshots", StringComparison.Ordinal)
                && !read.Contains("bucketSnapshots", StringComparison.Ordinal),
            "the retained bucket snapshots rode back into the cell_samples "
            + "response, and their size is bounded by no declared constant -- "
            + "a line per bucket entry against a 1 MiB cap");
        string queries = Uncommented(File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/DebugTools/DebugMenu.AgentQueries.cs")));
        Require(queries.Contains(
                    "AgentBucketLayoutQuery.ReadCanonicalSnapshots(request)",
                    StringComparison.Ordinal),
            "the snapshots left cell_samples without arriving anywhere: nothing "
            + "reads them, so the canonical recording is now evidence nobody "
            + "can claim");
        // The per-band named cells are recorded inside the same seal and read
        // through `grid_cells`, and this is what keeps them out of here: at
        // sixteen bands of eight rows they are about 5 KB a seal against a
        // reserve of 30,254 bytes for the whole ring, so a future hand moving
        // them onto the sample would pass the cap on the run that mattered.
        Require(!read.Contains("AgentGridCellCensus", StringComparison.Ordinal)
                && !Uncommented(Body(watch, "Postfix").ToString())
                    .Contains("[\"bandCells\"]", StringComparison.Ordinal),
            "the per-band named cells rode into the cell_samples response, "
            + "where every field is paid " + ringCapacity + " times over");
        Require(queries.Contains("AgentGridCellCensus.Read(request, args)",
                    StringComparison.Ordinal),
            "the per-band named cells left cell_samples without arriving "
            + "anywhere: nothing reads them, so the canonical recording is "
            + "evidence nobody can claim");
        string censusSource = Uncommented(
            DebugFile("AgentControl/AgentGridCellCensus.cs").ToString());
        Require(censusSource.Contains("CensusResponseBudgetBytes", StringComparison.Ordinal)
                && censusSource.Contains("Encoding.UTF8.GetByteCount",
                    StringComparison.Ordinal)
                && censusSource.Contains("[\"dropped\"] = dropped",
                    StringComparison.Ordinal),
            "the census response has no byte budget of its own, or drops seals "
            + "without saying how many");

        string layoutSource = Uncommented(layout.ToString());
        Require(layoutSource.Contains("SnapshotResponseBudgetBytes", StringComparison.Ordinal)
                && layoutSource.Contains("Encoding.UTF8.GetByteCount",
                    StringComparison.Ordinal)
                && layoutSource.Contains("[\"dropped\"] = dropped",
                    StringComparison.Ordinal),
            "the snapshot response has no byte budget of its own, or drops "
            + "snapshots without saying how many -- and it is the one surface "
            + "here that no projection can bound");
    }

    /// <summary>
    /// Adds up a priced field list, refusing any drift from the JSON the
    /// production code actually builds.
    /// </summary>
    /// <remarks>
    /// Set equality both ways on purpose. A field added without a price would
    /// otherwise cost the ring capacity times its own width with nothing
    /// noticing; a price left behind by a removed field would hold budget that
    /// no longer exists and make the projection quietly pessimistic.
    /// </remarks>
    internal static int SumPrices(
        string what, SyntaxNode scope, (string Key, int Bytes)[] prices)
    {
        var actual = JsonKeys(scope).ToHashSet(StringComparer.Ordinal);
        var priced = prices.Select(price => price.Key)
            .ToHashSet(StringComparer.Ordinal);
        Require(actual.Count > 0, "no JSON fields were found for " + what);
        string unpriced = string.Join(", ", actual.Except(priced).OrderBy(k => k));
        Require(unpriced.Length == 0,
            what + " grew unpriced field(s): " + unpriced
            + ". Every field here is paid once per retained sample, so price it "
            + "and re-check the projection rather than deleting this line.");
        string stale = string.Join(", ", priced.Except(actual).OrderBy(k => k));
        Require(stale.Length == 0,
            what + " no longer carries priced field(s): " + stale
            + ". The projection is holding budget for something that is gone.");
        return prices.Sum(price => price.Bytes) + 2 * prices.Length + 2;
    }

    /// <summary>
    /// Every `["key"] =` assignment in a scope, whether it is an object
    /// initializer entry or a later assignment onto the built object.
    /// </summary>
    internal static IEnumerable<string> JsonKeys(SyntaxNode scope)
    {
        foreach (AssignmentExpressionSyntax assignment in
                 scope.DescendantNodes().OfType<AssignmentExpressionSyntax>())
        {
            BracketedArgumentListSyntax? arguments = assignment.Left switch
            {
                ImplicitElementAccessSyntax implicitAccess
                    => implicitAccess.ArgumentList,
                ElementAccessExpressionSyntax element => element.ArgumentList,
                _ => null
            };
            if (arguments is not { Arguments.Count: 1 }) continue;
            if (arguments.Arguments[0].Expression
                is LiteralExpressionSyntax { Token.Value: string key })
                yield return key;
        }
    }

    internal static SyntaxNode Body(
        SyntaxNode file, string method, string? declaringType = null)
        => file.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(candidate => candidate.Identifier.ValueText == method
                && (declaringType == null
                    || candidate.Ancestors().OfType<TypeDeclarationSyntax>()
                        .First().Identifier.ValueText == declaringType));

    internal static int Constant(SyntaxNode file, string name)
    {
        VariableDeclaratorSyntax declared = file.DescendantNodes()
            .OfType<VariableDeclaratorSyntax>()
            .Single(variable => variable.Identifier.ValueText == name);
        return (int)((LiteralExpressionSyntax)declared.Initializer!.Value)
            .Token.Value!;
    }

    /// <summary>
    /// How many sim rates the canonical bucket summary carries a row for.
    /// </summary>
    private static int SimRateCount(SyntaxNode layout)
        => layout.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Single(variable => variable.Identifier.ValueText == "SimRates")
            .Initializer!.Value
            .DescendantNodes().OfType<MemberAccessExpressionSyntax>().Count();

    internal static SyntaxNode DebugFile(string relative)
        => Parse(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together", "DebugTools", relative));

    /// <summary>
    /// The same source with every comment blanked, parsed with DEBUG defined.
    /// </summary>
    /// <remarks>
    /// The symbol matters -- these files are entirely inside <c>#if DEBUG</c>
    /// -- and <see cref="SourceCommentBlanking"/> always supplies it. Kept as
    /// a one-line forward so this suite shares the one implementation.
    /// </remarks>
    internal static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static Type CompileProbe()
    {
        string root = Path.Combine(Directory.GetCurrentDirectory(), "ONI_Together", "DebugTools", "AgentControl");
        SyntaxNode watch = Parse(Path.Combine(root, "AgentCellSampleWatch.cs"));
        // The cadence field travels with the consts now that arming can set
        // it: ShouldCapture divides by it, and extracting one without the
        // other compiles to nothing.
        var fields = watch.DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(field => field.Modifiers.Any(SyntaxKind.ConstKeyword)
                || field.Declaration.Variables.Any(variable =>
                    variable.Identifier.ValueText == "_sampleIntervalTicks"));
        var methods = watch.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText
                is "ParseCells" or "ShouldCapture" or "ParseInterval");
        var buffer = Parse(Path.Combine(root, "AgentCellSampleBuffer.cs")).DescendantNodes()
            .OfType<ClassDeclarationSyntax>().Single();
        string source = "using System; using System.Linq; using System.Collections.Generic; "
            + "using Newtonsoft.Json.Linq; " + buffer + StubsAndBridge
            + string.Join("\n", fields) + string.Join("\n", methods) + "}";
        string game = System.Xml.Linq.XDocument.Load("Directory.Build.props.user")
            .Descendants("GameLibsFolder").Single().Value;
        string json = Path.Combine(game, "Newtonsoft.Json.dll");
        Assembly.LoadFrom(json);
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Append(json).Distinct();
        var compilation = CSharpCompilation.Create("CellWatch_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "watch helper extraction failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(bytes.ToArray()).GetType("Probe")!;
    }

    private static SyntaxNode Parse(string path) => CSharpSyntaxTree.ParseText(File.ReadAllText(path),
        new CSharpParseOptions(preprocessorSymbols: ["DEBUG"])).GetRoot();

    private static void RequireArgumentFailure(Action action)
    {
        try { action(); }
        catch (TargetInvocationException error) when (error.InnerException is ArgumentException) { return; }
        throw new InvalidOperationException("invalid observation or selector was accepted");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private const string StubsAndBridge = """
        public enum StateHashSealPhase { PreExecution, PostExecution }
        public sealed class StateHashSeal { public long Tick; public StateHashSealPhase Phase; }
        public static class Probe {
            private static readonly AgentCellSampleBuffer Buffer = new();
            public static int[] ParseJson(string json) => ParseCells(json == "null" ? null : JObject.Parse(json));
            public static bool SampleAt(long tick, bool post) => ShouldCapture(new StateHashSeal {
                Tick = tick, Phase = post ? StateHashSealPhase.PostExecution : StateHashSealPhase.PreExecution });
            public static bool NullSeal() => ShouldCapture(null);
            public static void Record(long generation, long tick) => Buffer.Record(new JObject {
                ["canonicalGeneration"] = generation, ["tick"] = tick });
            public static void Reset() => Buffer.Clear();
            public static int Count() => Buffer.Count;
            public static string ReadJson() => Buffer.Capture().ToString();
            public static bool DeepCopyWorks() {
                var sample = JObject.Parse("{\"canonicalGeneration\":3,\"tick\":0,\"cells\":[{\"mass\":1}]}");
                Buffer.Record(sample); sample["cells"][0]["mass"] = 9;
                JArray captured = Buffer.Capture();
                bool original = captured[0]["cells"][0].Value<int>("mass") == 1;
                captured[0]["cells"][0]["mass"] = 8;
                return original && Buffer.Capture()[0]["cells"][0].Value<int>("mass") == 1;
            }
        """;
}
