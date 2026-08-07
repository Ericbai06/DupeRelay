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
    private static readonly string[] PresentationSources =
    [
        "Multiplayer/Integration/Presentation/MultiplayerEntryScreen.cs",
        "Multiplayer/Integration/Presentation/SessionEntryPresenter.cs",
    ];

    internal static int RunCli()
    {
        try
        {
            UserVisibleCopyIsEnglish();
            Console.WriteLine("PASS multiplayer entry copy is English");
            return 0;
        }
        catch (InvalidOperationException error)
        {
            Console.Error.WriteLine(
                "FAIL multiplayer entry English copy contract (red): "
                + error.Message);
            return 1;
        }
    }

    internal static void UserVisibleCopyIsEnglish()
    {
        List<string> violations = [];
        foreach (string relativePath in PresentationSources)
            violations.AddRange(FindCjkStringLiterals(relativePath));

        if (violations.Count == 0)
            return;

        throw new InvalidOperationException(
            "Multiplayer integration entry copy must be English in both "
            + "MultiplayerEntryScreen and SessionEntryPresenter. Found "
            + violations.Count
            + " non-English source string(s): "
            + string.Join("; ", violations));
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
            .Where(token => token.ValueText.Any(IsCjk))
            .Select(token => FormatViolation(relativePath, tree, token));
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
