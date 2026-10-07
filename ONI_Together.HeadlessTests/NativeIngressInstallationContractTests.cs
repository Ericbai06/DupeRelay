using System.Reflection;
using System.Text.RegularExpressions;
using Mono.Cecil;
using ONI_Together.Multiplayer.Common.Syncing;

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
        Verify("compiled proposal classification includes exact ordered world and duplicant entries",
            VerifyCompiledProposalClassification, failures);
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

    private static void VerifyCompiledProposalClassification()
    {
        using var resolver = GameAssemblyResolver.Install();
        Assembly production = typeof(SyncPatchRegistry).Assembly;
        const string nativeNamespace = "ONI_Together.Multiplayer.GameBridge.Native.Harmony.";
        Type validator = production.GetType(nativeNamespace + "NativeHarmonyIngressValidator", true)!;
        const BindingFlags methods = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        MethodInfo classify = validator.GetMethod("IsProposalPrefix", methods)!;
        MethodInfo matches = validator.GetMethod("IsExpectedIngressType", methods)!;
        (string Target, string Owner, string Prefix, string Installer)[] routes =
        [
            ("world.speed.toggle-pause", "NativeWorldSpeedProposalIngress", "TogglePausePrefix", "PatchWorldSpeedProposalIngress"),
            ("world.speed.set", "NativeWorldSpeedProposalIngress", "SetSpeedPrefix", "PatchWorldSpeedProposalIngress"),
            ("world.research.click", "NativeWorldResearchProposalIngress", "ResearchClickPrefix", "InstallPrepared"),
            ("world.research.set-active", "NativeWorldResearchProposalIngress", "SetActiveResearchPrefix", "InstallPrepared"),
            ("social.policy.duplicant-priority", "NativeDuplicantPriorityProposalIngress", "SetPersonalPriorityPrefix", "PatchSocialProposalIngress")
        ];
        using var metadata = AssemblyDefinition.ReadAssembly(production.Location);
        TypeDefinition bootstrap = metadata.MainModule.GetType(nativeNamespace + "NativeHarmonyBootstrap");
        foreach (var route in routes)
        {
            MethodInfo prefix = production.GetType(nativeNamespace + route.Owner, true)!.GetMethod(route.Prefix, methods)!;
            Require((bool)classify.Invoke(null, [prefix])!, "compiled validator excludes proposal " + route.Prefix);
            foreach (var other in routes)
                Require((bool)matches.Invoke(null, [other.Target, prefix])! == (route.Target == other.Target),
                    "compiled validator accepted the wrong target/Prefix pair: " + other.Target + "/" + route.Prefix);
            string[] literals = bootstrap.Methods.Single(method => method.Name == route.Installer)
                .Body.Instructions.Select(instruction => instruction.Operand).OfType<string>().ToArray();
            Require(literals.Contains(route.Target) && literals.Contains(route.Prefix),
                "compiled installer lacks exact route " + route.Target + "/" + route.Prefix);
        }
        foreach (var effect in new[]
                 {
                     ("NativeWorldSpeedProposalIngress", "NativeHoldTransitionPrefix"),
                     ("NativeWorldResearchProposalIngress", "NativeResearchEffectPrefix"),
                     ("NativeDuplicantPriorityProposalIngress", "SpawnDefaultsPrefix")
                 })
        {
            MethodInfo prefix = production.GetType(nativeNamespace + effect.Item1, true)!.GetMethod(effect.Item2, methods)!;
            Require(!(bool)classify.Invoke(null, [prefix])!, "native effect bracket was classified as a player proposal: " + effect.Item2);
        }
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
        AddMatches(targets, MethodBody(source, "private static void PatchSocialProposalIngress("),
            @"NativeSkillMasteryProposalIngress\.Install\(\s*harmony\s*,\s*catalog\.Get\(\s*""([^""]+)""\s*\)");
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
