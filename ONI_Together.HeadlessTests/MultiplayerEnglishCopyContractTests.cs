using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class MultiplayerEnglishCopyContractTests
{
    internal static int RunCli()
    {
        try
        {
            UserVisibleCopyRetainsEnglishFallback();
            Console.WriteLine("PASS multiplayer entry copy selects Chinese with English fallback");
            return 0;
        }
        catch (InvalidOperationException error)
        {
            Console.Error.WriteLine(
                "FAIL multiplayer localized copy contract: "
                + error.Message);
            return 1;
        }
    }

    internal static void UserVisibleCopyRetainsEnglishFallback()
    {
        List<string> violations = [];
        foreach (string relativePath in CurrentPresentationSources())
            violations.AddRange(FindCjkStringLiterals(relativePath));

        if (violations.Count == 0)
            return;

        throw new InvalidOperationException(
            "Chinese presentation strings must use MultiplayerText.Format with an English fallback. Found "
            + violations.Count
            + " non-English source string(s): "
            + string.Join("; ", violations));
    }

    private static IEnumerable<string> CurrentPresentationSources()
    {
        string root = FindRepositoryRoot();
        string presentation = Path.Combine(
            root, "ONI_Together", "Multiplayer", "Integration", "Presentation");
        IEnumerable<string> lobby = Directory.GetFiles(
                presentation,
                "MultiplayerLobbyDialog*.cs",
                SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => Path.GetRelativePath(
                Path.Combine(root, "ONI_Together"), path));
        return lobby.Append(
            "Multiplayer/Integration/Presentation/SessionEntryPresenter.cs");
    }

    private static IEnumerable<string> FindCjkStringLiterals(string relativePath)
    {
        string source = File.ReadAllText(SourcePath(relativePath));
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source, path: relativePath);
        SyntaxNode root = tree.GetRoot();

        IEnumerable<SyntaxToken> tokens = root.DescendantTokens()
            .Where(token => token.IsKind(SyntaxKind.StringLiteralToken)
                || token.IsKind(SyntaxKind.InterpolatedStringTextToken));
        return tokens
            .Where(token => token.ValueText.Any(IsCjk) && !HasEnglishFallback(token))
            .Select(token => FormatViolation(relativePath, tree, token));
    }

    private static bool HasEnglishFallback(SyntaxToken token)
    {
        InvocationExpressionSyntax? call = token.Parent?.AncestorsAndSelf()
            .OfType<InvocationExpressionSyntax>()
            .FirstOrDefault(invocation => invocation.Expression.ToString() == "MultiplayerText.Format");
        if (call == null || call.ArgumentList.Arguments.Count < 2) return false;
        // The first argument is always the fallback. The Chinese alternative
        // belongs to argument two; it cannot replace the source-language copy.
        ArgumentSyntax english = call.ArgumentList.Arguments[0];
        ArgumentSyntax chinese = call.ArgumentList.Arguments[1];
        return chinese.Span.Contains(token.Span)
            && english.DescendantTokens().Any(value => value.IsKind(SyntaxKind.StringLiteralToken))
            && !english.DescendantTokens().Any(value => value.ValueText.Any(IsCjk));
    }

    private static string FormatViolation(
        string relativePath,
        SyntaxTree tree,
        SyntaxToken token)
    {
        int line = tree.GetLineSpan(token.Span).StartLinePosition.Line + 1;
        return relativePath + ":" + line + " `" + token.ValueText + "`";
    }

    private static bool IsCjk(char value)
        => value is >= '\u3400' and <= '\u4DBF'
            or >= '\u4E00' and <= '\u9FFF'
            or >= '\uF900' and <= '\uFAFF';

    private static string SourcePath(string relativePath)
        => Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(Directory.GetCurrentDirectory());
        while (directory != null)
        {
            if (File.Exists(Path.Combine(
                    directory.FullName, "ONI_Together/ONI_Together.csproj")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new InvalidOperationException(
            "ONI_Together repository root was not found.");
    }
}
