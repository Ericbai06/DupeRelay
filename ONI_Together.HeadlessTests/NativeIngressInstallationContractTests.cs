using System.Text.RegularExpressions;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// The catalog declares the proposal targets that have a typed native binding.
/// The bootstrap must install a proposal prefix for every one of those targets.
/// </summary>
internal static class NativeIngressInstallationContractTests
{
    internal static void VerifyAll()
    {
        var failures = new List<string>();
        Verify("every installed proposal target is a declared binding",
            VerifyInstalledProposalTargetsAreBound, failures);
        Verify("installed proposal targets exactly match catalog bindings",
            VerifyInstalledSetMatchesCatalog, failures);
        if (failures.Count > 0)
            throw Failure(string.Join("; ", failures));
    }

    internal static int RunCli()
    {
        try
        {
            VerifyAll();
            Console.WriteLine("PASS native ingress installation contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL native ingress installation contract: " + error.Message);
            return 1;
        }
    }

    private static void VerifyInstalledProposalTargetsAreBound()
    {
        HashSet<string> declared = DeclaredProposalTargets();
        foreach (string target in InstalledProposalTargets())
        {
            Require(declared.Contains(target),
                "installed proposal target '" + target
                + "' is not a declared catalog binding");
        }
    }

    private static void VerifyInstalledSetMatchesCatalog()
    {
        HashSet<string> declared = DeclaredProposalTargets();
        HashSet<string> installed = InstalledProposalTargets();
        string[] missing = SortedIds(declared.Except(installed));
        string[] unexpected = SortedIds(installed.Except(declared));

        Require(missing.Length == 0 && unexpected.Length == 0,
            "proposal ingress installation set differs from catalog; missing "
            + "target ids [" + string.Join(", ", missing)
            + "]; unexpected target ids [" + string.Join(", ", unexpected)
            + "]");
    }

    private static HashSet<string> DeclaredProposalTargets()
    {
        string source = ProductionSource(Path.Combine(
            "Multiplayer", "GameBridge", "Native", "Composition",
            "NativeProductionIngressCatalog.cs"));
        var targets = new HashSet<string>(StringComparer.Ordinal);
        AddMatches(
            targets,
            MethodBody(
                source,
                "internal static ToolHarmonyIngressBindings BindTools("),
            @"ToolRoute\(\s*""([^""]+)""");
        AddMatches(
            targets,
            MethodBody(
                source,
                "internal static SocialHarmonyIngressBindings BindSocial("),
            @"SocialRoute\(\s*""([^""]+)""");
        AddMatches(
            targets,
            MethodBody(
                source,
                "internal static SocialHarmonyIngressBindings BindSocial("),
            @"(?s)catalog\.Bind\(\s*""([^""]+)""\s*,\s*"
            + @"catalog\.Describe\([^)]*\)\s*,\s*new\[\]\s*\{\s*"
            + @"new HarmonyIngressRoute");
        return targets;
    }

    private static HashSet<string> InstalledProposalTargets()
    {
        string source = ProductionSource(Path.Combine(
            "Multiplayer", "GameBridge", "Native", "Harmony",
            "NativeHarmonyBootstrap.cs"));
        var targets = new HashSet<string>(StringComparer.Ordinal);
        const string pattern =
            @"PatchPrefix\(\s*harmony\s*,\s*catalog\.Get\(\s*""([^""]+)""\s*\)";
        AddMatches(
            targets,
            MethodBody(
                source,
                "private static void PatchToolProposalIngress("),
            pattern);
        AddMatches(
            targets,
            MethodBody(
                source,
                "private static void PatchSocialProposalIngress("),
            pattern);
        return targets;
    }

    private static void AddMatches(
        HashSet<string> targets,
        string source,
        string pattern)
    {
        foreach (Match match in Regex.Matches(source, pattern))
            targets.Add(match.Groups[1].Value);
    }

    private static string[] SortedIds(IEnumerable<string> ids)
        => ids.OrderBy(id => id, StringComparer.Ordinal).ToArray();

    private static string MethodBody(string source, string methodMarker)
    {
        int marker = source.IndexOf(methodMarker, StringComparison.Ordinal);
        Require(marker >= 0, "method marker is missing: " + methodMarker);
        int openBrace = source.IndexOf('{', marker);
        Require(openBrace >= 0, "method body is missing: " + methodMarker);

        int depth = 0;
        for (int index = openBrace; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return source.Substring(openBrace + 1, index - openBrace - 1);
        }

        throw Failure("method body is unterminated: " + methodMarker);
    }

    private static string ProductionSource(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw Failure("production source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static void Verify(
        string boundary,
        Action action,
        ICollection<string> failures)
    {
        try { action(); }
        catch (Exception error) { failures.Add(boundary + ": " + error.Message); }
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            DirectoryInfo? directory = new(start);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "ONI_Together.sln")))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }
        throw Failure("repository root was not found");
    }

    private static InvalidOperationException Failure(string detail) => new(detail);

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw Failure(detail);
    }
}
