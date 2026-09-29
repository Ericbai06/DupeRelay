using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the canonical path-probe batch: what it probes, in what order, how
/// many, and what it gives back to the pools.
/// </summary>
/// <remarks>
/// The game schedules probing once per rendered frame through
/// AsyncPathProber.Manager.TickFrame, whose only call site is Game.Update.
/// That carries three per-process quantities into the chain that decides what
/// duplicants do: candidates are enumerated out of a Dictionary&lt;Navigator,
/// int&gt; keyed on reference hashes; they are then sorted with List.Sort, an
/// unstable introsort, under a comparator that compares nothing but a
/// staleness counter, so ties -- which are the norm, since every navigator
/// starts at 10000 and they all advance together -- resolve arbitrarily; and
/// results arrive from a worker thread whenever it finishes while
/// activeSerialNo advances per rendered frame. Reachability decides which
/// chores a duplicant can see, and chores decide where it walks.
///
/// The replacement runs one bounded synchronous batch per canonical sub-step,
/// on the main thread, selecting by staleness descending then
/// KPrefabID.InstanceID ascending.
///
/// These tests execute the extracted scheduler against small stubs rather than
/// reading its source wherever they can. A comparator that left ties, or one
/// that broke them on a reference hash, would still contain every string a
/// text assertion could look for; only sorting the same candidates from
/// several starting permutations and demanding one answer can tell them apart.
/// </remarks>
internal static class CanonicalPathProbeRegressionTests
{
    private const string TargetId = "pathing.tick-frame";
    private const string PrefixName = "CanonicalPathProbePrefix";
    private const string SchedulerName = "CanonicalPathProbeScheduler";
    private const string SchedulerFile = "Simulation/CanonicalPathProbeScheduler.cs";

    internal static void Verify()
    {
        VerifyTheRenderClockedPassIsBoundAndRefused();
        VerifyTheComparatorIsATotalOrder();
        VerifyTheOrderingKeyIsNeverAPerProcessValue();
        VerifyTheBatchIsDrivenBeforeTheBrainPass();
        VerifyTheBatchOrdersAndBoundsWhatItProbes();
        VerifyThePoolReleaseContract();
        VerifyTheWorldSpawnBoundaryForgetsTheScratchState();
    }

    /// <summary>
    /// The original is refused for the length of the session, and the
    /// replacement never reaches for it.
    /// </summary>
    /// <remarks>
    /// Calling TickFrame during a session -- even only to collect finished
    /// results -- would advance activeSerialNo a second time, re-age every
    /// candidate and re-queue up to four orders behind the canonical batch's
    /// back, which is the whole defect wearing a different hat.
    /// </remarks>
    private static void VerifyTheRenderClockedPassIsBoundAndRefused()
    {
        Require(Read("Harmony/NativeHarmonyTargetCatalog.Abi.cs").DescendantNodes()
                .OfType<InvocationExpressionSyntax>().Any(call =>
                    call.Expression.ToString() == "RegisterInfrastructure"
                    && call.ArgumentList.ToString().Contains(TargetId, StringComparison.Ordinal)
                    && call.ArgumentList.ToString().Contains(
                        "Signature<AsyncPathProber.Manager>(", StringComparison.Ordinal)
                    && call.ArgumentList.ToString().Contains(
                        "nameof(AsyncPathProber.Manager.TickFrame)", StringComparison.Ordinal)),
            "the path-probe target does not bind AsyncPathProber.Manager.TickFrame exactly");

        // The manifest is what refuses to start rather than running a session
        // with a silently missing patch, so the target has to be named there
        // too. The count itself is pinned by the presentation-entry contract.
        string manifest = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native/Abi/NativeGameAbiManifest.cs"));
        Require(manifest.Contains("\"" + TargetId + "\"", StringComparison.Ordinal)
                && manifest.Contains(
                    "Native AsyncPathProber.Manager.TickFrame infrastructure target is unavailable.",
                    StringComparison.Ordinal),
            "the manifest does not require the path-probe target by name");

        Require(Read("Harmony/NativeHarmonyBootstrap.cs").DescendantNodes()
                .OfType<InvocationExpressionSyntax>().Any(call =>
                    call.Expression.ToString() == "PatchPrefix"
                    && call.ArgumentList.ToString().Contains(TargetId, StringComparison.Ordinal)
                    && call.ArgumentList.ToString().Contains(PrefixName, StringComparison.Ordinal)),
            "the canonical probe refusal is not installed on the path-probe target");

        // The refusal itself, executed. A prefix that returned true inside a
        // session would leave both schedulers running.
        MethodInfo evaluate = CompileRefusal();
        Require(!(bool)evaluate.Invoke(null, [true])!,
            "a session still lets the render clock schedule path probing");
        Require((bool)evaluate.Invoke(null, [false])!,
            "single-player path probing no longer reaches the game's own scheduler");

        // And the replacement must not call the original from the other side
        // either, for the serial and re-ageing reasons above.
        Require(!Identifiers(Scheduler()).Contains("TickFrame"),
            "the canonical batch calls the original TickFrame");
    }

    /// <summary>
    /// The comparator is a total order, so the input order cannot survive it.
    /// </summary>
    /// <remarks>
    /// This is the load-bearing property. Determinism does not need the
    /// dictionary to enumerate stably; it needs the comparison to leave no
    /// pair unresolved, because List.Sort is an unstable introsort and hands
    /// every unresolved pair back to whatever order it was given.
    /// </remarks>
    private static void VerifyTheComparatorIsATotalOrder()
    {
        // A tie broken on the navigator itself -- a reference hash, a Unity
        // handle, a name -- would be total, would be permutation-invariant
        // within one process, and would still diverge across two. Only the two
        // integers may reach the comparison.
        MethodDeclarationSyntax compare = Method(Scheduler(), "Compare");
        Require(!compare.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(access => access.Name.Identifier.ValueText == "Navigator"),
            "the comparator reaches the navigator object instead of its two ordering integers");

        Type probe = CompileComparator();
        MethodInfo sign = probe.GetMethod("Sign")!;
        MethodInfo sort = probe.GetMethod("Sort")!;
        int Sign(int leftStaleness, int leftId, int rightStaleness, int rightId)
            => (int)sign.Invoke(null, [leftStaleness, leftId, rightStaleness, rightId])!;

        Require(Sign(10000, 5, 10000, 5) == 0,
            "a candidate does not compare equal to itself");
        // Staleness descending: the navigator that has waited longest goes
        // first, which is the game's own intent and the reason the counter
        // exists at all.
        Require(Sign(10001, 900, 10000, 1) < 0 && Sign(10000, 1, 10001, 900) > 0,
            "the staler candidate is not probed first");
        // The tie-break, which is the part the game has not got. Every
        // navigator starts at 10000 and they all advance together, so this is
        // the branch that decides almost every comparison in practice.
        Require(Sign(10000, 4, 10000, 9) < 0 && Sign(10000, 9, 10000, 4) > 0,
            "equal staleness is not broken by ascending instance id");

        int[] stalenesses = [0, 3, 10, 10000];
        int[] ids = [1, 2, 57, 4096];
        foreach (int leftStaleness in stalenesses)
            foreach (int leftId in ids)
                foreach (int rightStaleness in stalenesses)
                    foreach (int rightId in ids)
                    {
                        int forward = Sign(leftStaleness, leftId, rightStaleness, rightId);
                        int backward = Sign(rightStaleness, rightId, leftStaleness, leftId);
                        Require(forward == -backward,
                            "the comparison is not antisymmetric at "
                            + leftStaleness + "/" + leftId + " against "
                            + rightStaleness + "/" + rightId);
                        // Two candidates that name different entities must
                        // never compare equal: an equal pair is a pair the
                        // unstable sort gets to order, and it orders it out of
                        // the dictionary's enumeration history.
                        Require(leftId == rightId || forward != 0,
                            "two distinct candidates compare equal at "
                            + leftStaleness + "/" + leftId + " against "
                            + rightStaleness + "/" + rightId);
                    }

        // The proof that the input order is actually gone: the same six
        // candidates, three of them tied on staleness and two more tied with
        // each other, sorted from all 720 starting permutations. A comparator
        // that left ties passes every assertion above and fails here, because
        // .NET sorts a list this short with a stable insertion sort and hands
        // ties straight back in the order they arrived.
        int[] staleness = [10000, 10000, 10000, 3, 3, 0];
        int[] identity = [7, 2, 5, 9, 1, 4];
        int[] expected = [2, 5, 7, 1, 9, 4];
        int permutations = 0;
        foreach (int[] order in Permutations([0, 1, 2, 3, 4, 5]))
        {
            int[] shuffledStaleness = order.Select(slot => staleness[slot]).ToArray();
            int[] shuffledIdentity = order.Select(slot => identity[slot]).ToArray();
            int[] sorted = (int[])sort.Invoke(null, [shuffledStaleness, shuffledIdentity])!;
            Require(sorted.SequenceEqual(expected),
                "the sorted order depends on the input order: from ["
                + string.Join(",", shuffledIdentity) + "] the batch would probe ["
                + string.Join(",", sorted) + "]");
            permutations++;
        }
        Require(permutations == 720, "the permutation sweep did not run");
    }

    /// <summary>
    /// Nothing this process invented may become an ordering key.
    /// </summary>
    /// <remarks>
    /// KPrefabID.InstanceID is serialized with the save and its allocator
    /// cursor is saved and restored, so two peers loading one snapshot hold the
    /// same numbers -- unlike Unity's GetInstanceID(), a reference hash, or an
    /// object name. The native invalid value is -1 and an unassigned field
    /// reads 0; neither names an entity, so such a navigator has to be left out
    /// of the batch rather than ordered by something local.
    /// </remarks>
    private static void VerifyTheOrderingKeyIsNeverAPerProcessValue()
    {
        HashSet<string> identifiers = Identifiers(Scheduler());
        foreach (string forbidden in new[]
                 {
                     "GetInstanceID", "GetHashCode", "RuntimeHelpers", "ToString", "GetType",
                     "Time", "DateTime", "Stopwatch", "Guid", "Random", "Environment",
                     "frameCount",
                 })
            Require(!identifiers.Contains(forbidden),
                "the canonical probe batch reads a per-process quantity: " + forbidden);

        // navigator.name is a per-process label and is allowed in exactly one
        // place: the warning that says a navigator could not be ordered. If it
        // leaked into the selection path it would be an ordering key.
        foreach (MethodDeclarationSyntax method in
                 Scheduler().DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (method.Identifier.ValueText == "ReportUnorderable") continue;
            Require(!method.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Any(access => access.Name.Identifier.ValueText == "name"),
                method.Identifier.ValueText + " reads an object name");
        }

        // Executed through the real entry point: a navigator carrying either
        // unusable id is skipped and said out loud, while the orderable one
        // beside it is still probed.
        Type probe = CompileScheduler();
        MethodInfo excluded = probe.GetMethod("Excluded")!;
        foreach ((string what, int id) in new[]
                 {
                     ("the native invalid value", -1),
                     ("an unassigned id field", 0),
                     ("a missing KPrefabID", int.MinValue),
                 })
        {
            string report = (string)excluded.Invoke(null, [id])!;
            RequireField(report, "committed", "7",
                "a navigator with " + what + " was ordered anyway, or took the batch down with it");
            RequireField(report, "warnings", "1",
                "a navigator with " + what + " was dropped silently");
        }

        // The warning is bounded, because the condition -- if it ever happens
        // -- happens every sub-step for the same object and would otherwise be
        // the entire log.
        RequireField((string)probe.GetMethod("ExcludedRepeat")!.Invoke(null, null)!,
            "warnings", "8", "the unorderable-navigator warning is not bounded");

        // That warning names the navigator, and a name is exactly what a
        // destroyed Unity object throws from -- while the navigator this line
        // exists to describe is the likeliest one in the colony to have been
        // destroyed. The diagnostic runs inside the canonical sub-step, whose
        // exceptions are deliberately uncaught and abort the tick lease, so a
        // throw here would end the session to explain a skipped probe.
        MethodInfo unorderable = probe.GetMethod("Unorderable")!;
        string named = (string)unorderable.Invoke(null, [false])!;
        RequireField(named, "warnings", "1",
            "an unorderable navigator with a readable name was dropped silently");
        RequireField(named, "describes", "True",
            "the warning no longer says which navigator was excluded");
        RequireField(named, "fallback", "False",
            "a navigator that can be named is reported as unnameable");

        string destroyed = (string)unorderable.Invoke(null, [true])!;
        RequireField(destroyed, "threw", "False",
            "reading the name of a destroyed navigator takes the canonical sub-step"
            + " down, so the diagnostic aborts the tick lease it exists to explain");
        RequireField(destroyed, "warnings", "1",
            "a navigator that cannot be named is dropped without a word");
        RequireField(destroyed, "fallback", "True",
            "the warning for an unnameable navigator does not say the name was unreadable");
        RequireField(destroyed, "committed", "7",
            "one unnameable navigator stopped the rest of the batch from being probed");
    }

    /// <summary>
    /// The batch is driven from the canonical sub-step, and strictly before
    /// the brain pass.
    /// </summary>
    /// <remarks>
    /// A brain picks a chore out of what reachability currently says, so
    /// committing this sub-step's probes after the brains ran would hand every
    /// brain the previous sub-step's answers -- a one-sub-step lag that is
    /// itself a divergence source the moment the two peers disagree about when
    /// a cell became reachable.
    /// </remarks>
    private static void VerifyTheBatchIsDrivenBeforeTheBrainPass()
    {
        MethodDeclarationSyntax subStep = Method(
            Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs"), "CanonicalRandomSubTickPrefix");
        string[] calls = subStep.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(call => call.Expression.ToString()).ToArray();
        int batch = Array.IndexOf(calls, SchedulerName + ".RunSubStep");
        int brains = Array.IndexOf(calls, "DriveCanonicalBrains");
        Require(batch >= 0, "the canonical probe batch is not driven from the sub-step");
        Require(brains >= 0, "the brain pass disappeared from the sub-step");
        Require(batch < brains,
            "the probe batch is committed after the brains have already picked chores");
        Require(calls.Count(call => call == SchedulerName + ".RunSubStep") == 1,
            "the probe batch runs more than once per canonical sub-step");
        // Outside canonical execution the game's own scheduler is still the
        // one running, so a batch here would be a second scheduler.
        Require(subStep.Body!.Statements.First().ToString()
                .Contains("IsExecutingCanonicalTick", StringComparison.Ordinal),
            "the sub-step no longer stands down outside canonical execution");

        // The sub-step is the only driver, and the world spawn the only reset.
        // A second caller of either would be a second schedule; zero callers of
        // Reset would be a scratch pad inherited across worlds.
        Require(CallSites(SchedulerName + ".RunSubStep()") == 1,
            "the canonical probe batch has a caller other than the canonical sub-step");
        Require(CallSites(SchedulerName + ".Reset()") == 1,
            "the canonical probe batch reset has no single owner");
    }

    /// <summary>
    /// What the batch actually probes, over several sub-steps, from several
    /// starting orders.
    /// </summary>
    private static void VerifyTheBatchOrdersAndBoundsWhatItProbes()
    {
        // The budget keeps AsyncPathProber.kMaxProbersPerFrame's number while
        // changing its unit from a rendered frame to a simulation sub-step. It
        // has to be the game's constant itself and not a copy of what that
        // constant currently reads: a literal is free to drift the moment the
        // game retunes its own budget, and nothing here would notice.
        Require(Constant("BudgetPerSubStep") == "AsyncPathProber.kMaxProbersPerFrame",
            "the canonical probe budget is a hand-copied number again rather than"
            + " AsyncPathProber.kMaxProbersPerFrame itself");
        // And that constant reads four in the installed game assembly. Without
        // this line the number four lives only in this file's stub, and the
        // rotation below would be a statement about the stub rather than about
        // the batch the game will actually run.
        Require(NativeProberBudget() == 4,
            "AsyncPathProber.kMaxProbersPerFrame is no longer four, so the stub and the"
            + " expected rotation below describe a budget the game does not have");
        Require(Constant("InFlight") == "-1",
            "the in-flight marker is no longer the game's own kNavigatorInFlightValue");

        Type probe = CompileScheduler();
        MethodInfo trace = probe.GetMethod("Trace")!;

        // Six navigators, all starting at the game's novel-prober penalty of
        // 10000, budget four. Sub-step 1 takes the four lowest ids and resets
        // them to zero; sub-step 2 must take the two that were passed over,
        // now the stalest, before returning to the lowest ids; sub-step 3 takes
        // the two the second pass left behind. That is a rotation, and it is
        // fully determined by the two ordering integers.
        const string expected = "1,2,3,4|5,6,1,2|3,4,1,2";
        foreach (int[] insertion in new[]
                 {
                     new[] { 1, 2, 3, 4, 5, 6 },
                     new[] { 6, 5, 4, 3, 2, 1 },
                     new[] { 4, 1, 6, 2, 5, 3 },
                 })
        {
            string observed = (string)trace.Invoke(null, [insertion, 3])!;
            Require(observed == expected,
                "the batch depends on registration order: inserting ["
                + string.Join(",", insertion) + "] probes " + observed
                + " instead of " + expected);
        }

        // Exactly one serial per canonical sub-step -- the game advances it per
        // rendered frame, which is what made it a framerate reading -- and zero
        // is PathProber.InvalidSerialNo, so a wrap skips it.
        Require((string)probe.GetMethod("Serials")!.Invoke(null, [0, 3])! == "1,2,3",
            "the probe serial does not advance exactly once per canonical sub-step");
        Require((string)probe.GetMethod("Serials")!.Invoke(null, [65534, 3])! == "65535,1,2",
            "a wrapped probe serial does not skip the invalid value");

        // An order the batch has in flight is neither aged nor re-issued;
        // ageing it would corrupt its place in the next sort.
        string inFlight = (string)probe.GetMethod("InFlight")!.Invoke(null, null)!;
        RequireField(inFlight, "committed", "1", "an in-flight navigator was probed again");
        RequireField(inFlight, "inflight", "-1", "an in-flight navigator was aged");

        // Whatever the render path or a previous session left behind is
        // finished and released before the batch starts, so the two peers begin
        // from the same empty queues. Clearing alone would strand the ability
        // clones those orders own, permanently draining the minion pool.
        string drain = (string)probe.GetMethod("Drain")!.Invoke(null, null)!;
        RequireField(drain, "finished", "0", "foreign finished work survived the batch");
        RequireField(drain, "queued", "0", "a foreign queued order survived the batch");
        RequireField(drain, "strandedRecycled", "1",
            "a stranded result's ability clone was not returned exactly once");
        RequireField(drain, "orphanRecycled", "1",
            "a queued order's ability clone was not returned exactly once");
    }

    /// <summary>
    /// The pool release contract, which is the fragile part.
    /// </summary>
    /// <remarks>
    /// Navigator.TakeResult adopts result.pathGrid and swaps
    /// result.reachableCells for the navigator's previous occupancy list, so
    /// the grid to release is the one TakeResult hands back and the list to
    /// release is the swapped-in one. Releasing before the swap would put the
    /// navigator's live occupancy list into the pool, to be handed to the next
    /// probe and cleared underneath it. The grid pool is built with
    /// collectionCheck: false and no release action, so a double release is
    /// accepted silently and produces two pool entries aliasing one grid;
    /// there is no second chance to notice that.
    /// </remarks>
    private static void VerifyThePoolReleaseContract()
    {
        MethodDeclarationSyntax probeMethod = Method(Scheduler(), "Probe");
        InvocationExpressionSyntax take = probeMethod.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Single(call => call.Expression.ToString().EndsWith(".TakeResult",
                StringComparison.Ordinal));
        InvocationExpressionSyntax[] releases = probeMethod.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(call => call.Expression.ToString() == "ReleaseResult").ToArray();
        Require(releases.Length == 2,
            "the probe path does not have exactly one release for the success path"
            + " and one for the exception path");
        Require(!probeMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => call.Expression.ToString().Contains("pool.Release",
                    StringComparison.OrdinalIgnoreCase)),
            "the probe path releases to a pool outside the single release helper");

        // Source order, for the claim execution cannot make on its own: the
        // swap happens first, and only then does anything go back to a pool.
        InvocationExpressionSyntax success = releases.Single(
            call => call.SpanStart > take.SpanStart);
        InvocationExpressionSyntax failure = releases.Single(
            call => call.SpanStart < take.SpanStart);
        Require(success.ArgumentList.Arguments[2].ToString() == "replaced",
            "the success path releases a grid other than the one TakeResult handed back");
        Require(failure.ArgumentList.Arguments[2].ToString() == "result.pathGrid",
            "the exception path releases a grid other than the one it acquired");
        CatchClauseSyntax caught = failure.Ancestors().OfType<CatchClauseSyntax>().Single();
        Require(caught.Block.Statements.Last() is ThrowStatementSyntax { Expression: null },
            "the exception path does not rethrow, so both release paths can run for one order");

        // One release per acquisition, counted in the source on both sides.
        MethodDeclarationSyntax release = Method(Scheduler(), "ReleaseResult");
        Require(Occurrences(probeMethod, "indexListPool.Get") == 3
                && Occurrences(release, "indexListPool.Release") == 3,
            "the three pooled index lists are not acquired and released one for one");

        Type probe = CompileScheduler();
        MethodInfo scenario = probe.GetMethod("Release")!;
        string success0 = (string)scenario.Invoke(null, ["success"])!;
        RequireField(success0, "threw", "False", "an ordinary probe threw");
        RequireField(success0, "gridGets", "1", "an ordinary probe did not take exactly one grid");
        RequireField(success0, "gridReleases", "1",
            "an ordinary probe did not return exactly one grid");
        RequireField(success0, "gridDistinct", "1",
            "an ordinary probe released one grid twice, which the pool accepts silently");
        RequireField(success0, "releasedPreviousGrid", "True",
            "the grid returned to the pool is not the one TakeResult handed back");
        RequireField(success0, "navigatorHoldsFreshGrid", "True",
            "the navigator did not keep the grid this probe computed");
        RequireField(success0, "listGets", "3", "an ordinary probe did not take three index lists");
        RequireField(success0, "listReleases", "3",
            "an ordinary probe did not return three index lists");
        RequireField(success0, "listDistinct", "3",
            "an ordinary probe released one index list twice");
        // The two that matter: after the swap the pool gets the list the
        // navigator vacated, and never the one it is now living on.
        RequireField(success0, "releasedPreviousList", "True",
            "the navigator's vacated occupancy list was not returned to the pool");
        RequireField(success0, "releasedLiveList", "False",
            "the navigator's live occupancy list was handed to the pool");
        RequireField(success0, "recycles", "1",
            "the ability clone was not recycled exactly once on the success path");
        RequireField(success0, "staleness", "0", "a probed navigator was left marked in flight");

        // Both sides of the point where WorkOrder.Execute transfers its ability
        // clone into the result. Before it, the order still owns the clone;
        // after it, the result does. Exactly one recycle either way, and
        // exactly one release of everything acquired.
        foreach (string mode in new[] { "throw-early", "throw-late" })
        {
            string report = (string)scenario.Invoke(null, [mode])!;
            RequireField(report, "threw", "True",
                mode + ": the probe swallowed a native pathfinding failure");
            RequireField(report, "gridReleases", "1",
                mode + ": the acquired grid was leaked or released twice");
            RequireField(report, "gridDistinct", "1",
                mode + ": the acquired grid was released twice, which the pool accepts silently");
            RequireField(report, "listReleases", "3",
                mode + ": the three index lists were not all returned");
            RequireField(report, "listDistinct", "3",
                mode + ": an index list was released twice");
            RequireField(report, "releasedLiveList", "False",
                mode + ": the navigator's live occupancy list was handed to the pool");
            RequireField(report, "navigatorHoldsFreshGrid", "False",
                mode + ": a failed probe was committed to the navigator anyway");
            RequireField(report, "recycles", "1",
                mode + ": the ability clone was leaked or recycled twice");
            RequireField(report, "staleness", "0",
                mode + ": the navigator was left marked in flight and will never be probed again");
        }

        // A navigator standing on an invalid cell costs one ability clone and
        // nothing else: no grid, no lists, nothing to release.
        string invalid = (string)scenario.Invoke(null, ["invalid-cell"])!;
        RequireField(invalid, "gridGets", "0",
            "an unissuable order still took a grid out of the pool");
        RequireField(invalid, "listGets", "0",
            "an unissuable order still took index lists out of the pool");
        RequireField(invalid, "recycles", "1",
            "an unissuable order leaked or double-recycled its ability clone");
        RequireField(invalid, "executed", "0", "an unissuable order was executed anyway");

        // The pool is keyed on navigation classification, and a result drained
        // from the async path can carry a grid for a classification this pool
        // was never asked for -- its navigator having unregistered while the
        // work was in flight. Indexing that dictionary would throw at the top
        // of every sub-step, which is a dead session in exchange for one grid;
        // the miss has to release the grid to the collector instead, while
        // still returning everything the pools did lend.
        string foreign = (string)probe.GetMethod("DrainUnknownClassification")!
            .Invoke(null, null)!;
        RequireField(foreign, "threw", "False",
            "a drained grid of an unknown classification takes down the whole sub-step");
        RequireField(foreign, "finished", "0",
            "the foreign result survived the drain");
        RequireField(foreign, "committed", "1",
            "the drain committed a result to a navigator that is no longer registered,"
            + " or the batch stopped probing after the miss");
        RequireField(foreign, "drainedLists", "3",
            "a drained result of an unknown classification kept index lists the pool lent it");
        RequireField(foreign, "strandedRecycled", "1",
            "a drained result of an unknown classification leaked its ability clone");
        RequireField(foreign, "releasedIntoWrongPool", "False",
            "a grid was released into some other classification's pool, where the next"
            + " navigator of that classification would be handed a grid sized for another");
        RequireField(foreign, "pools", "1",
            "the release invented a pool for a classification the game never asked for");
    }

    /// <summary>
    /// The pooled potential list and scratch pad are sized from the world that
    /// produced them, so a new world must not inherit them.
    /// </summary>
    private static void VerifyTheWorldSpawnBoundaryForgetsTheScratchState()
    {
        MethodDeclarationSyntax spawn = Method(
            Read("NativeWorldLifecycleAdapter.cs"), "GameOnSpawnPostfix");
        Require(spawn.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => call.Expression.ToString()
                    .EndsWith(SchedulerName + ".Reset", StringComparison.Ordinal)),
            "the canonical probe batch is not reset at the world-spawn boundary");

        // Reset has to actually forget, not merely exist: the scratch pad is
        // sized from Pathfinding.Instance.MaxLinksPerCell() and a second world
        // can have a different answer.
        string scratch = (string)CompileScheduler().GetMethod("Scratch")!.Invoke(null, null)!;
        RequireField(scratch, "first", "1", "the scratch pad is rebuilt on the first sub-step");
        RequireField(scratch, "second", "1", "the scratch pad is rebuilt every sub-step");
        RequireField(scratch, "afterReset", "2",
            "a new world inherits the scratch pad sized for the previous one");
    }

    private static Type CompileComparator()
    {
        SyntaxNode scheduler = Scheduler();
        StructDeclarationSyntax candidate = scheduler.DescendantNodes()
            .OfType<StructDeclarationSyntax>()
            .Single(declaration => declaration.Identifier.ValueText == "Candidate");
        string source = "using System;using System.Collections.Generic;"
            + "public sealed class Navigator { }"
            + "public static class Probe {" + candidate + Method(scheduler, "Compare")
            + "private static Candidate Make(int staleness, int instanceId)"
            + " => new Candidate(new Navigator(), staleness, instanceId);"
            + "public static int Sign(int ls, int li, int rs, int ri)"
            + " => Math.Sign(Compare(Make(ls, li), Make(rs, ri)));"
            + "public static int[] Sort(int[] staleness, int[] ids) {"
            + " List<Candidate> list = new List<Candidate>();"
            + " for (int i = 0; i < ids.Length; i++) list.Add(Make(staleness[i], ids[i]));"
            + " list.Sort(Compare);"
            + " int[] sorted = new int[ids.Length];"
            + " for (int i = 0; i < ids.Length; i++) sorted[i] = list[i].InstanceId;"
            + " return sorted; } }";
        return Emit("CanonicalPathProbeComparator", source, "Probe");
    }

    private static MethodInfo CompileRefusal()
    {
        MethodDeclarationSyntax prefix = Method(
            Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs"), PrefixName);
        string source =
            "public static class CanonicalSessionWindow { public static bool IsOpen; }"
            + "public class Probe {" + prefix
            + "public static bool Evaluate(bool inSession){"
            + "CanonicalSessionWindow.IsOpen = inSession;"
            + "return " + PrefixName + "();}}";
        return Emit("CanonicalPathProbeRefusal", source, "Probe").GetMethod("Evaluate")!;
    }

    private static Type CompileScheduler()
        => Emit("CanonicalPathProbeScheduler", Stubs + "\n" + Scheduler() + "\n" + Harness,
            "Probe");

    /// <summary>
    /// Stands in for the game types the batch touches, faithfully where the
    /// contract under test depends on it.
    /// </summary>
    /// <remarks>
    /// Navigator.TakeResult and WorkOrder.Execute are transcribed from the game
    /// assembly, because the release contract is a claim about exactly what
    /// those two do to a WorkResult -- adopt the grid, swap the occupancy list,
    /// and move the ability clone out of the order and into the result. Both
    /// pools accept a double release silently, as the game's do.
    /// </remarks>
    private const string Stubs = """
        using System;
        using System.Collections.Generic;

        namespace UnityEngine.Pool
        {
            // The game's grid pool, reduced to what the batch calls. The real
            // one is built with collectionCheck: false and no release action,
            // so a double release is accepted silently and produces two
            // entries aliasing one grid; this one is just as quiet about it,
            // and the counts below are how that gets noticed instead.
            public sealed class ObjectPool<T> where T : class, new()
            {
                public int Gets;
                public readonly List<T> Released = new List<T>();
                public T Get() { Gets++; return new T(); }
                public void Release(T item) { Released.Add(item); }
            }
        }

        public sealed class PathFinderAbilities
        {
            public int Recycles;
            public void RecycleClone() { Recycles++; Probe.Recycles++; }
        }

        public sealed class PathGrid
        {
            public ulong AllocatedClassification;
        }

        public sealed class ListPool
        {
            public int Gets;
            public readonly List<List<int>> Released = new List<List<int>>();
            public List<int> Get() { Gets++; return new List<int>(); }
            public void Release(List<int> list) { Released.Add(list); }
        }

        public static class Grid
        {
            public static bool IsValidCell(int cell) { return cell >= 0; }
        }

        public static class PathFinder
        {
            public sealed class PotentialList { }

            public sealed class PotentialScratchPad
            {
                public static int Constructions;
                public PotentialScratchPad(int maxLinksPerCell) { Constructions++; }
            }
        }

        public sealed class Pathfinding
        {
            public static Pathfinding Instance = new Pathfinding();
            public int MaxLinksPerCell() { return 8; }
        }

        public sealed class KPrefabID
        {
            public const int InvalidInstanceID = -1;
            public int InstanceID;
        }

        public sealed class Navigator
        {
            public string label = "navigator";
            public bool nameThrows;

            // Reading .name off a destroyed Unity object throws. The stub does
            // that rather than pretending the object always answers, because
            // the only line in the batch that reads a name is the one
            // describing a navigator that has gone wrong.
            public string name
            {
                get
                {
                    if (nameThrows)
                        throw new NullReferenceException("the navigator was destroyed");
                    return label;
                }
            }

            public KPrefabID prefab;
            public PathGrid PathGrid = new PathGrid();
            public List<int> occupiedCells = new List<int>();
            public bool reportOccupation = true;
            public int cell;
            public PathFinderAbilities abilities = new PathFinderAbilities();

            public bool TryGetComponent(out KPrefabID component)
            {
                component = prefab;
                return component != null;
            }

            public PathGrid TakeResult(ref AsyncPathProber.WorkResult result)
            {
                PathGrid previous = PathGrid;
                PathGrid = result.pathGrid;
                if (reportOccupation)
                {
                    List<int> vacated = occupiedCells;
                    occupiedCells = result.reachableCells;
                    result.reachableCells = vacated;
                }
                Probe.Committed.Add(prefab == null ? 0 : prefab.InstanceID);
                return previous;
            }
        }

        public static class AsyncPathProber
        {
            // The game's own per-frame probe budget, which the scheduler adopts
            // as its per-sub-step budget. Four here is not this file's opinion:
            // VerifyTheBatchOrdersAndBoundsWhatItProbes reads the same constant
            // out of the installed Assembly-CSharp.dll and requires it to agree.
            public const int kMaxProbersPerFrame = 4;

            public struct WorkResult
            {
                public Navigator navigator;
                public PathGrid pathGrid;
                public List<int> reachableCells;
                public List<int> newlyReachableCells;
                public List<int> noLongerReachableCells;
                public PathFinderAbilities abilitiesInstance;
            }

            public struct WorkOrder
            {
                public Navigator navigator;
                public ulong gridClassification;
                public PathFinderAbilities abilities;
                public int originCell;
                public int mode;

                public void Execute(PathFinder.PotentialList potentials,
                    PathFinder.PotentialScratchPad scratch, ref WorkResult result)
                {
                    Probe.Executed++;
                    if (mode == 1)
                        throw new InvalidOperationException(
                            "native pathfinding failed before the clone transferred");
                    result.abilitiesInstance = abilities;
                    abilities = null;
                    result.reachableCells.Add(originCell);
                    if (mode == 2)
                        throw new InvalidOperationException(
                            "native pathfinding failed after the clone transferred");
                }
            }

            public sealed class Manager
            {
                public Dictionary<Navigator, int> navigators = new Dictionary<Navigator, int>();
                public Dictionary<ulong, UnityEngine.Pool.ObjectPool<PathGrid>> gridPool =
                    new Dictionary<ulong, UnityEngine.Pool.ObjectPool<PathGrid>>();
                public ListPool indexListPool = new ListPool();
                public List<WorkOrder> workQueue = new List<WorkOrder>();
                public List<WorkResult> finishedWork = new List<WorkResult>();
                public ushort activeSerialNo;
                public int mode;

                public WorkOrder makeWorkOrder(Navigator nav)
                {
                    Probe.Attempted.Add(nav.prefab == null ? 0 : nav.prefab.InstanceID);
                    WorkOrder order = new WorkOrder();
                    order.navigator = nav;
                    order.gridClassification = nav.PathGrid.AllocatedClassification;
                    order.abilities = nav.abilities;
                    order.originCell = nav.cell;
                    order.mode = mode;
                    return order;
                }
            }

            public static Manager Instance;
        }

        public static class ProductionLog
        {
            public static int Warnings;
            public static string Last = "";
            public static void LogWarning(string message) { Warnings++; Last = message; }
        }
        """;

    /// <summary>
    /// Drives the extracted scheduler and reports what it did as key=value
    /// pairs, so the assertions stay on this side of the assembly boundary.
    /// </summary>
    private const string Harness = """
        public static class Probe
        {
            public static readonly List<int> Attempted = new List<int>();
            public static readonly List<int> Committed = new List<int>();
            public static int Executed;
            public static int Recycles;

            private static AsyncPathProber.Manager Arrange(int[] ids, int mode)
            {
                Attempted.Clear();
                Committed.Clear();
                Executed = 0;
                Recycles = 0;
                ProductionLog.Warnings = 0;
                ProductionLog.Last = "";
                CanonicalPathProbeScheduler.Reset();
                AsyncPathProber.Manager manager = new AsyncPathProber.Manager();
                manager.mode = mode;
                manager.gridPool[0UL] = new UnityEngine.Pool.ObjectPool<PathGrid>();
                foreach (int id in ids)
                {
                    Navigator navigator = new Navigator();
                    navigator.prefab = new KPrefabID();
                    navigator.prefab.InstanceID = id;
                    // 10000 is the game's own kNovelProberPenalty, which every
                    // navigator is registered with.
                    manager.navigators[navigator] = 10000;
                }
                AsyncPathProber.Instance = manager;
                return manager;
            }

            private static int Distinct<T>(List<T> items) where T : class
            {
                List<T> seen = new List<T>();
                foreach (T item in items)
                    if (!seen.Contains(item)) seen.Add(item);
                return seen.Count;
            }

            public static string Trace(int[] ids, int subSteps)
            {
                Arrange(ids, 0);
                List<string> steps = new List<string>();
                for (int step = 0; step < subSteps; step++)
                {
                    Committed.Clear();
                    CanonicalPathProbeScheduler.RunSubStep();
                    steps.Add(string.Join(",", Committed));
                }
                return string.Join("|", steps);
            }

            public static string Serials(int start, int runs)
            {
                AsyncPathProber.Manager manager = Arrange(new int[] { 1 }, 0);
                manager.activeSerialNo = (ushort)start;
                List<string> values = new List<string>();
                for (int run = 0; run < runs; run++)
                {
                    CanonicalPathProbeScheduler.RunSubStep();
                    values.Add(manager.activeSerialNo.ToString());
                }
                return string.Join(",", values);
            }

            public static string InFlight()
            {
                AsyncPathProber.Manager manager = Arrange(new int[] { 1, 2 }, 0);
                Navigator marked = null;
                foreach (KeyValuePair<Navigator, int> entry in manager.navigators)
                    if (entry.Key.prefab.InstanceID == 2) marked = entry.Key;
                manager.navigators[marked] = -1;
                CanonicalPathProbeScheduler.RunSubStep();
                return "committed=" + string.Join(",", Committed)
                    + ";inflight=" + manager.navigators[marked];
            }

            public static string Excluded(int instanceId)
            {
                AsyncPathProber.Manager manager = Arrange(new int[] { 7 }, 0);
                Navigator odd = new Navigator();
                if (instanceId != int.MinValue)
                {
                    odd.prefab = new KPrefabID();
                    odd.prefab.InstanceID = instanceId;
                }
                manager.navigators[odd] = 10000;
                CanonicalPathProbeScheduler.RunSubStep();
                return "committed=" + string.Join(",", Committed)
                    + ";warnings=" + ProductionLog.Warnings;
            }

            // The same exclusion, told with a name the navigator either can or
            // cannot answer for.
            public static string Unorderable(bool unreadableName)
            {
                AsyncPathProber.Manager manager = Arrange(new int[] { 7 }, 0);
                Navigator odd = new Navigator();
                odd.label = "stuck-navigator";
                odd.nameThrows = unreadableName;
                manager.navigators[odd] = 10000;
                bool threw = false;
                try
                {
                    CanonicalPathProbeScheduler.RunSubStep();
                }
                catch (Exception)
                {
                    threw = true;
                }
                return "threw=" + threw
                    + ";committed=" + string.Join(",", Committed)
                    + ";warnings=" + ProductionLog.Warnings
                    + ";describes=" + ProductionLog.Last.Contains("stuck-navigator")
                    + ";fallback=" + ProductionLog.Last.Contains("(unreadable)");
            }

            public static string ExcludedRepeat()
            {
                AsyncPathProber.Manager manager = Arrange(new int[] { 7 }, 0);
                manager.navigators[new Navigator()] = 10000;
                for (int step = 0; step < 20; step++)
                    CanonicalPathProbeScheduler.RunSubStep();
                return "warnings=" + ProductionLog.Warnings;
            }

            public static string Release(string scenario)
            {
                int mode = scenario == "throw-early" ? 1 : scenario == "throw-late" ? 2 : 0;
                AsyncPathProber.Manager manager = Arrange(new int[] { 1 }, mode);
                Navigator navigator = null;
                foreach (KeyValuePair<Navigator, int> entry in manager.navigators)
                    navigator = entry.Key;
                if (scenario == "invalid-cell") navigator.cell = -1;
                PathGrid previousGrid = navigator.PathGrid;
                List<int> previousList = navigator.occupiedCells;
                bool threw = false;
                try
                {
                    CanonicalPathProbeScheduler.RunSubStep();
                }
                catch (InvalidOperationException)
                {
                    threw = true;
                }
                UnityEngine.Pool.ObjectPool<PathGrid> grids = manager.gridPool[0UL];
                ListPool lists = manager.indexListPool;
                return "threw=" + threw
                    + ";executed=" + Executed
                    + ";gridGets=" + grids.Gets
                    + ";gridReleases=" + grids.Released.Count
                    + ";gridDistinct=" + Distinct(grids.Released)
                    + ";releasedPreviousGrid=" + grids.Released.Contains(previousGrid)
                    + ";navigatorHoldsFreshGrid=" + (navigator.PathGrid != previousGrid)
                    + ";listGets=" + lists.Gets
                    + ";listReleases=" + lists.Released.Count
                    + ";listDistinct=" + Distinct(lists.Released)
                    + ";releasedPreviousList=" + lists.Released.Contains(previousList)
                    + ";releasedLiveList=" + lists.Released.Contains(navigator.occupiedCells)
                    + ";recycles=" + navigator.abilities.Recycles
                    + ";staleness=" + manager.navigators[navigator];
            }

            public static string Drain()
            {
                AsyncPathProber.Manager manager = Arrange(new int[] { 1 }, 0);
                Navigator navigator = null;
                foreach (KeyValuePair<Navigator, int> entry in manager.navigators)
                    navigator = entry.Key;

                // One result a worker thread finished after the session took
                // over, and one order that was queued and never ran.
                PathFinderAbilities stranded = new PathFinderAbilities();
                AsyncPathProber.WorkResult finished = new AsyncPathProber.WorkResult();
                finished.navigator = navigator;
                finished.pathGrid = new PathGrid();
                finished.reachableCells = new List<int>();
                finished.newlyReachableCells = new List<int>();
                finished.noLongerReachableCells = new List<int>();
                finished.abilitiesInstance = stranded;
                manager.finishedWork.Add(finished);

                PathFinderAbilities orphaned = new PathFinderAbilities();
                AsyncPathProber.WorkOrder queued = new AsyncPathProber.WorkOrder();
                queued.abilities = orphaned;
                manager.workQueue.Add(queued);

                CanonicalPathProbeScheduler.RunSubStep();
                return "finished=" + manager.finishedWork.Count
                    + ";queued=" + manager.workQueue.Count
                    + ";strandedRecycled=" + stranded.Recycles
                    + ";orphanRecycled=" + orphaned.Recycles;
            }

            // A result a worker thread finished for a navigator that has since
            // unregistered: nothing takes it, so the grid released is the
            // foreign one, carrying a classification this pool never held.
            public static string DrainUnknownClassification()
            {
                AsyncPathProber.Manager manager = Arrange(new int[] { 1 }, 0);

                PathFinderAbilities stranded = new PathFinderAbilities();
                PathGrid unknown = new PathGrid();
                unknown.AllocatedClassification = 977UL;
                List<int> reachable = new List<int>();
                List<int> newly = new List<int>();
                List<int> noLonger = new List<int>();
                AsyncPathProber.WorkResult finished = new AsyncPathProber.WorkResult();
                finished.navigator = new Navigator();
                finished.pathGrid = unknown;
                finished.reachableCells = reachable;
                finished.newlyReachableCells = newly;
                finished.noLongerReachableCells = noLonger;
                finished.abilitiesInstance = stranded;
                manager.finishedWork.Add(finished);

                bool threw = false;
                try
                {
                    CanonicalPathProbeScheduler.RunSubStep();
                }
                catch (Exception)
                {
                    threw = true;
                }

                List<List<int>> released = manager.indexListPool.Released;
                int drainedLists = 0;
                if (released.Contains(reachable)) drainedLists++;
                if (released.Contains(newly)) drainedLists++;
                if (released.Contains(noLonger)) drainedLists++;
                return "threw=" + threw
                    + ";finished=" + manager.finishedWork.Count
                    + ";committed=" + string.Join(",", Committed)
                    + ";drainedLists=" + drainedLists
                    + ";strandedRecycled=" + stranded.Recycles
                    + ";releasedIntoWrongPool="
                    + manager.gridPool[0UL].Released.Contains(unknown)
                    + ";pools=" + manager.gridPool.Count;
            }

            public static string Scratch()
            {
                PathFinder.PotentialScratchPad.Constructions = 0;
                Arrange(new int[] { 1 }, 0);
                CanonicalPathProbeScheduler.RunSubStep();
                int first = PathFinder.PotentialScratchPad.Constructions;
                CanonicalPathProbeScheduler.RunSubStep();
                int second = PathFinder.PotentialScratchPad.Constructions;
                CanonicalPathProbeScheduler.Reset();
                CanonicalPathProbeScheduler.RunSubStep();
                return "first=" + first + ";second=" + second
                    + ";afterReset=" + PathFinder.PotentialScratchPad.Constructions;
            }
        }
        """;

    private static Type Emit(string label, string source, string entry)
    {
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create(label + "_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success,
            label + " extraction failed: " + string.Join("; ", result.Diagnostics
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
        return Assembly.Load(bytes.ToArray()).GetType(entry)!;
    }

    private static IEnumerable<int[]> Permutations(int[] items)
    {
        if (items.Length <= 1)
        {
            yield return items;
            yield break;
        }
        for (int index = 0; index < items.Length; index++)
        {
            int head = items[index];
            int[] rest = items.Where((_, slot) => slot != index).ToArray();
            foreach (int[] tail in Permutations(rest))
                yield return tail.Prepend(head).ToArray();
        }
    }

    /// <summary>
    /// How many places in the production project make this call.
    /// </summary>
    /// <remarks>
    /// A driver with two callers runs twice per sub-step; a reset with none is
    /// an orphan that never happens. Both have been real here before.
    /// </remarks>
    private static int CallSites(string call)
        => Directory.EnumerateFiles(
                Path.Combine(Directory.GetCurrentDirectory(), "ONI_Together"),
                "*.cs", SearchOption.AllDirectories)
            .Sum(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot()
                .DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(invocation => invocation.ToString()
                    .EndsWith(call, StringComparison.Ordinal)));

    /// <summary>
    /// AsyncPathProber.kMaxProbersPerFrame, read out of the installed game
    /// assembly rather than believed.
    /// </summary>
    /// <remarks>
    /// Read, not executed: Cecil opens the file as metadata, so this neither
    /// loads a Unity assembly into the test process nor needs the game to run.
    /// </remarks>
    private static int NativeProberBudget()
    {
        string path = Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll");
        Require(File.Exists(path),
            "the installed game assembly is not at " + path
            + "; point ONI_GAME_LIBS at the game's Managed folder");
        using Mono.Cecil.AssemblyDefinition game = Mono.Cecil.AssemblyDefinition.ReadAssembly(path);
        Mono.Cecil.TypeDefinition? prober = game.MainModule.GetType("AsyncPathProber");
        Require(prober is not null, "AsyncPathProber is gone from the game assembly");
        Mono.Cecil.FieldDefinition budget = prober.Fields
            .Single(field => field.Name == "kMaxProbersPerFrame");
        Require(budget.HasConstant,
            "AsyncPathProber.kMaxProbersPerFrame is no longer a compile-time constant,"
            + " so the production const that reads it could not have compiled");
        return (int)budget.Constant;
    }

    private static int Occurrences(SyntaxNode scope, string expression)
        => scope.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Count(call => call.Expression.ToString()
                .EndsWith(expression, StringComparison.Ordinal));

    private static string Constant(string name)
        => Scheduler().DescendantNodes().OfType<FieldDeclarationSyntax>()
            .SelectMany(field => field.Declaration.Variables)
            .Single(variable => variable.Identifier.ValueText == name)
            .Initializer!.Value.ToString();

    /// <summary>
    /// Every identifier the code uses, with comments left out -- the remarks
    /// name the per-process quantities on purpose.
    /// </summary>
    private static HashSet<string> Identifiers(SyntaxNode scope)
        => scope.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Select(name => name.Identifier.ValueText).ToHashSet();

    private static MethodDeclarationSyntax Method(SyntaxNode scope, string name)
        => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name);

    private static ClassDeclarationSyntax Scheduler()
        => Read(SchedulerFile).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(declaration => declaration.Identifier.ValueText == SchedulerName);

    private static SyntaxNode Read(string relative)
        => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native", relative))).GetRoot();

    private static void RequireField(
        string report, string key, string expected, string message)
    {
        string? observed = report.Split(';')
            .Select(pair => pair.Split('=', 2))
            .Where(pair => pair.Length == 2 && pair[0] == key)
            .Select(pair => pair[1])
            .FirstOrDefault();
        Require(observed == expected,
            message + " (" + key + " was " + (observed ?? "absent")
            + ", expected " + expected + "; full report: " + report + ")");
    }

    private static void Require(
        [System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition,
        string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
