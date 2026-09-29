using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.HeadlessTests;

internal static class StateHashObservationContractTests
{
    private const string ObserverId = "native.cursor-frame.v7";

    internal static int RunCli()
    {
        try
        {
            ObserverDifferencesDoNotChangeTheDeterminismVerdict();
            NativeCursorFrameIsComposedAsAnObservation();
            RetainedSealsCannotSpanTwoCanonicalGenerations();
            TheSealQuerySurfaceStatesItsGeneration();
            Console.WriteLine("PASS state hash observation contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL state hash observation contract: " + error);
            return 1;
        }
    }

    private static void ObserverDifferencesDoNotChangeTheDeterminismVerdict()
    {
        StateHashCollector left = Collector(Observer(0x21));
        StateHashCollector right = Collector(Observer(0x84));

        StateHashSeal leftSeal = left.Collect(
            Generation(1), tick: 17, lastExecutedSequence: 29,
            StateHashSealPhase.PostExecution);
        StateHashSeal rightSeal = right.Collect(
            Generation(1), tick: 17, lastExecutedSequence: 29,
            StateHashSealPhase.PostExecution);

        Require(leftSeal.CombinedDigest.Equals(rightSeal.CombinedDigest),
            "observer state changed CombinedDigest");
        RequireDeterministicEntries(leftSeal);
        RequireDeterministicEntries(rightSeal);

        StateHashEntry leftObservation = SingleObservation(leftSeal);
        StateHashEntry rightObservation = SingleObservation(rightSeal);
        RequireEqual(ObserverId, leftObservation.ContributorId,
            "left observation id");
        RequireEqual(ObserverId, rightObservation.ContributorId,
            "right observation id");
        Require(!leftObservation.Digest.Equals(rightObservation.Digest),
            "different observer state did not retain different digests");
    }

    private static StateHashCollector Collector(
        IReadOnlyStateHashContributor observer)
    {
        IReadOnlyStateHashContributor[] deterministic =
        {
            new FixedContributor("deterministic.world", 0x3a),
        };
        IReadOnlyStateHashContributor[] observations = { observer };
        ConstructorInfo? split = typeof(StateHashCollector).GetConstructor(
            new[]
            {
                typeof(IEnumerable<IReadOnlyStateHashContributor>),
                typeof(IEnumerable<IReadOnlyStateHashContributor>),
            });
        if (split != null)
        {
            return SilenceDebugLog((StateHashCollector)split.Invoke(
                new object[] { deterministic, observations }));
        }

        // The historical public API had no observation input. Feeding the same
        // state through that API reproduces the old verdict-changing behavior.
        return SilenceDebugLog(
            new StateHashCollector(deterministic.Concat(observations)));
    }

    private static StateHashCollector SilenceDebugLog(StateHashCollector collector)
    {
        FieldInfo described = typeof(StateHashCollector).GetField(
                "_described", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw Failure("StateHashCollector debug counter is missing");
        described.SetValue(collector, int.MaxValue);
        return collector;
    }

    private static void RequireDeterministicEntries(StateHashSeal seal)
    {
        RequireEqual(1, seal.Entries.Count, "deterministic entry count");
        RequireEqual("deterministic.world", seal.Entries[0].ContributorId,
            "deterministic entry id");
        Require(!seal.Entries.Any(entry => entry.ContributorId == ObserverId),
            "observer leaked into deterministic Entries");
    }

    private static StateHashEntry SingleObservation(StateHashSeal seal)
    {
        PropertyInfo property = typeof(StateHashSeal).GetProperty("Observations")
            ?? throw Failure("StateHashSeal.Observations is missing");
        var observations = property.GetValue(seal) as IReadOnlyList<StateHashEntry>
            ?? throw Failure("StateHashSeal.Observations returned no entries");
        RequireEqual(1, observations.Count, "observation count");
        return observations[0];
    }

    /// <summary>
    /// A seal from one canonical generation can never be compared against a
    /// seal from another, because the two are never retained together.
    /// </summary>
    /// <remarks>
    /// Tick numbering restarts at 1 in every generation. During acceptance an
    /// in-process rehost left generation 1's seals in the ring while
    /// generation 2 refilled the same tick keys with legitimately different
    /// digests; the boundary was detectable only as a tick number that went
    /// down at array index 535, and the comparison that did not look for it
    /// reported a desync that had not happened. Two properties close it: every
    /// seal states its generation, and the retained set only ever holds one.
    /// </remarks>
    private static void RetainedSealsCannotSpanTwoCanonicalGenerations()
    {
        // Generations no other check in this process uses, so the first seal
        // below is itself a generation change and the ring starts from it.
        CanonicalEpochGeneration before = Generation(7);
        CanonicalEpochGeneration after = Generation(8);

        StateHashCollector first = Collector(Observer(0x11));
        first.Collect(before, tick: 5, lastExecutedSequence: 1,
            StateHashSealPhase.PostExecution);
        first.Collect(before, tick: 6, lastExecutedSequence: 2,
            StateHashSealPhase.PostExecution);
        Require(StateHashCollector.RecentSealGeneration == before,
            "the retained generation did not follow the first seal");
        RequireEqual(2, StateHashCollector.CaptureRecentSeals().Count,
            "a generation change did not restart the retained set");

        // The rehost. Same tick numbers, different session.
        StateHashCollector second = Collector(Observer(0x22));
        second.Collect(after, tick: 5, lastExecutedSequence: 1,
            StateHashSealPhase.PostExecution);

        IReadOnlyList<StateHashSeal> retained =
            StateHashCollector.CaptureRecentSeals();
        RequireEqual(1, retained.Count,
            "a new generation did not evict the previous generation's seals");
        Require(StateHashCollector.RecentSealGeneration == after,
            "the retained generation did not follow the rehost");
        foreach (StateHashSeal seal in retained)
            Require(seal.CanonicalGeneration == after,
                "a seal from a retired generation survived the rehost");
        // Re-pinned to the key a seal actually has. Tick alone was never it:
        // a generation's first tick is sealed twice, before it runs and after,
        // and live captures from generations 2 and 5 carried both under tick 1
        // / sequence 1 with different combined digests. The key is the tick and
        // the phase together, and that is what has to be unique.
        Require(retained
                .Select(seal => seal.Tick + "/" + seal.Phase)
                .Distinct(StringComparer.Ordinal).Count() == retained.Count,
            "the retained seals repeat a (tick, phase) key, so two of them are"
            + " comparable as one moment");

        StateHashCollector paired = Collector(Observer(0x33));
        paired.Collect(after, tick: 1, lastExecutedSequence: 1,
            StateHashSealPhase.PreExecution);
        paired.Collect(after, tick: 1, lastExecutedSequence: 1,
            StateHashSealPhase.PostExecution);
        IReadOnlyList<StateHashSeal> pair = StateHashCollector
            .CaptureRecentSeals()
            .Where(seal => seal.Tick == 1)
            .ToArray();
        RequireEqual(2, pair.Count,
            "the two seals a generation's first tick produces did not both"
            + " survive, so one of them is being dropped by its key");
        Require(pair.Select(seal => seal.Phase).Distinct().Count() == 2,
            "the pre- and post-execution seals of one tick are not"
            + " distinguishable");
        Require(pair.All(seal =>
                seal.Describe().Contains("phase=", StringComparison.Ordinal)),
            "a described seal does not state the phase it was taken at");
        Require(retained[0].Describe().Contains("generation=8",
                StringComparison.Ordinal),
            "a described seal does not state its canonical generation");
    }

    /// <summary>
    /// The typed query the acceptance harness reads states the generation, both
    /// once for the capture and again on every seal.
    /// </summary>
    private static void TheSealQuerySurfaceStatesItsGeneration()
    {
        string source = Source("DebugTools/DebugMenu.AgentQueries.cs");
        RequireOrdered(source,
            "private static AgentControlResponse StateHashSeals(",
            "[\"canonicalGeneration\"] = seal.CanonicalGeneration.Value,",
            "StateHashCollector.RecentSealGeneration",
            "[\"canonicalGeneration\"] = generation.HasValue");
    }

    private static CanonicalEpochGeneration Generation(long value)
        => new CanonicalEpochGeneration(value);

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(
                token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw Failure("missing or out of order: " + token);
            previous = current;
        }
    }

    private static void NativeCursorFrameIsComposedAsAnObservation()
    {
        string source = Source(
            "Multiplayer/GameBridge/Native/Simulation/"
            + "NativeCanonicalSimulationStatePort.cs");
        TypeDeclarationSyntax type = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot()
            .DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText
                == "NativeCanonicalSimulationStatePort");
        PropertyDeclarationSyntax observations = Property(
            type, "ObservationContributors");
        PropertyDeclarationSyntax deterministic = Property(
            type, "SplitContributors");

        Require(StringLiterals(observations).Contains(ObserverId),
            ObserverId + " is not composed as an observation");
        Require(!StringLiterals(deterministic).Contains(ObserverId),
            ObserverId + " remains a deterministic contributor");
    }

    private static PropertyDeclarationSyntax Property(
        TypeDeclarationSyntax type,
        string name)
        => type.Members.OfType<PropertyDeclarationSyntax>()
               .SingleOrDefault(property => property.Identifier.ValueText == name)
           ?? throw Failure(name + " is missing from production composition");

    private static IReadOnlySet<string> StringLiterals(SyntaxNode node)
        => node.DescendantTokens()
            .Where(token => token.IsKind(
                Microsoft.CodeAnalysis.CSharp.SyntaxKind.StringLiteralToken))
            .Select(token => token.ValueText)
            .ToHashSet(StringComparer.Ordinal);

    private static IReadOnlyStateHashContributor Observer(byte value)
        => new FixedContributor(ObserverId, value);

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path)) throw Failure("production source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory);
             current != null;
             current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName,
                    "ONI_Together.sln")))
                return current.FullName;
        }
        throw Failure("repository root was not found");
    }

    private static void RequireEqual<T>(T expected, T actual, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw Failure(label + $": expected={expected}; actual={actual}");
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw Failure(detail);
    }

    private static InvalidOperationException Failure(string detail)
        => new("state hash observation contract violation: " + detail);

    private sealed class FixedContributor : IReadOnlyStateHashContributor
    {
        private readonly ImmutablePayload _payload;
        public string ContributorId { get; }

        internal FixedContributor(string contributorId, byte value)
        {
            ContributorId = contributorId;
            _payload = new ImmutablePayload(new[] { value, (byte)(value ^ 0x5a) });
        }

        public ImmutablePayload CaptureCanonicalState() => _payload;
    }
}
