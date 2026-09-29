using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// The one comment stripper every source-reading suite shares.
/// </summary>
/// <remarks>
/// Negative source assertions -- "this identifier does not appear in the
/// production code" -- are only worth anything if the text they search has had
/// its comments taken out first. This repository already had one test pass
/// while the code said the opposite, because a doc comment quoted the very
/// identifier the assertion was proving absent.
///
/// It then had the inverse defect for far longer, in a helper written to
/// prevent the first one. Every suite carried its own copy, and several copies
/// blanked a comment by replacing its <em>text</em> everywhere it occurred
/// rather than by its span. A bare <c>//</c> paragraph separator -- this
/// repository's comment style throughout -- is trivia whose full text is
/// exactly <c>"//"</c>, so that replacement struck every <c>//</c> in the file:
/// it stripped the slashes off every other comment and left the prose standing
/// exactly where the assertion reads for code. Two real assertions were caught
/// matching comment text that way, one on <c>CanonicalSessionWindow</c> and one
/// against <c>AgentGridDigestProbe.cs</c>.
///
/// A copy that can drift is how that survived two separate fixes, so there is
/// now exactly one implementation and <see
/// cref="SourceCommentBlankingContractTests"/> pins both its behaviour and its
/// uniqueness.
/// </remarks>
internal static class SourceCommentBlanking
{
    /// <summary>
    /// The source parsed with <c>DEBUG</c> defined.
    /// </summary>
    /// <remarks>
    /// The symbol is not optional. The debug probes are wholly inside
    /// <c>#if DEBUG</c>, and Roslyn hands an inactive branch back as one
    /// <c>DisabledTextTrivia</c> span: no declarations, and no comment trivia
    /// either, so every comment inside one would survive stripping intact and
    /// every assertion about a declaration inside one would pass vacuously. A
    /// suite here once reported a method "gone" for exactly that reason.
    ///
    /// The production tree carries no preprocessor condition other than
    /// <c>#if DEBUG</c> (measured 2026-09-08: 40 <c>#if DEBUG</c>, two
    /// <c>#else</c>, both in DebugMenu.cs and neither holding a comment), so
    /// defining it leaves nothing else disabled.
    /// </remarks>
    internal static SyntaxNode DebugSyntax(string source)
        => CSharpSyntaxTree.ParseText(source,
                new CSharpParseOptions(preprocessorSymbols: ["DEBUG"]))
            .GetRoot();

    /// <summary>
    /// The same source with every comment blanked out, character for
    /// character, newlines kept.
    /// </summary>
    /// <remarks>
    /// Blanked by span, never by text -- see the type remarks for what the
    /// by-text form did. Newlines survive so the result has the same line
    /// count and the same line numbers as the input, which is what the
    /// line-oriented assertions and the <c>Method(...)</c> slicing helpers
    /// depend on; everything else in a comment, the <c>//</c> included, becomes
    /// a space, so a stripped comment cannot glue two identifiers together
    /// either.
    /// </remarks>
    internal static string Uncommented(string source)
    {
        char[] blanked = source.ToCharArray();
        foreach (SyntaxTrivia trivia in DebugSyntax(source).DescendantTrivia())
        {
            if (!trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
                && !trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
                && !trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                && !trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                continue;
            Microsoft.CodeAnalysis.Text.TextSpan span = trivia.FullSpan;
            for (int index = span.Start;
                 index < span.End && index < blanked.Length; index++)
                if (blanked[index] != '\n' && blanked[index] != '\r')
                    blanked[index] = ' ';
        }
        return new string(blanked);
    }
}
