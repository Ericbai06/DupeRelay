using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the three instruments that turn "band 12 lost 74.2 kg of something"
/// into "this cell, written by this message, on this canonical tick".
/// </summary>
/// <remarks>
/// The measurement they extend: two peers sampled every thirty ticks after a
/// canonical join point differ by one step, in one band, between ticks 420 and
/// 450, and never again. Every other band difference is conserved -- b1/b2 and
/// the rest swing by thousands of kilograms with each pair summing to zero,
/// which is a surface crossing a band boundary. Fluid mass agrees to 0.015 kg
/// over the whole world and every band's fluid and heavy cell counts are equal,
/// so what differs is solid.
///
/// "Solid" was a subtraction, though: band mass minus fluid mass, an inference
/// over two reported numbers. The first instrument measures it instead. The
/// second dumps one band's solid cells so a diff names the cell. The third
/// watches the two messages that can change a cell's solid mass, so a diff
/// names the write.
///
/// What is checked here is what a single peer cannot check for itself: that
/// both peers' instruments spend their budgets by the same canonical rule, that
/// the band the dump walks is the band the seal counted, that the selector is
/// reachable at all, and that the two Harmony targets are the shape Mono can
/// patch.
/// </remarks>
internal static class SolidMassAttributionRegressionTests
{
    internal static void Verify()
    {
        VerifySolidMassIsMeasuredRatherThanSubtracted();
        VerifyTheDumpWalksTheBandTheSealCounted();
        VerifyTheBandSelectorIsParsedStrictly();
        VerifyTheWriteTraceSpendsItsBudgetCanonically();
        VerifyTheWriteTraceBoundsEachTickAndSaysWhenItDid();
        VerifyTheBurstRecordKeepsTheBusiestTick();
        VerifyAnAbsentRowSaysWhetherThisPeerHadAWorld();
        VerifyTheIngressPointsAreTheShapeMonoCanPatch();
        VerifyTheFunnelCoversEveryManagedCellWrite();
        VerifyTheTraceStaysObservational();
    }

    private const string ProbeFile = "AgentControl/AgentGridDigestProbe.cs";
    private const string CensusFile = "AgentControl/AgentGridCellCensus.cs";
    private const string TraceFile = "AgentControl/AgentSolidWriteTrace.cs";

    /// <summary>
    /// The solid totals come off the Solid branch, not off a subtraction.
    /// </summary>
    /// <remarks>
    /// The distinction is the whole point of the field. `bandMass - fluidMass`
    /// is two double accumulations differenced, and the quantity being read is
    /// a 74.2 kg step against a band total of some tens of thousands of
    /// kilograms; the direct tally has no such cancellation and closes an
    /// identity a reader can check on one peer alone.
    /// </remarks>
    private static void VerifySolidMassIsMeasuredRatherThanSubtracted()
    {
        string capture = Method(Uncommented(DebugTool(ProbeFile)), "Capture");
        Require(capture.Contains("bandSolidMass[band] += mass;", StringComparison.Ordinal)
                && capture.Contains("bandSolidCells[band]++;", StringComparison.Ordinal),
            "the per-band solid totals are not accumulated during the walk");
        // Inside the else of the fluid branch, so every occupied cell is
        // counted exactly once on exactly one side and the identity
        // fluid + solid == band holds by construction.
        int fluid = capture.IndexOf("if (!Grid.Solid[cell])", StringComparison.Ordinal);
        int solid = capture.IndexOf("bandSolidMass[band] += mass;",
            StringComparison.Ordinal);
        int occupied = capture.IndexOf("occupied++;", StringComparison.Ordinal);
        Require(fluid >= 0 && solid > fluid && occupied > solid,
            "the solid tally is not the other side of the same Solid branch "
            + "the fluid tally is on, so the two no longer partition the "
            + "band's occupied cells");
        Require(!capture.Contains("- fluidMass", StringComparison.Ordinal)
                && !capture.Contains("massTotal -", StringComparison.Ordinal),
            "solid mass is back to being deduced by subtracting one reported "
            + "total from another");
        string named = Method(Uncommented(DebugTool(ProbeFile)), "Named");
        Require(named.Contains("[\"solidMass\"] = solidMass", StringComparison.Ordinal)
                && named.Contains("[\"solidCells\"] = solidCells", StringComparison.Ordinal),
            "the per-band record no longer reports the solid totals, so the "
            + "attribution is still an inference at read time");
    }

    /// <summary>
    /// The dump and the seal agree about which rows band N is.
    /// </summary>
    /// <remarks>
    /// This is the one arithmetic that can silently split the two instruments.
    /// The walk assigns a cell with <c>cell / width * Bands / height</c>; the
    /// dump iterates rows and takes <c>row * Bands / height</c>. They are the
    /// same expression only because <c>cell / width</c> is the row -- integer
    /// division, in that order. Written any other way the dump lists a band
    /// the seal never counted, and a reader comparing the dump's own total
    /// against the seal's would see a difference that is entirely the
    /// instrument's.
    ///
    /// Driven over grid shapes where the division does not divide evenly,
    /// because that is where two spellings diverge.
    /// </remarks>
    private static void VerifyTheDumpWalksTheBandTheSealCounted()
    {
        Type probe = CompileBandMembership();
        foreach ((int width, int height) in new[]
                 {
                     (240, 380), (256, 384), (64, 17), (32, 16), (7, 33),
                 })
            for (int band = 0; band < 16; band++)
            {
                string walked = (string)probe.GetMethod("Walked")!
                    .Invoke(null, [width, height, band])!;
                string dumped = (string)probe.GetMethod("Dumped")!
                    .Invoke(null, [width, height, band])!;
                Require(walked == dumped,
                    "the dump and the seal disagree about which rows are band "
                    + band + " on a " + width + "x" + height + " grid:\n"
                    + "  walk: " + walked + "\n  dump: " + dumped);
            }
        // And the partition is total: every row belongs to exactly one band,
        // so no solid cell is counted twice or missed.
        foreach ((int width, int height) in new[] { (240, 380), (7, 33) })
        {
            var seen = new List<string>();
            for (int band = 0; band < 16; band++)
                seen.AddRange(((string)probe.GetMethod("Walked")!
                        .Invoke(null, [width, height, band])!)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries));
            Require(seen.Count == seen.Distinct().Count()
                    && seen.Count == height,
                "the sixteen bands do not partition the " + width + "x"
                + height + " grid's rows: " + seen.Count + " of " + height
                + " rows, " + seen.Distinct().Count() + " distinct");
        }
    }

    /// <summary>
    /// A misspelled selector is refused, never answered with a default.
    /// </summary>
    /// <remarks>
    /// The failure this rules out is not a crash. A query that ignores an
    /// argument it does not recognise answers `--args '{"bands": 12}'` with a
    /// perfectly well-formed response that contains no dump at all, and a
    /// reader who has just run it on two machines concludes the dump is empty
    /// on both -- which reads exactly like "the band has no solid cells".
    /// </remarks>
    private static void VerifyTheBandSelectorIsParsedStrictly()
    {
        Type probe = CompileBandSelector();
        Require(Band(probe, null) == -1, "a missing args object asked for a dump");
        Require(Band(probe, "{}") == -1, "an empty args object asked for a dump");
        Require(Band(probe, "{\"band\":0}") == 0, "band 0 was not accepted");
        Require(Band(probe, "{\"band\":12}") == 12, "band 12 was not accepted");
        Require(Band(probe, "{\"band\":15}") == 15, "the last band was refused");
        foreach (string refused in new[]
                 {
                     "{\"band\":16}", "{\"band\":-1}", "{\"band\":\"12\"}",
                     "{\"band\":12.5}", "{\"band\":null}", "{\"bands\":12}",
                     "{\"band\":12,\"cells\":[1]}", "{\"cells\":[1]}",
                 })
            Require(Band(probe, refused) == -2,
                "grid_cells accepted a selector it cannot honour and would "
                + "have answered without a dump: " + refused);
    }

    private static int Band(Type probe, string? args)
        => (int)probe.GetMethod("Band")!.Invoke(null, [args])!;

    /// <summary>
    /// Two peers that armed at different ticks keep the same write rows.
    /// </summary>
    /// <remarks>
    /// The same falsifiable form the census budget is held to, for the same
    /// reason: a budget spent on how many rows this process happens to have
    /// seen fails no assertion about one peer. It fails only when two are
    /// compared, and by then the run is spent. This drives two arming
    /// histories through the production retention and compares the answers.
    ///
    /// It also pins which rows survive, not merely that both peers agree: an
    /// equal-but-wrong rule -- keeping the latest rows, say -- would pass a
    /// bare equality check and would keep the wrong end of the run. The step
    /// this instrument is for lands about 120 ticks after the join point.
    /// </remarks>
    private static void VerifyTheWriteTraceSpendsItsBudgetCanonically()
    {
        Type probe = CompileWriteBudget();
        const long joinPoint = 900L;
        string early = SpendWrites(probe, joinPoint, 30L, 2100L);
        string late = SpendWrites(probe, joinPoint, 810L, 2100L);
        string atJoin = SpendWrites(probe, joinPoint, 900L, 2100L);
        Require(early == late && late == atJoin,
            "two peers that armed the trace at different ticks kept different "
            + "rows:\n  armed at 30:  " + early + "\n  armed at 810: " + late
            + "\n  armed at 900: " + atJoin);
        Require(early.StartsWith("900,930,960", StringComparison.Ordinal),
            "the retained writes no longer start at the join point: " + early);
        Require(!early.Contains("810", StringComparison.Ordinal)
                && !early.Contains(":30,", StringComparison.Ordinal),
            "a write from before the join point survived, and the joiner was "
            + "not running this world then: " + early);

        // And when the budget is actually full, it is the rows farthest from
        // the anchor that go. Nothing above this line reaches the eviction at
        // all -- those histories are shorter than the retained limit -- and a
        // rule that dropped the nearest row instead would keep the tail of the
        // run rather than the join point the reading is anchored on. A rule
        // that dropped nothing would keep an unbounded set.
        int limit = (int)probe.GetField("RetainedRowLimit",
            BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        probe.GetMethod("Reset")!.Invoke(null, null);
        probe.GetMethod("Anchor")!.Invoke(null, [100L]);
        for (long tick = 100L; tick < 100L + limit + 50L; tick++)
        {
            probe.GetMethod("Tick")!.Invoke(null, [tick]);
            probe.GetMethod("Write")!.Invoke(null, [(int)tick]);
        }
        long[] kept = ((string)probe.GetMethod("Ticks")!.Invoke(null, null)!)
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(long.Parse).ToArray();
        Require(kept.Length == limit,
            "the retained write set is not bounded at its declared limit: "
            + kept.Length + " rows against a limit of " + limit);
        Require(kept.Min() == 100L && kept.Max() == 100L + limit - 1L,
            "the full write budget did not keep the rows nearest the anchor: "
            + "kept ticks " + kept.Min() + " to " + kept.Max()
            + " with the anchor at 100");
    }

    /// <summary>
    /// Runs one peer's write history through the extracted retention.
    /// </summary>
    private static string SpendWrites(
        Type probe, long joinPoint, long armedAt, long until)
    {
        probe.GetMethod("Reset")!.Invoke(null, null);
        for (long tick = armedAt; tick <= until; tick += 30L)
        {
            probe.GetMethod("Anchor")!.Invoke(null,
                [tick >= joinPoint ? joinPoint : 0L]);
            probe.GetMethod("Tick")!.Invoke(null, [tick]);
            probe.GetMethod("Write")!.Invoke(null, [(int)tick]);
        }
        return (string)probe.GetMethod("Ticks")!.Invoke(null, null)!;
    }

    /// <summary>
    /// One tick cannot spend the whole budget, and saturation is reported.
    /// </summary>
    /// <remarks>
    /// The bound that matters for a burst. A meteor shower or a mass melt
    /// writes hundreds of solid cells in a tick, and without a per-tick cap one
    /// such tick fills the retained set and hides the step the instrument
    /// exists for. Silence would be worse than truncation: a tick that was
    /// truncated and a tick that was quiet lead to opposite conclusions, so the
    /// counters have to move.
    /// </remarks>
    private static void VerifyTheWriteTraceBoundsEachTickAndSaysWhenItDid()
    {
        Type probe = CompileWriteBudget();
        int perTick = (int)probe.GetField("RowsPerTickLimit",
            BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        probe.GetMethod("Reset")!.Invoke(null, null);
        probe.GetMethod("Anchor")!.Invoke(null, [0L]);
        probe.GetMethod("Tick")!.Invoke(null, [10L]);
        for (int write = 0; write < perTick * 3; write++)
            probe.GetMethod("Write")!.Invoke(null, [write]);
        string counters = (string)probe.GetMethod("Counters")!.Invoke(null, null)!;
        Require(counters == "rows=" + perTick + ";saturatedTicks=1;saturatedRows="
                + perTick * 2 + ";unstamped=0",
            "a single tick did not stop at its own limit, or stopped without "
            + "saying so: " + counters);
        // And the next tick is allowed its own budget: the cap is per tick,
        // not a latch that silences the trace for the rest of the run.
        probe.GetMethod("Tick")!.Invoke(null, [11L]);
        probe.GetMethod("Write")!.Invoke(null, [999]);
        Require(((string)probe.GetMethod("Counters")!.Invoke(null, null)!)
                .StartsWith("rows=" + (perTick + 1) + ";", StringComparison.Ordinal),
            "the per-tick cap latched and silenced every later tick");
        // A write with no canonical tick behind it has no coordinate to be
        // diffed on, so it is refused and counted rather than stamped -1.
        probe.GetMethod("Reset")!.Invoke(null, null);
        probe.GetMethod("Anchor")!.Invoke(null, [0L]);
        probe.GetMethod("Write")!.Invoke(null, [5]);
        Require((string)probe.GetMethod("Counters")!.Invoke(null, null)!
                == "rows=0;saturatedTicks=0;saturatedRows=0;unstamped=1",
            "a write taken before this peer had sealed a canonical tick was "
            + "kept anyway, with no coordinate a diff can use");

        // And the count says which tick, not just how many. A reader given
        // "one tick saturated" over a twelve-hundred-tick run has to walk
        // every seal; the number names one.
        probe.GetMethod("Reset")!.Invoke(null, null);
        probe.GetMethod("Anchor")!.Invoke(null, [0L]);
        Require((string)probe.GetMethod("SaturatedTick")!.Invoke(null, null)! == "-1",
            "a trace that has saturated nothing named a tick anyway, which "
            + "reads as a real tick zero");
        foreach (long tick in new[] { 40L, 41L, 42L })
        {
            probe.GetMethod("Tick")!.Invoke(null, [tick]);
            for (int write = 0; write < (tick == 40L ? 3 : perTick * 2); write++)
                probe.GetMethod("Write")!.Invoke(null, [write]);
        }
        Require((string)probe.GetMethod("SaturatedTick")!.Invoke(null, null)! == "41",
            "the saturated tick is not the first tick that saturated: "
            + (string)probe.GetMethod("SaturatedTick")!.Invoke(null, null)!
            + ". A field that keeps overwriting itself names whichever tick "
            + "happened to be last before the read, and a tick that never "
            + "saturated must not be named at all.");
    }

    /// <summary>
    /// The busiest tick keeps its own rows, beside the capped stream.
    /// </summary>
    /// <remarks>
    /// The counters said the host refused 930 further solid writes on one tick
    /// and the client refused none. A count names no cell, and raising the
    /// per-tick cap to see them would spend that width on every retained tick
    /// to buy rows for one -- so the rows of the one tick are kept separately,
    /// bounded, and truthful about being truncated.
    ///
    /// Four things have to hold, and each is a way the record could be worth
    /// nothing. It has to keep the busiest tick rather than the first or the
    /// last that saturated, because sixty-five writes and a thousand writes
    /// are both "saturated" and only one of them is the event. Its count has
    /// to be the tick's true total rather than the rows it kept, or a
    /// truncated record reads as a small burst. It has to hold the rows the
    /// per-tick cap refused, which is the only thing it is for. And the tick
    /// that follows the burst must not empty it.
    /// </remarks>
    private static void VerifyTheBurstRecordKeepsTheBusiestTick()
    {
        Type probe = CompileWriteBudget();
        int perTick = (int)probe.GetField("RowsPerTickLimit",
            BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        int burstLimit = (int)probe.GetField("BurstRowLimit",
            BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Require(burstLimit > perTick,
            "the burst record holds no more rows than the per-tick cap it "
            + "exists to see past: " + burstLimit + " against " + perTick);

        probe.GetMethod("Reset")!.Invoke(null, null);
        probe.GetMethod("Anchor")!.Invoke(null, [0L]);
        WriteTick(probe, 10L, 1000, burstLimit + 40);
        WriteTick(probe, 11L, 5000, burstLimit + 200);
        WriteTick(probe, 12L, 9000, 3);

        string[] burst = Burst(probe);
        Require(burst[FieldTick] == "11",
            "the burst record is not the busiest tick: it named tick "
            + burst[FieldTick] + " over tick 11, which wrote the most");
        Require(burst[FieldCount] == (burstLimit + 200).ToString(),
            "the burst count is the rows kept rather than the writes made: "
            + burst[FieldCount] + " against " + (burstLimit + 200)
            + " writes. A truncated record would then read as a small burst.");
        Require(burst[FieldRowLimit] == burstLimit.ToString(),
            "the burst record does not report the bound it was trimmed to: "
            + burst[FieldRowLimit]);
        string[] rows = burst[FieldRows].Split(',', StringSplitOptions.RemoveEmptyEntries);
        Require(rows.Length == burstLimit,
            "the burst record is not bounded at its declared limit: "
            + rows.Length + " rows against " + burstLimit);
        Require(burst[FieldTruncated] == "truncated",
            "a burst record holding " + rows.Length + " rows of " + burst[FieldCount]
            + " writes did not say it was truncated");
        Require(rows[0] == "11:5000:7:1000:300000:0",
            "the burst record does not start at the tick's first write: "
            + rows[0]);
        Require(rows[burstLimit - 1]
                == "11:" + (5000 + burstLimit - 1) + ":7:1000:300000:0",
            "the burst record stops before the rows the per-tick cap refused, "
            + "which are the only rows it exists to keep: "
            + rows[burstLimit - 1]);
        Require(((string)probe.GetMethod("Ticks")!.Invoke(null, null)!)
                .Split(',').Count(tick => tick == "11") == perTick,
            "the capped stream stopped counting the burst tick at something "
            + "other than the per-tick limit, so the two records disagree");

        // Each record says which window it ranked, inside itself, so a record
        // quoted away from the key that held it still names what it is.
        Require(burst[FieldScope] == "atOrAfterAnchor"
                && Peak(probe)[FieldScope] == "wholeGeneration",
            "the two burst records do not name their own windows: "
            + burst[FieldScope] + " and " + Peak(probe)[FieldScope]);
        // And with no anchor at all, neither is pairable: without a join point
        // there is no coordinate the two peers share, so a record that claimed
        // to be comparable would be claiming something no reader can act on.
        Require(burst[FieldComparable] == "unpaired"
                && Peak(probe)[FieldComparable] == "unpaired",
            "a burst taken before any join point called itself comparable, "
            + "and there is no coordinate the two peers share yet");

        // A tie keeps the incumbent. Otherwise every later tick of the same
        // size takes the record over and the reading names whichever equal
        // tick happened to run last.
        probe.GetMethod("Reset")!.Invoke(null, null);
        probe.GetMethod("Anchor")!.Invoke(null, [0L]);
        WriteTick(probe, 20L, 100, 7);
        WriteTick(probe, 21L, 200, 7);
        Require(Burst(probe)[FieldTick] == "20" && Peak(probe)[FieldTick] == "20",
            "a tick that merely equalled the record took it over, so the "
            + "reading names whichever equal tick happened to run last");

        // Under the limit, nothing is truncated and the rows are the tick.
        probe.GetMethod("Reset")!.Invoke(null, null);
        probe.GetMethod("Anchor")!.Invoke(null, [0L]);
        WriteTick(probe, 30L, 400, 5);
        burst = Burst(probe);
        Require(burst[FieldCount] == "5" && burst[FieldTruncated] == "whole"
                && burst[FieldRows].Split(',').Length == 5,
            "a burst record that kept every row of its tick reported itself "
            + "truncated anyway: " + string.Join("/", burst));

        // Nothing at all, and it says so with a tick no seal can carry rather
        // than with tick zero, which is a real canonical tick.
        probe.GetMethod("Reset")!.Invoke(null, null);
        burst = Burst(probe);
        Require(burst[FieldTick] == "-1" && burst[FieldCount] == "0"
                && burst[FieldRows].Length == 0,
            "an armed trace that has seen no write named a burst tick anyway: "
            + string.Join("/", burst));
        Require(Peak(probe)[FieldTick] == "-1" && Peak(probe)[FieldCount] == "0",
            "the whole-generation record named a tick before any write: "
            + string.Join("/", Peak(probe)));

        VerifyThePreAnchorBurstSurvivesInItsOwnRecord(probe, burstLimit);
    }

    /// <summary>
    /// The anchor rule holds for the comparable record and does not erase the
    /// event.
    /// </summary>
    /// <remarks>
    /// Both halves are the finding. The measured burst was 930 writes on the
    /// host at tick 120 with the join point at 136, and the retention rule --
    /// correctly -- discarded it, because a tick the joiner never ran is a tick
    /// no paired comparison can use. What it reported instead was tick 510 with
    /// two writes: a true answer to a question nobody asked, and the one
    /// measurement this instrument has ever made was gone.
    ///
    /// So the rule stays on the record that is compared and comes off the
    /// record that is read. The two are separately keyed and separately
    /// labelled, and the pre-anchor one says <c>comparable: false</c> outright,
    /// because a reader who pairs it across peers reads a peer that was loading
    /// as a peer that diverged.
    /// </remarks>
    private static void VerifyThePreAnchorBurstSurvivesInItsOwnRecord(
        Type probe, int burstLimit)
    {
        probe.GetMethod("Reset")!.Invoke(null, null);
        probe.GetMethod("Anchor")!.Invoke(null, [0L]);
        WriteTick(probe, 40L, 100, 200);
        probe.GetMethod("Anchor")!.Invoke(null, [90L]);
        WriteTick(probe, 95L, 600, 2);

        string[] burst = Burst(probe);
        Require(burst[FieldTick] == "95" && burst[FieldCount] == "2",
            "a burst from before the join point survived into the record the "
            + "two peers pair, and the joiner was not running this world then: "
            + string.Join("/", burst));
        Require(burst[FieldComparable] == "comparable",
            "a burst at a tick at or after the anchor was reported as one the "
            + "peers cannot pair: " + string.Join("/", burst));

        string[] peak = Peak(probe);
        Require(peak[FieldTick] == "40" && peak[FieldCount] == "200",
            "the pre-anchor burst was lost from the whole-generation record "
            + "too, so the anchor rule discarded the only event this "
            + "instrument has measured: " + string.Join("/", peak));
        Require(peak[FieldComparable] == "unpaired",
            "the pre-anchor record claims to be comparable across peers, and "
            + "a reader pairing it reads a peer that was still loading as a "
            + "peer that diverged: " + string.Join("/", peak));
        string[] peakRows = peak[FieldRows]
            .Split(',', StringSplitOptions.RemoveEmptyEntries);
        Require(peakRows.Length == 200 && peakRows[0] == "40:100:7:1000:300000:0",
            "the whole-generation record kept the count and lost the rows, "
            + "which is the state the count-only reading was already in: "
            + peakRows.Length + " rows");

        // The anchor landing part-way through a tick keeps that tick's rows in
        // the record it hands to. The two records alias one list per tick, so
        // a rule that cleared the shared list on the anchor move would drop
        // the rows already taken and leave a count with nothing under it.
        probe.GetMethod("Reset")!.Invoke(null, null);
        probe.GetMethod("Anchor")!.Invoke(null, [0L]);
        WriteTick(probe, 50L, 100, 300);
        probe.GetMethod("Tick")!.Invoke(null, [60L]);
        probe.GetMethod("Write")!.Invoke(null, [700]);
        probe.GetMethod("Anchor")!.Invoke(null, [55L]);
        probe.GetMethod("Write")!.Invoke(null, [701]);
        burst = Burst(probe);
        Require(burst[FieldTick] == "60" && burst[FieldCount] == "2"
                && burst[FieldRows].Split(',',
                    StringSplitOptions.RemoveEmptyEntries).Length == 2,
            "the anchor landing mid-tick left the comparable record holding a "
            + "count with fewer rows than it counted: "
            + string.Join("/", burst));
        peak = Peak(probe);
        Require(peak[FieldTick] == "50" && peak[FieldCount] == "300"
                && peak[FieldRows].Split(',',
                    StringSplitOptions.RemoveEmptyEntries).Length == burstLimit,
            "the anchor move emptied the whole-generation record's own row "
            + "list, which it shares with no one after the tick ends: "
            + string.Join("/", peak));
    }

    // The fields of a rendered burst record, in the order the driver writes
    // them. Named because two of them were inserted after the first reading
    // and a positional index is the one thing in this file a rename cannot
    // reach.
    private const int FieldScope = 0;
    private const int FieldTick = 1;
    private const int FieldCount = 2;
    private const int FieldRowLimit = 3;
    private const int FieldTruncated = 4;
    private const int FieldComparable = 5;
    private const int FieldRows = 6;

    /// <summary>
    /// A burst record as scope, tick, count, limit, truncation, pairability
    /// and rows.
    /// </summary>
    private static string[] Burst(Type probe)
        => ((string)probe.GetMethod("Burst")!.Invoke(null, null)!).Split('/', 7);

    /// <summary>
    /// The same, for the record that ranks the whole generation.
    /// </summary>
    private static string[] Peak(Type probe)
        => ((string)probe.GetMethod("Peak")!.Invoke(null, null)!).Split('/', 7);

    /// <summary>
    /// Writes one tick's worth of cells through the extracted trace.
    /// </summary>
    private static void WriteTick(Type probe, long tick, int firstCell, int writes)
    {
        probe.GetMethod("Tick")!.Invoke(null, [tick]);
        for (int write = 0; write < writes; write++)
            probe.GetMethod("Write")!.Invoke(null, [firstCell + write]);
    }

    /// <summary>
    /// An empty row set says which of three things it is.
    /// </summary>
    /// <remarks>
    /// The reading that prompted this was a 930-write burst on the host at one
    /// tick and nothing on the client at the same tick, and the likeliest
    /// explanation was that the joiner had not finished loading its world and
    /// had no cells to write into -- the probe watching one running peer and
    /// one loading peer, not a divergence. Likeliest is not measured, and the
    /// trace could not settle it: "no rows here" was a peer that never ran that
    /// tick, a peer that ran it with no grid, and a peer that ran it and wrote
    /// nothing, all spelled the same way.
    ///
    /// Two coordinates separate them, both per generation and both taken on
    /// the seal rather than on the sampling cadence, because a joiner's first
    /// tick is not a multiple of thirty. firstSealedTick is the earliest
    /// canonical tick this peer stamped at all -- a joiner never runs the ticks
    /// before its join point, so a tick below it was not observed rather than
    /// observed quiet. gridLiveTick is the earliest of those at which
    /// Grid.CellCount was above zero, which is the same liveness test the grid
    /// probe applies and the exact condition "had cells to write into" names.
    ///
    /// What they cannot say is why a peer had no world, and they are not asked
    /// to: the question is whether an absent row is the instrument or the
    /// colony, and a tick this peer never sealed answers it.
    /// </remarks>
    private static void VerifyAnAbsentRowSaysWhetherThisPeerHadAWorld()
    {
        string trace = Uncommented(DebugTool(TraceFile));
        string note = Method(trace, "NoteCanonicalSeal");
        Require(note.Contains("if (_firstSealedTick < 0L) _firstSealedTick = seal.Tick;",
                StringComparison.Ordinal),
            "the trace no longer records the earliest canonical tick this peer "
            + "stamped, so a tick a joiner never ran reads exactly like a tick "
            + "it ran and wrote nothing on");
        Require(note.Contains(
                "if (_gridLiveTick < 0L && Grid.CellCount > 0) _gridLiveTick = seal.Tick;",
                StringComparison.Ordinal),
            "the trace no longer records when this peer's grid became live, "
            + "so a peer with no cells to write into cannot be told from one "
            + "that had them and did not write");
        // Both are taken on every seal, not inside the generation-change
        // block. Inside it they would be written once at the first seal of the
        // generation and the grid one would latch at whatever the grid was
        // then -- which on a joiner is before its world exists.
        int generationBlock = note.IndexOf("if (generation != _canonicalGeneration)",
            StringComparison.Ordinal);
        int stamp = note.IndexOf("_sealedTick = seal.Tick;", StringComparison.Ordinal);
        Require(generationBlock >= 0 && stamp > generationBlock,
            "NoteCanonicalSeal no longer stamps after its generation check");
        Require(note.IndexOf("if (_gridLiveTick < 0L && Grid.CellCount > 0)",
                StringComparison.Ordinal) > stamp,
            "the grid liveness is read inside the generation-change block, so "
            + "it is taken once at the first seal of the generation -- which "
            + "on a joiner is before its world exists -- and never again");
        // And both are per generation, or a second session in one process
        // would report the first one's coordinates.
        string reset = note[generationBlock..stamp];
        foreach (string cleared in new[] { "_firstSealedTick = -1L;", "_gridLiveTick = -1L;" })
            Require(reset.Contains(cleared, StringComparison.Ordinal),
                "a canonical generation change does not clear " + cleared.Trim()
                + " so the next generation reports the previous one's world "
                + "timeline, which is the process-lived-state defect this "
                + "repository keeps paying for");
        Require(Method(trace, "Reset").Contains("_firstSealedTick = -1L;",
                    StringComparison.Ordinal)
                && Method(trace, "Reset").Contains("_gridLiveTick = -1L;",
                    StringComparison.Ordinal),
            "arming the trace does not clear the world timeline");
        // Reported, or none of the above reaches a reader.
        string capture = Method(trace, "Capture");
        foreach (string field in new[] { "firstSealedTick", "gridLiveTick" })
            Require(capture.Contains("[\"" + field + "\"] = _" + field,
                    StringComparison.Ordinal),
                "the grid_cells response does not carry " + field
                + ", so the coordinate exists and no reader can see it");
        // Never behind the session window: this has to behave during a world
        // load, which is exactly the interval it measures.
        Require(!trace.Contains("CanonicalSessionWindow", StringComparison.Ordinal),
            "the trace gates on the canonical session window, which is closed "
            + "during the world load this instrument exists to observe");
    }

    /// <summary>
    /// Both ingress points exist in the installed game and are patchable.
    /// </summary>
    /// <remarks>
    /// Read out of the installed Assembly-CSharp rather than asserted about
    /// the source, because the claim is about the game and not about this
    /// repository. Three things have to hold and each has bitten this project:
    ///
    /// Neither the method nor its declaring type may be generic. Mono shares
    /// one native body across a generic method's reference-type
    /// instantiations, so patching one fires the prefix for all of them with
    /// mismatched arguments -- which threw out of Game.OnSpawn on a rig run.
    ///
    /// The overload has to be exactly the one named, because AccessTools picks
    /// by parameter type list and a silent miss returns null.
    ///
    /// The parameter names have to be the ones the prefixes declare, because
    /// Harmony binds a prefix's arguments by name and a rename hands the
    /// prefix a default instead of the argument.
    /// </remarks>
    private static void VerifyTheIngressPointsAreTheShapeMonoCanPatch()
    {
        using AssemblyDefinition game = ReadGameAssembly();
        TypeDefinition messages = Type(game, "SimMessages");
        Require(!messages.HasGenericParameters,
            "SimMessages became a generic type, which Mono cannot patch per "
            + "instantiation");
        // The lists AccessTools is actually handed, read out of Install rather
        // than restated here. Restating them would check the game against this
        // test instead of against the probe, and AccessTools answers a list it
        // cannot match with null -- a patch that is simply absent, on a build
        // that starts and runs and reports nothing.
        (string Name, string[] Types)[] requested = RequestedTargets();
        Require(requested.Length == 2
                && requested.Any(target => target.Name == "ModifyCell")
                && requested.Any(target => target.Name == "Dig"),
            "the trace asks AccessTools for something other than "
            + "SimMessages.ModifyCell and SimMessages.Dig: "
            + string.Join(", ", requested.Select(target => target.Name)));
        var resolved = new Dictionary<string, MethodDefinition>(StringComparer.Ordinal);
        foreach ((string name, string[] types) in requested)
        {
            MethodDefinition method = Overload(messages, name, types);
            resolved[name] = method;
            Require(method.IsStatic, "SimMessages." + name + " is no longer static");
            Require(!method.HasGenericParameters,
                "SimMessages." + name + " is a generic method, which Mono "
                + "cannot patch per instantiation");
            Require(method.HasBody,
                "SimMessages." + name + " has no IL body, so Harmony cannot "
                + "rewrite it");
        }
        MethodDefinition modify = resolved["ModifyCell"];
        MethodDefinition dig = resolved["Dig"];
        // The names the prefixes bind by, in the order the prefixes declare
        // them. A rename in the game must fail here, not silently at runtime.
        foreach (string bound in new[]
                 { "gameCell", "elementIdx", "temperature", "mass", "replace_type" })
            Require(modify.Parameters.Any(parameter => parameter.Name == bound),
                "SimMessages.ModifyCell no longer has a parameter named '"
                + bound + "', which is how Harmony binds the prefix's argument");
        Require(dig.Parameters.Any(parameter => parameter.Name == "gameCell"),
            "SimMessages.Dig no longer has a parameter named 'gameCell'");
        // The operation code the rows carry is the enum's own value, so the
        // two peers' rows only mean the same thing while the enum does.
        TypeDefinition replace = Nested(messages, "ReplaceType");
        foreach ((string field, int value) in
                 new[] { ("None", 0), ("Replace", 1), ("ReplaceAndDisplace", 2) })
            Require(replace.Fields.Any(candidate => candidate.Name == field
                    && candidate.HasConstant && (int)candidate.Constant == value),
                "SimMessages.ReplaceType." + field + " is no longer " + value
                + ", so the operation code in a trace row means something else");
        // The prefixes name exactly these two, and the manifest of Debug hooks
        // in ProductionCatalogCommandTests counts them.
        string install = Method(Uncommented(DebugTool(TraceFile)), "Install");
        Require(Count(install, "harmony.Patch(") == 2,
            "the solid write trace patches a number of targets other than the "
            + "two this check verifies against the installed game");
    }

    /// <summary>
    /// Watching the funnel really is watching every managed cell write.
    /// </summary>
    /// <remarks>
    /// The seam was chosen on this claim, so the claim is measured rather than
    /// recited. Every one of <c>SimMessages</c>' own cell-content wrappers must
    /// call <c>ModifyCell</c>, or the funnel is not a funnel and the trace has
    /// a blind spot no amount of filtering would reveal.
    ///
    /// The same scan is what gives up the caller's name: the wrappers take a
    /// CellEventLogger event that names them and none of them passes it on, so
    /// the funnel cannot see who called it. That is the cost of coverage, and
    /// it is recorded here rather than rediscovered.
    ///
    /// <c>Dig</c> is checked from the other side: it must *not* route through
    /// the funnel, which is why it needs an ingress point of its own.
    /// </remarks>
    private static void VerifyTheFunnelCoversEveryManagedCellWrite()
    {
        using AssemblyDefinition game = ReadGameAssembly();
        TypeDefinition messages = Type(game, "SimMessages");
        foreach (string wrapper in new[]
                 {
                     "AddRemoveSubstance", "ReplaceElement",
                     "ReplaceAndDisplaceElement", "ModifyMass",
                 })
        {
            MethodDefinition[] overloads = messages.Methods
                .Where(method => method.Name == wrapper && method.HasBody)
                .ToArray();
            Require(overloads.Length > 0,
                "SimMessages." + wrapper + " is gone from the game");
            foreach (MethodDefinition overload in overloads)
                Require(Calls(overload, "ModifyCell") || Calls(overload, wrapper),
                    "SimMessages." + wrapper + " no longer reaches ModifyCell, "
                    + "so the funnel the solid write trace watches has a blind "
                    + "spot");
        }
        MethodDefinition dig = Overload(messages, "Dig",
            "System.Int32", "System.Int32", "System.Boolean", "System.Boolean");
        Require(!Calls(dig, "ModifyCell"),
            "SimMessages.Dig now routes through ModifyCell, so the trace "
            + "records every dig twice");
        // The two suspects the seam choice had to rule out, verified rather
        // than assumed. Neither writes solid grid mass: OnDigComplete reads a
        // randomised position and spawns a pickupable object, and the leak
        // coroutine moves a kilogram of liquid.
        TypeDefinition damage = Type(game, "WorldDamage");
        MethodDefinition digComplete = Method(damage, "OnDigComplete");
        Require(!Calls(digComplete, "ModifyCell")
                && !Calls(digComplete, "AddRemoveSubstance")
                && !Calls(digComplete, "Dig"),
            "WorldDamage.OnDigComplete now writes cell contents, so the "
            + "dig-completion path is an ingress point in its own right and "
            + "the trace no longer covers it");
        Require(Calls(digComplete, "CellToPos") && Calls(digComplete, "SpawnResource"),
            "WorldDamage.OnDigComplete no longer draws a randomised position "
            + "for a spawned resource, so the recorded reason that draw cannot "
            + "move grid mass has to be re-established");
    }

    /// <summary>
    /// The trace observes and never drives.
    /// </summary>
    private static void VerifyTheTraceStaysObservational()
    {
        string trace = Uncommented(DebugTool(TraceFile));
        Require(trace.TrimStart().StartsWith("#if DEBUG", StringComparison.Ordinal)
                && trace.TrimEnd().EndsWith("#endif", StringComparison.Ordinal),
            "the solid write trace is not Debug-only, so it would ship");
        // A Harmony prefix skips its original by returning false and rewrites
        // the call by taking __result or a ref argument. Neither prefix here
        // may do either: this is an observation of a message on its way to the
        // simulation, and a probe that can change the message is measuring
        // itself.
        foreach (string prefix in new[] { "ModifyCellPrefix", "DigPrefix" })
        {
            string body = Method(Uncommented(DebugTool(TraceFile)), prefix);
            Require(body.StartsWith("private static void ", StringComparison.Ordinal),
                prefix + " no longer returns void, so it can skip the message "
                + "it is supposed to be watching");
            Require(!body.Contains("__result", StringComparison.Ordinal)
                    && !body.Contains("ref ", StringComparison.Ordinal)
                    && !body.Contains("out ", StringComparison.Ordinal),
                prefix + " takes a by-reference or result argument, which "
                + "makes it able to rewrite the write it is observing");
        }
        Require(Count(Method(Uncommented(DebugTool(TraceFile)), "Install"),
                    "prefix: new HarmonyMethod(") == 2
                && !Method(Uncommented(DebugTool(TraceFile)), "Install")
                    .Contains("transpiler", StringComparison.Ordinal),
            "the trace installs something other than two plain prefixes");
        Require(!trace.Contains("Debug.LogError", StringComparison.Ordinal),
            "Debug.LogError arms the Klei crash dialog and quits at the next "
            + "scene load, which would end the run this instrument is for");
        // Reads the grid, never writes it, and calls nothing that submits.
        Require(!Regex.IsMatch(trace, @"Grid\.\w+\[[^\]]+\]\s*=(?!=)"),
            "the solid write trace assigns into the grid it is watching");
        foreach (string forbidden in new[]
                 {
                     "SimMessages.ModifyCell(", "SimMessages.Dig(",
                     "SimMessages.AddRemoveSubstance(", "StartCoroutine(",
                 })
            Require(!trace.Contains(forbidden, StringComparison.Ordinal),
                "the solid write trace calls " + forbidden + ", which makes it "
                + "a participant in the thing it is measuring");
        // The stamp comes from post-execution seals only. A host also seals
        // pre-execution, and a stamp taken from any seal would put the two
        // peers a tick apart for the whole run.
        string note = Method(Uncommented(DebugTool(TraceFile)), "NoteCanonicalSeal");
        Require(note.Contains("seal.Phase != StateHashSealPhase.PostExecution",
                StringComparison.Ordinal),
            "the canonical stamp is taken from any seal phase, so the host's "
            + "pre-execution seal moves its rows a tick away from the client's");
        string watch = Uncommented(DebugTool("AgentControl/AgentCellSampleWatch.cs"));
        int stamp = watch.IndexOf("AgentSolidWriteTrace.NoteCanonicalSeal(",
            StringComparison.Ordinal);
        int cadence = watch.IndexOf("!ShouldCapture(__result)", StringComparison.Ordinal);
        Require(stamp >= 0 && cadence > stamp,
            "the canonical stamp is taken behind the sampling cadence, which "
            + "rounds every write down to the last multiple of the sample "
            + "interval and throws away the resolution the trace is for");
        // The budgets are the shared canonical rule's, not a per-process count
        // of what this peer happened to see.
        Require(trace.Contains("CanonicalSealDistance.Of(", StringComparison.Ordinal)
                && !trace.Contains("Math.Abs(", StringComparison.Ordinal),
            "the write trace carries its own copy of the distance arithmetic, "
            + "and two copies of a ranking rule are two rules");
    }

    /// <summary>
    /// The band arithmetic of the walk and of the dump, side by side.
    /// </summary>
    /// <remarks>
    /// Both expressions are lifted out of the production source as text, so a
    /// change to either shows up here as a disagreement rather than as a
    /// silently different band on a rig run.
    /// </remarks>
    private static Type CompileBandMembership()
    {
        string capture = Method(DebugTool(ProbeFile), "Capture");
        string dump = Method(DebugTool(ProbeFile), "CaptureBandSolidDump");
        Require(capture.Contains("int band = cell / width * Bands / height;",
                StringComparison.Ordinal),
            "the walk no longer assigns a cell to its band with "
            + "`cell / width * Bands / height`, so the expression this check "
            + "drives is not the one running");
        Require(dump.Contains("if (row * Bands / height != band) continue;",
                StringComparison.Ordinal),
            "the dump no longer selects its rows with `row * Bands / height`, "
            + "so the expression this check drives is not the one running");
        return Compile("BandMembership", """
            namespace ONI_Together.DebugTools.AgentControl {
            public static class Probe {
                private const int Bands = 16;
                public static string Walked(int width, int height, int band) {
                    var rows = new SortedSet<int>();
                    for (int cell = 0; cell < width * height; cell++)
                        if (cell / width * Bands / height == band)
                            rows.Add(cell / width);
                    return string.Join(",", rows);
                }
                public static string Dumped(int width, int height, int band) {
                    var rows = new List<int>();
                    for (int row = 0; row < height; row++) {
                        if (row * Bands / height != band) continue;
                        rows.Add(row);
                    }
                    return string.Join(",", rows);
                }
            }}
            """);
    }

    /// <summary>
    /// The selector parser, lifted out of the census.
    /// </summary>
    /// <remarks>
    /// It touches no game type -- it is validation over a JSON object -- which
    /// is exactly why it can be driven here rather than asserted about on a
    /// two-machine run. The band count it validates against is stubbed at the
    /// production value and pinned by the compiled selection check, so a change
    /// to the real one cannot make this silently permissive.
    /// </remarks>
    private static Type CompileBandSelector()
    {
        SyntaxNode probe = CellSampleWatchRegressionTests.DebugFile(ProbeFile);
        int bands = CellSampleWatchRegressionTests.Constant(probe, "Bands");
        return Compile("BandSelector",
            "namespace ONI_Together.DebugTools.AgentControl {\n"
            + "public static class AgentGridDigestProbe { public const int Bands = "
            + bands + "; }\n"
            + "public static class Probe {\n"
            + Method(DebugTool(CensusFile), "ParseBand") + "\n"
            + """
              public static int Band(string args) {
                  try {
                      return ParseBand(args == null
                          ? null : Newtonsoft.Json.Linq.JObject.Parse(args));
                  } catch (System.ArgumentException) { return -2; }
              }
              """
            + "}}");
    }

    /// <summary>
    /// The write trace's retention, lifted out of the trace.
    /// </summary>
    /// <remarks>
    /// The production <c>Record</c> itself, with the two things it reads from
    /// outside supplied by the driver: the canonical stamp, which the seal
    /// postfix sets, and the join-point anchor, which is stubbed here because
    /// its lookup needs a live generation and none of it decides which row is
    /// kept.
    /// </remarks>
    private static Type CompileWriteBudget()
    {
        SyntaxNode syntax = DebugSyntax(DebugTool(TraceFile));
        var members = new List<string>();
        foreach (string name in new[] { "RetainedRowLimit", "RowsPerTickLimit" })
            members.Add(syntax.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(field => field.Declaration.Variables
                    .Any(variable => variable.Identifier.ValueText == name))
                .ToString()
                .Replace("internal const", "private const", StringComparison.Ordinal));
        members.Add(syntax.DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Single(field => field.Declaration.Variables
                .Any(variable => variable.Identifier.ValueText == "BurstRowLimit"))
            .ToString()
            .Replace("internal const", "private const", StringComparison.Ordinal));
        members.Add("private static long _canonicalGeneration;");
        members.Add("private static long _sealedTick = -1L;");
        members.Add("private static int _rowsThisTick;");
        members.Add("private static long _saturatedTicks, _saturatedRows;");
        members.Add("private static long _saturatedTick = -1L;");
        members.Add("private static long _unstamped, _dropped;");
        members.Add("private static List<SolidWrite> _rows = new List<SolidWrite>();");
        members.Add("private static long _burstTick = -1L, _burstCount;");
        members.Add("private static long _peakTick = -1L, _peakCount;");
        members.Add("private static long _tickRowsTick = -1L;");
        members.Add("private static List<string> _burstRows = new List<string>();");
        members.Add("private static List<string> _peakRows = new List<string>();");
        members.Add("private static List<string> _tickRows = new List<string>();");
        foreach (string name in new[]
                 {
                     "Record", "Row", "NoteBurstRow", "ForgetBurst",
                     "ForgetAnchoredBurst", "DropRowsBeforeAnchor",
                     "EvictBeyondBudget", "Milli", "CaptureBurst",
                 })
            members.Add(Method(DebugTool(TraceFile), name));
        members.Add(syntax.DescendantNodes().OfType<StructDeclarationSyntax>()
            .Single(declared => declared.Identifier.ValueText == "SolidWrite")
            .ToString());
        string shared = DebugSyntax(DebugTool("AgentControl/CanonicalSealDistance.cs"))
            .DescendantNodes().OfType<ClassDeclarationSyntax>().Single().ToString()
            .Replace("internal static", "public static", StringComparison.Ordinal);
        return Compile("WriteBudget",
            "namespace ONI_Together.DebugTools.AgentControl {\n" + shared + "\n"
            + "public static class CanonicalJoinPointObservation {\n"
            + "  public static long Anchor;\n"
            + "  public static long ExecutedTick(long generation) => Anchor;\n"
            + "}\n"
            + "public static class Probe {\n" + string.Join("\n", members) + "\n"
            + WriteDriver + "}}");
    }

    private const string WriteDriver = """
        public static void Reset() {
            _rows = new List<SolidWrite>();
            _sealedTick = -1L; _rowsThisTick = 0;
            _saturatedTicks = _saturatedRows = _unstamped = _dropped = 0L;
            _saturatedTick = -1L;
            ForgetBurst();
            CanonicalJoinPointObservation.Anchor = 0L;
        }
        public static void Anchor(long anchor) {
            CanonicalJoinPointObservation.Anchor = anchor;
        }
        public static void Tick(long tick) { _sealedTick = tick; _rowsThisTick = 0; }
        public static void Write(int cell) { Record(cell, 7, 1f, 300f, 0); }
        public static string Ticks() {
            return string.Join(",", _rows.Select(row => row.Tick));
        }
        public static string Counters() {
            return "rows=" + _rows.Count + ";saturatedTicks=" + _saturatedTicks
                + ";saturatedRows=" + _saturatedRows + ";unstamped=" + _unstamped;
        }
        public static string SaturatedTick() {
            return _saturatedTick.ToString();
        }
        public static string Burst() {
            return Render("atOrAfterAnchor", _burstTick, _burstCount, _burstRows);
        }
        public static string Peak() {
            return Render("wholeGeneration", _peakTick, _peakCount, _peakRows);
        }
        private static string Render(
            string scope, long tick, long count, List<string> kept) {
            JObject burst = CaptureBurst(scope,
                CanonicalJoinPointObservation.Anchor, tick, count, kept);
            return burst["scope"] + "/" + burst["tick"] + "/" + burst["count"]
                + "/" + burst["rowLimit"] + "/"
                + ((bool)burst["truncated"] ? "truncated" : "whole") + "/"
                + ((bool)burst["comparable"] ? "comparable" : "unpaired") + "/"
                + string.Join(",",
                    ((JArray)burst["rows"]).Select(row => (string)row));
        }
        """;

    /// <summary>
    /// The (name, parameter type) pairs <c>Install</c> hands AccessTools.
    /// </summary>
    /// <remarks>
    /// Read as text and mapped to CLR names, so the check above is against the
    /// argument list the running code actually passes. C# keyword aliases and
    /// the one nested enum are spelled out; anything else fails loudly rather
    /// than being guessed at, because a silently mistranslated type would make
    /// the resolution check pass against a method the probe never asks for.
    /// </remarks>
    private static (string Name, string[] Types)[] RequestedTargets()
    {
        var clr = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["int"] = "System.Int32", ["uint"] = "System.UInt32",
            ["ushort"] = "System.UInt16", ["short"] = "System.Int16",
            ["byte"] = "System.Byte", ["sbyte"] = "System.SByte",
            ["float"] = "System.Single", ["double"] = "System.Double",
            ["bool"] = "System.Boolean", ["long"] = "System.Int64",
            ["SimMessages.ReplaceType"] = "SimMessages/ReplaceType",
        };
        var targets = new List<(string, string[])>();
        foreach (Match request in Regex.Matches(
                     Method(Uncommented(DebugTool(TraceFile)), "Install"),
                     @"AccessTools\.Method\(\s*typeof\(SimMessages\)\s*,\s*"
                     + @"nameof\(SimMessages\.(\w+)\)\s*,\s*new\[\]\s*\{([^}]*)\}"))
        {
            string[] types = Regex.Matches(request.Groups[2].Value,
                    @"typeof\(\s*([\w.]+)\s*\)")
                .Select(found => clr.TryGetValue(found.Groups[1].Value,
                    out string? mapped)
                    ? mapped
                    : throw new InvalidOperationException(
                        "the target list names a type this check cannot map to "
                        + "a CLR name: " + found.Groups[1].Value))
                .ToArray();
            targets.Add((request.Groups[1].Value, types));
        }
        return targets.ToArray();
    }

    private static bool Calls(MethodDefinition method, string callee)
        => method.HasBody && method.Body.Instructions.Any(instruction =>
            (instruction.OpCode == OpCodes.Call
                || instruction.OpCode == OpCodes.Callvirt)
            && instruction.Operand is MethodReference reference
            && reference.Name == callee);

    private static MethodDefinition Overload(
        TypeDefinition type, string name, params string[] parameters)
        => type.Methods.SingleOrDefault(method => method.Name == name
               && method.Parameters.Select(parameter =>
                   parameter.ParameterType.FullName).SequenceEqual(parameters))
           ?? throw new InvalidOperationException(
               type.Name + "." + name + "(" + string.Join(", ", parameters)
               + ") is gone from the game, so AccessTools resolves it to null "
               + "and the patch is silently absent");

    private static MethodDefinition Method(TypeDefinition type, string name)
        => type.Methods.SingleOrDefault(method => method.Name == name)
           ?? throw new InvalidOperationException(
               type.Name + "." + name + " is gone from the game");

    private static TypeDefinition Type(AssemblyDefinition game, string name)
        => game.MainModule.Types.SingleOrDefault(type => type.Name == name)
           ?? throw new InvalidOperationException(name + " is gone from the game");

    private static TypeDefinition Nested(TypeDefinition type, string name)
        => type.NestedTypes.SingleOrDefault(nested => nested.Name == name)
           ?? throw new InvalidOperationException(
               type.FullName + "/" + name + " is gone from the game");

    private static AssemblyDefinition ReadGameAssembly()
        => AssemblyDefinition.ReadAssembly(Path.Combine(
            System.Xml.Linq.XDocument.Load("Directory.Build.props.user")
                .Descendants("GameLibsFolder").Single().Value,
            "Assembly-CSharp.dll"));

    private static int Count(string text, string needle)
    {
        int total = 0;
        for (int index = text.IndexOf(needle, StringComparison.Ordinal);
             index >= 0;
             index = text.IndexOf(needle, index + 1, StringComparison.Ordinal))
            total++;
        return total;
    }

    private static Type Compile(string label, string body)
    {
        string source = "using System; using System.Linq; "
            + "using System.Collections.Generic; using Newtonsoft.Json.Linq;\n"
            + body;
        string game = System.Xml.Linq.XDocument.Load("Directory.Build.props.user")
            .Descendants("GameLibsFolder").Single().Value;
        string json = Path.Combine(game, "Newtonsoft.Json.dll");
        Assembly.LoadFrom(json);
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Append(json).Distinct();
        var compilation = CSharpCompilation.Create(label + "_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, label + " extraction failed: "
            + string.Join("; ", result.Diagnostics.Where(
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
        return Assembly.Load(bytes.ToArray())
            .GetType("ONI_Together.DebugTools.AgentControl.Probe")!;
    }

    private static string Method(string source, string name)
        => DebugSyntax(source).DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name)
            .ToString();

    private static string DebugTool(string relative)
        => File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/DebugTools", relative));

    private static SyntaxNode DebugSyntax(string source)
        => CSharpSyntaxTree.ParseText(
                source, new CSharpParseOptions(preprocessorSymbols: ["DEBUG"]))
            .GetRoot();

    /// <summary>
    /// The same source with every comment replaced by whitespace.
    /// </summary>
    /// <remarks>
    /// Every negative assertion here reads this rather than the raw file: the
    /// remarks in the probe files quote the identifiers being asserted absent.
    /// One line, forwarding to <see cref="SourceCommentBlanking"/>, which is
    /// the only copy of the stripper and carries the reasoning.
    /// </remarks>
    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
