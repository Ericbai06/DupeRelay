using System.Text.RegularExpressions;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the shared comment stripper, and pins the fact that it is shared.
/// </summary>
/// <remarks>
/// Negative source assertions -- "this identifier does not appear in the
/// production code" -- are only as good as the stripping underneath them, and
/// this repository has now been bitten from both directions. First a doc
/// comment quoting the identifier an assertion was proving absent made the
/// assertion pass while the code said the opposite. Then the helper written to
/// stop that acquired the inverse defect: it blanked each comment by replacing
/// its <em>text</em> wherever that text occurred, so a bare <c>//</c> separator
/// line -- trivia whose full text is exactly <c>"//"</c> -- blanked every
/// <c>//</c> in the file and left every other comment's prose standing where
/// the assertion reads for code.
///
/// The by-text form was fixed twice in place and came back both times, because
/// every suite carried its own copy. So this suite pins two things: the
/// behaviour, and that there is exactly one implementation left to get wrong.
/// </remarks>
internal static class SourceCommentBlankingContractTests
{
    /// <summary>
    /// A file shaped exactly like the ones that broke it.
    /// </summary>
    /// <remarks>
    /// Built here rather than read off disk on purpose. Pointing this at a
    /// real probe file would make the pin depend on that file keeping a bare
    /// <c>//</c> line and keeping a comment that names a forbidden identifier,
    /// neither of which anyone editing it would know to preserve. The three
    /// ingredients are: a bare <c>//</c> separator line, a doc comment naming
    /// an identifier a negative assertion would forbid, and a body wholly
    /// inside <c>#if DEBUG</c>.
    /// </remarks>
    private const string Fixture = """
#if DEBUG
namespace Probe;

/// <summary>
/// Captures a band without ever calling CanonicalSessionWindow.
/// </summary>
internal static class Sample
{
    // A note about the cadence, followed by a bare separator line.
    //
    // The separator above is one trivia whose full text is exactly "//", and
    // blanking it by text used to strip the slashes off every comment here --
    // including the doc comment that names CanonicalSessionWindow, and this
    // one, which mentions Math.Abs and nextBucketFrame too.
    internal static int Capture(int cell)
        => cell + 1; // trailing comment naming GetHashCode

    /* A block comment naming ComputeStateHash. */
    internal static int Offer(int cell) => cell;
}
#endif
""";

    internal static void Verify()
    {
        BlankingHidesNoIdentifierBehindAComment();
        BlankingKeepsEveryLineWhereItWas();
        BlankingLeavesCodeAlone();
        DisabledBranchesAreParsedAsCode();
        ThereIsExactlyOneStripper();
    }

    /// <summary>
    /// Every identifier that appears only inside a comment is gone.
    /// </summary>
    /// <remarks>
    /// This is the assertion the by-text form failed. With that form the
    /// fixture's bare <c>//</c> line blanked the two slashes of every other
    /// comment in it, so <c>CanonicalSessionWindow</c>, <c>Math.Abs</c>,
    /// <c>nextBucketFrame</c> and <c>GetHashCode</c> all survived as bare
    /// words -- and a suite asserting any of them absent passed on prose.
    /// </remarks>
    private static void BlankingHidesNoIdentifierBehindAComment()
    {
        string stripped = SourceCommentBlanking.Uncommented(Fixture);
        foreach (string identifier in new[]
                 {
                     "CanonicalSessionWindow", "Math.Abs", "nextBucketFrame",
                     "GetHashCode", "ComputeStateHash", "cadence", "separator",
                 })
            Require(!stripped.Contains(identifier, StringComparison.Ordinal),
                "comment-only identifier survived stripping: " + identifier
                + " -- a negative assertion reading this would match prose");

        Require(!stripped.Contains("//", StringComparison.Ordinal)
                && !stripped.Contains("/*", StringComparison.Ordinal),
            "a comment marker survived stripping");
    }

    /// <summary>
    /// The stripped text has the same length, and the same lines, as the input.
    /// </summary>
    /// <remarks>
    /// Line-oriented assertions and the <c>Method(...)</c> slicing helpers read
    /// the stripped text and report positions from it, so a stripper that
    /// deleted comments instead of blanking them would move every line after
    /// the first comment.
    /// </remarks>
    private static void BlankingKeepsEveryLineWhereItWas()
    {
        string stripped = SourceCommentBlanking.Uncommented(Fixture);
        Require(stripped.Length == Fixture.Length,
            "stripping changed the length: " + Fixture.Length
            + " -> " + stripped.Length);

        string[] before = Fixture.Split('\n');
        string[] after = stripped.Split('\n');
        Require(before.Length == after.Length,
            "stripping changed the line count: " + before.Length
            + " -> " + after.Length);

        int commentLine = Array.FindIndex(before,
            line => line.Contains("bare separator line", StringComparison.Ordinal));
        Require(commentLine >= 0, "the fixture lost its separator comment");
        Require(after[commentLine].Trim().Length == 0,
            "a blanked comment line was left with content: "
            + after[commentLine]);
    }

    /// <summary>
    /// Nothing outside a comment moves, including a <c>//</c> in a string.
    /// </summary>
    /// <remarks>
    /// The line-truncating stripper this suite replaced would have cut a string
    /// literal containing <c>"//"</c> in half and thrown away the rest of the
    /// statement, so a pin reading it would have stopped seeing real code.
    /// </remarks>
    private static void BlankingLeavesCodeAlone()
    {
        const string source = """
            internal static class Url
            {
                internal const string Root = "https://example.invalid/api"; // note
                internal static int Add(int left, int right) => left + right;
            }
            """;
        string stripped = SourceCommentBlanking.Uncommented(source);
        Require(stripped.Contains("\"https://example.invalid/api\"",
                StringComparison.Ordinal),
            "a // inside a string literal was treated as a comment");
        Require(stripped.Contains("=> left + right;", StringComparison.Ordinal),
            "code was lost");
        Require(!stripped.Contains("note", StringComparison.Ordinal),
            "the trailing comment survived");
    }

    /// <summary>
    /// The fixture's declarations are visible, not disabled text.
    /// </summary>
    /// <remarks>
    /// Roslyn hands an inactive <c>#if</c> branch back as one span of disabled
    /// text: no declarations in it, and no comment trivia in it either. Without
    /// <c>DEBUG</c> defined this fixture's comments would all survive intact
    /// and every assertion about its methods would pass vacuously -- a suite
    /// here once reported a probe method "gone" for exactly that reason.
    /// </remarks>
    private static void DisabledBranchesAreParsedAsCode()
    {
        Require(SourceCommentBlanking.DebugSyntax(Fixture)
                .DescendantNodes()
                .OfType<Microsoft.CodeAnalysis.CSharp.Syntax
                    .MethodDeclarationSyntax>()
                .Any(method => method.Identifier.ValueText == "Capture"),
            "the #if DEBUG body parsed as disabled text: no declarations, so "
            + "every assertion about one would pass vacuously");
    }

    /// <summary>
    /// No suite carries a second stripper it could get wrong on its own.
    /// </summary>
    /// <remarks>
    /// This is the pin that the two earlier fixes lacked. Both fixed a copy in
    /// place while the other copies stayed broken, and the by-text form was
    /// still in two suites afterwards. Anything that walks comment trivia
    /// belongs in <see cref="SourceCommentBlanking"/>; this counts the files
    /// that mention comment-trivia kinds and refuses any but that one.
    /// </remarks>
    private static void ThereIsExactlyOneStripper()
    {
        string tests = Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together.HeadlessTests");
        Require(Directory.Exists(tests),
            "cannot find the headless test sources at " + tests);

        // Split so the pattern cannot match the file it is written in: a
        // scanner that names the token it searches for is its own first hit.
        var kind = new Regex(@"\b\w*Comment" + @"Trivia\b");

        var carriers = new List<string>();
        foreach (string file in Directory.EnumerateFiles(
                     tests, "*.cs", SearchOption.AllDirectories))
            if (kind.IsMatch(SourceCommentBlanking.Uncommented(
                    File.ReadAllText(file))))
                carriers.Add(Path.GetFileName(file));

        Require(carriers.Count == 1
                && carriers[0] == "SourceCommentBlanking.cs",
            "comment stripping must live in exactly one place, and does not: "
            + string.Join(", ", carriers.OrderBy(name => name,
                StringComparer.Ordinal)));

        // The by-text form specifically, in case a copy is written that names
        // no trivia kind directly -- for instance by filtering the trivia with
        // a predicate helper. Passing a trivia's own text to string.Replace is
        // the defect itself, whatever is being stripped, so no file here may.
        var replacers = Directory.EnumerateFiles(
                tests, "*.cs", SearchOption.AllDirectories)
            .Where(file => Regex.IsMatch(
                SourceCommentBlanking.Uncommented(File.ReadAllText(file)),
                @"\.Replace\(\s*\w+\.ToFullString\(\)"))
            .Select(Path.GetFileName)
            .ToList();
        Require(replacers.Count == 0,
            "a suite blanks comments by text again: "
            + string.Join(", ", replacers));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
