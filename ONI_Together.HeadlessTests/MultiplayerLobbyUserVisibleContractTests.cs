using System.Collections;
using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.HeadlessTests;

internal static class MultiplayerLobbyUserVisibleContractTests
{
    internal static int RunCli()
    {
        var failures = new List<string>();
        Verify("bounded save list", VerifyBoundedSaveList, failures);
        Verify("advanced transport settings", VerifyAdvancedSettings, failures);
        Verify("runtime-backed session rows", VerifySessionProjection, failures);
        Verify("retired presentation assets", VerifyRetiredPresentationAssets, failures);
        if (failures.Count == 0)
        {
            Console.WriteLine("PASS multiplayer lobby user-visible contract");
            return 0;
        }
        Console.Error.WriteLine("FAIL multiplayer lobby user-visible contract:");
        foreach (string failure in failures)
            Console.Error.WriteLine(" - " + failure);
        return 1;
    }

    internal static int RunLiveRefreshCli()
    {
        try
        {
            VerifyActiveSessionRefresh();
            Console.WriteLine("PASS multiplayer lobby live refresh contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL multiplayer lobby live refresh contract: " + error.Message);
            return 1;
        }
    }

    private static void VerifyActiveSessionRefresh()
    {
        CompilationUnitSyntax root = LobbyRoot();
        MethodDeclarationSyntax[] callbacks = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(IsPeriodicCallback)
            .ToArray();
        Require(callbacks.Length > 0,
            "an open lobby has no frame or coroutine refresh callback");

        string attach = Method(root, "AttachRefreshDriver");
        MethodDeclarationSyntax callback = callbacks.FirstOrDefault(method =>
        {
            ClassDeclarationSyntax owner = method.Ancestors()
                .OfType<ClassDeclarationSyntax>().First();
            return attach.Contains(
                "AddComponent<" + owner.Identifier.ValueText + ">",
                StringComparison.Ordinal);
        }) ?? throw Failure("the realized lobby does not attach its periodic driver");
        ClassDeclarationSyntax driver = callback.Ancestors()
            .OfType<ClassDeclarationSyntax>().First();
        Require(attach.Contains(
                    "AddComponent<" + driver.Identifier.ValueText + ">",
                    StringComparison.Ordinal),
            "the realized lobby does not attach its periodic driver");
        string callbackSource = callback.ToFullString();
        bool bindsAction = attach.Contains("Bind(RefreshSessionView)",
                               StringComparison.Ordinal)
                           && callbackSource.Contains("_refresh()",
                               StringComparison.Ordinal);
        bool bindsOwner = attach.Contains("Bind(this)", StringComparison.Ordinal)
                          && callbackSource.Contains("RefreshSessionView()",
                              StringComparison.Ordinal);
        Require(bindsAction || bindsOwner,
            "the realized lobby does not bind its periodic driver to session refresh");

        string refresh = ReachableText(root, MethodNode(root, "RefreshSessionView"));
        Require(IsCompleteSessionRefresh(refresh),
            "the active refresh path does not re-read role, live state, and players");
        Require(HasVisualReplacement(refresh),
            "the active refresh path reads session state without replacing visible content");

        string show = Method(root, "Show");
        Require(show.Contains("AddOnRealize(AttachRefreshDriver)",
                StringComparison.Ordinal),
            "Show does not start the active lobby refresh lifetime");
        foreach (string action in new[]
                 { "StartHostActivation", "JoinLan", "HandleSteamLobbyReady" })
        {
            string source = Method(root, action);
            Require(!source.Contains("HandleClosed", StringComparison.Ordinal)
                    && !source.Contains("_open = null", StringComparison.Ordinal),
                action + " stops refresh before Connecting can become Live");
        }
    }

    private static bool IsPeriodicCallback(MethodDeclarationSyntax method)
        => method.Identifier.ValueText is "Update" or "LateUpdate"
           || method.DescendantNodes().OfType<YieldStatementSyntax>().Any();

    private static bool IsCompleteSessionRefresh(string source)
        => source.Contains("TryReadRuntimeStatus", StringComparison.Ordinal)
           && source.Contains("IsRoleBound", StringComparison.Ordinal)
           && source.Contains("IsLive", StringComparison.Ordinal)
           && source.Contains("Players", StringComparison.Ordinal);

    private static bool HasVisualReplacement(string source)
        => source.Contains("BuildSessionSummary", StringComparison.Ordinal)
           && (source.Contains("SetActive(", StringComparison.Ordinal)
               || source.Contains("Destroy(", StringComparison.Ordinal)
               || source.Contains("Deactivate(", StringComparison.Ordinal)
               || source.Contains("ForceLayoutRebuild", StringComparison.Ordinal));

    private static string ReachableText(
        CompilationUnitSyntax root,
        MethodDeclarationSyntax start)
    {
        MethodDeclarationSyntax[] methods = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>().ToArray();
        var pending = new Queue<(MethodDeclarationSyntax Method, int Depth)>();
        var visited = new HashSet<MethodDeclarationSyntax>();
        var source = new List<string>();
        pending.Enqueue((start, 0));
        while (pending.Count > 0)
        {
            (MethodDeclarationSyntax method, int depth) = pending.Dequeue();
            if (!visited.Add(method)) continue;
            source.Add(method.ToFullString());
            if (depth == 4) continue;
            string[] calls = method.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Select(InvocationName).Where(name => name != null).ToArray()!;
            foreach (MethodDeclarationSyntax target in methods.Where(candidate =>
                         calls.Contains(candidate.Identifier.ValueText,
                             StringComparer.Ordinal)))
                pending.Enqueue((target, depth + 1));
        }
        return string.Join(Environment.NewLine, source);
    }

    private static string? InvocationName(InvocationExpressionSyntax invocation)
        => invocation.Expression switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            _ => null,
        };

    private static void VerifyBoundedSaveList()
    {
        CompilationUnitSyntax root = LobbyRoot();
        string method = Method(root, "BuildSaveList");
        Require(method.Contains("new PScrollPane", StringComparison.Ordinal),
            "the save list is not composed with a scroll pane");
        Require(method.Contains("ScrollVertical = true", StringComparison.Ordinal),
            "the save list scroll pane does not scroll vertically");

        FieldDeclarationSyntax heightField = root.DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .SingleOrDefault(field => field.Declaration.Variables.Any(variable =>
                variable.Identifier.ValueText == "SaveListViewportHeight"))
            ?? throw Failure("SaveListViewportHeight is missing");
        VariableDeclaratorSyntax heightVariable = heightField.Declaration.Variables
            .Single(variable => variable.Identifier.ValueText == "SaveListViewportHeight");
        int height = ConstantInt(heightVariable);
        int rowHeight = ConstantInt(root.DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .SelectMany(field => field.Declaration.Variables)
            .Single(variable => variable.Identifier.ValueText == "RowHeight"));
        Require(height >= rowHeight * 3 && height <= rowHeight * 8,
            "save-list height must show between three and eight rows");
        Require(method.Contains("SaveListViewportHeight", StringComparison.Ordinal),
            "the save-list viewport height is declared but not applied");
        Require(method.Contains("preferredHeight", StringComparison.Ordinal)
                || method.Contains("SetMinUISize", StringComparison.Ordinal)
                || method.Contains("BuildWithFixedSize", StringComparison.Ordinal),
            "the save-list viewport has no fixed or preferred height");
    }

    private static void VerifyAdvancedSettings()
    {
        CompilationUnitSyntax root = LobbyRoot();
        Require(root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(field =>
                field.Declaration.Variables.Any(variable =>
                    variable.Identifier.ValueText == "_advancedSettingsExpanded")),
            "advanced settings have no retained expanded/collapsed state");
        string toggle = Method(root, "ToggleAdvancedSettings");
        Require(toggle.Contains("_advancedSettingsExpanded", StringComparison.Ordinal),
            "advanced settings toggle does not change its expanded state");
        Require(toggle.Contains("SetActive", StringComparison.Ordinal),
            "advanced settings toggle does not show or hide realized content");

        string advanced = Method(root, "BuildAdvancedSettings");
        Require(advanced.Contains("_bindAddress", StringComparison.Ordinal)
                && advanced.Contains("_bindPort", StringComparison.Ordinal),
            "advanced settings do not expose editable host address and port");
        Require(advanced.Contains("BuildField", StringComparison.Ordinal),
            "advanced settings contain no editable field controls");

        string host = Method(root, "BuildHostSection");
        Require(host.Contains("ADVANCED SETTINGS", StringComparison.Ordinal),
            "the lobby has no advanced-settings control");
        Require(host.Contains("ToggleAdvancedSettings", StringComparison.Ordinal),
            "the advanced-settings control is not wired to its toggle");
        Require(host.Contains("BuildAdvancedSettings", StringComparison.Ordinal),
            "the advanced-settings content is not composed into the lobby");

        string join = Method(root, "BuildJoinSection");
        Require(join.Contains("_joinAddress", StringComparison.Ordinal)
                && join.Contains("_joinPort", StringComparison.Ordinal)
                && join.Contains("BuildField", StringComparison.Ordinal),
            "join address and port are not directly editable in the join section");
    }

    private static void VerifySessionProjection()
    {
        Type statusType = typeof(RuntimeSessionStatus);
        PropertyInfo players = statusType.GetProperties(BindingFlags.Instance
                | BindingFlags.Public)
            .SingleOrDefault(IsPlayerCollection)
            ?? throw Failure(
                "RuntimeSessionStatus has no public player collection with name and latency");
        Type playerType = EnumerableElement(players.PropertyType)!;
        PropertyInfo display = playerType.GetProperties(BindingFlags.Instance
                | BindingFlags.Public)
            .Single(property => property.PropertyType == typeof(string)
                && HasAny(property.Name, "Name", "Display", "Player", "Peer"));
        PropertyInfo latency = playerType.GetProperties(BindingFlags.Instance
                | BindingFlags.Public)
            .Single(property => IsLatency(property));

        CompilationUnitSyntax root = LobbyRoot();
        string read = Method(root, "ReadStatus");
        Require(read.Contains("status.IsRoleBound", StringComparison.Ordinal)
                && read.Contains("status.IsLive", StringComparison.Ordinal)
                && read.Contains("Connecting", StringComparison.Ordinal),
            "Connecting is not derived from the public runtime status");
        string summary = Method(root, "BuildSessionSummary");
        Require(summary.Contains("status." + players.Name, StringComparison.Ordinal),
            "session UI does not consume the runtime player projection");
        Require(summary.Contains("Count", StringComparison.Ordinal)
                && summary.Contains("player", StringComparison.OrdinalIgnoreCase),
            "session UI does not display a player count");
        string row = Method(root, "BuildPlayerRow");
        Require(row.Contains(display.Name, StringComparison.Ordinal),
            "player rows do not display the projected player name");
        Require(row.Contains(latency.Name, StringComparison.Ordinal),
            "player rows do not display the projected latency");
    }

    private static void VerifyRetiredPresentationAssets()
    {
        var stale = new List<string>();
        Assembly production = typeof(RuntimeSessionStatus).Assembly;
        foreach (string oldType in new[]
                 {
                     "ONI_Together.Multiplayer.Integration.Presentation.MultiplayerEntryScreen",
                     "ONI_Together.Multiplayer.Integration.Presentation.PresentationAssets",
                     // The bundle-backed FScreen UI framework this entry screen was
                     // built on. The lobby is PLib code UI; nothing may reintroduce it.
                     "ONI_Together.Multiplayer.Integration.Presentation.Lib.AssetUtils",
                     "ONI_Together.Multiplayer.Integration.Presentation.Lib.Fui.FScreen",
                     "ONI_Together.Multiplayer.Integration.Presentation.Lib.Fui.FButton",
                     "ONI_Together.Multiplayer.Integration.Presentation.Lib.Fui.FInputField",
                     "ONI_Together.Multiplayer.Integration.Presentation.Lib.Fui.UiSoundEvents",
                     "ONI_Together.Multiplayer.Integration.Presentation.Lib.Tmp.TmpConverter",
                     "ONI_Together.Multiplayer.Integration.Presentation.Lib.Tmp.TmpSettings",
                     "ONI_Together.Multiplayer.Integration.Presentation.Lib.Tmp.TmpImportFix",
                 })
        {
            if (production.GetType(oldType, false) != null)
                stale.Add("production assembly still contains " + oldType);
        }

        string root = FindRepositoryRoot();
        string retiredLib = Path.Combine(root, "ONI_Together", "Multiplayer",
            "Integration", "Presentation", "Lib");
        if (Directory.Exists(retiredLib))
            stale.Add("retired bundle-UI source tree still exists: " + retiredLib);

        foreach (string platform in new[] { "windows", "linux", "mac" })
        {
            string asset = Path.Combine(root, "ONI_Together", "ModAssets",
                "assets", platform, "oni_mp_ui_assets");
            if (File.Exists(asset))
                stale.Add("publishable legacy UI asset still exists: " + asset);
        }
        string notices = File.ReadAllText(Path.Combine(root, "THIRD_PARTY_NOTICES.md"));
        if (notices.Contains("MultiplayerEntryScreen", StringComparison.Ordinal)
            || notices.Contains("oni_mp_ui_assets", StringComparison.Ordinal)
            || notices.Contains("Oxygen_Not_Included_Together", StringComparison.Ordinal))
        {
            stale.Add("THIRD_PARTY_NOTICES still attributes the retired UI asset bundle");
        }
        foreach (string relativeScript in new[]
                 {
                     "scripts/build_frozen_candidate.py",
                     "scripts/package_workshop.sh",
                 })
        {
            string script = File.ReadAllText(Path.Combine(root, relativeScript));
            if (script.Contains("oni_mp_ui_assets", StringComparison.Ordinal))
                stale.Add(relativeScript + " still requires the retired UI asset bundle");
        }
        Require(stale.Count == 0, string.Join("; ", stale));
    }

    private static bool IsPlayerCollection(PropertyInfo property)
    {
        Type? element = EnumerableElement(property.PropertyType);
        if (element == null || element == typeof(char)) return false;
        PropertyInfo[] properties = element.GetProperties(
            BindingFlags.Instance | BindingFlags.Public);
        return properties.Any(candidate => candidate.PropertyType == typeof(string)
                && HasAny(candidate.Name, "Name", "Display", "Player", "Peer"))
            && properties.Any(IsLatency);
    }

    private static Type? EnumerableElement(Type type)
    {
        if (type == typeof(string) || !typeof(IEnumerable).IsAssignableFrom(type))
            return null;
        if (type.IsArray) return type.GetElementType();
        Type? enumerable = type.GetInterfaces().Append(type)
            .FirstOrDefault(candidate => candidate.IsGenericType
                && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        return enumerable?.GetGenericArguments()[0];
    }

    private static bool IsLatency(PropertyInfo property)
        => (property.PropertyType == typeof(int)
            || property.PropertyType == typeof(int?))
           && HasAny(property.Name, "Latency", "Ping", "RoundTrip");

    private static bool HasAny(string value, params string[] candidates)
        => candidates.Any(candidate => value.Contains(
            candidate, StringComparison.OrdinalIgnoreCase));

    private static CompilationUnitSyntax LobbyRoot()
    {
        string directory = Path.Combine(FindRepositoryRoot(), "ONI_Together",
            "Multiplayer", "Integration", "Presentation");
        string[] files = Directory.GetFiles(
                directory, "MultiplayerLobbyDialog*.cs", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();
        Require(files.Length > 0, "MultiplayerLobbyDialog production source is missing");
        string source = string.Join(Environment.NewLine,
            files.Select(File.ReadAllText));
        return CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
    }

    private static string Method(CompilationUnitSyntax root, string name)
    {
        return MethodNode(root, name).ToFullString();
    }

    private static MethodDeclarationSyntax MethodNode(
        CompilationUnitSyntax root,
        string name)
    {
        MethodDeclarationSyntax[] methods = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText == name)
            .ToArray();
        if (methods.Length != 1)
            throw Failure($"expected one {name} method, actual {methods.Length}");
        return methods[0];
    }

    private static int ConstantInt(VariableDeclaratorSyntax variable)
    {
        string text = variable.Initializer?.Value.ToString() ?? string.Empty;
        if (!int.TryParse(text, out int value))
            throw Failure(variable.Identifier.ValueText + " must be an integer constant");
        return value;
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
                if (File.Exists(Path.Combine(directory.FullName,
                        "ONI_Together.sln")))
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
