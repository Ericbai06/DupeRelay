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
        Verify("distinguishable save rows", VerifyDistinguishableSaveRows, failures);
        Verify("independent join channels", VerifyIndependentJoinChannels, failures);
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

    /// <summary>
    /// Every row says enough to be told from the others, and no more.
    /// </summary>
    /// <remarks>
    /// A colony's display name comes from inside the save, so several saves of
    /// one colony list as several identical rows. Measured against a real save
    /// directory: four artifacts all named the same, two of them also at the
    /// same cycle, with nothing on screen separating them.
    ///
    /// The three cases are pinned individually because each is reachable in
    /// that same directory and the cheap fix -- print the artifact id on every
    /// row -- fixes the rare case by making the common one worse. Pinned by
    /// structure rather than by wording: what has to hold is that the row asks
    /// SaveRowLabels rather than reading DisplayName straight, that the answer
    /// depends on the whole listing, and that a unique name still costs the
    /// reader nothing.
    /// </remarks>
    private static void VerifyDistinguishableSaveRows()
    {
        string labels = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(), "ONI_Together", "Multiplayer", "Integration",
            "Presentation", "SaveRowLabels.cs"));
        CompilationUnitSyntax labelRoot =
            CSharpSyntaxTree.ParseText(labels).GetCompilationUnitRoot();
        string qualifiers = Method(labelRoot, "Qualifiers");
        // Case one: a row already distinct on screen earns no qualifier.
        Require(
            qualifiers.Contains("group.Count == 1", StringComparison.Ordinal)
            && qualifiers.Contains("= string.Empty;", StringComparison.Ordinal),
            "a row that is already distinct is not left unqualified");
        // Cases two and three: the file name when it separates the row from
        // its namesakes, the whole artifact id when even that repeats.
        Require(
            qualifiers.Contains("fileNameCounts[fileName] == 1", StringComparison.Ordinal)
            && qualifiers.Contains("? fileName", StringComparison.Ordinal)
            && qualifiers.Contains(": artifact.ArtifactId;", StringComparison.Ordinal),
            "an ambiguous row does not fall back from file name to artifact id");
        // Grouped by everything the row already shows, not by display name:
        // colony and cycle and save time together are what the reader compares,
        // so qualifying against the name alone spends width on rows that were
        // never ambiguous -- and the ids are long enough to push the cycle and
        // the save time off the panel, which is what it did.
        Require(
            qualifiers.Contains("byRowText", StringComparison.Ordinal)
            && qualifiers.Contains("RowIdentity(artifact)", StringComparison.Ordinal),
            "qualifiers are not decided against what the row already shows");
        string identity = Method(labelRoot, "RowIdentity");
        Require(
            identity.Contains("DisplayName", StringComparison.Ordinal)
            && identity.Contains("Cycle", StringComparison.Ordinal)
            && identity.Contains("SavedAt(", StringComparison.Ordinal),
            "row identity does not cover every value the row displays");

        CompilationUnitSyntax root = LobbyRoot();
        string row = Method(root, "BuildSaveRow");
        Require(
            row.Contains("SaveRowLabels.NameWithQualifier(", StringComparison.Ordinal),
            "the save row reads DisplayName without its qualifier");
        Require(
            row.Contains("SaveRowLabels.SavedAt(", StringComparison.Ordinal),
            "the save row does not show when the save was written");
        // The answer depends on the listing, so it cannot be computed per row.
        Require(
            Method(root, "LoadArtifacts").Contains(
                "SaveRowLabels.Qualifiers(_artifacts)", StringComparison.Ordinal),
            "qualifiers are not recomputed when the listing is loaded");
    }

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

        // The height has to outrank PLib's own layout, not merely be stated.
        // A PLib scroll pane carries a PScrollPaneLayout that reports the
        // height its content wants; Unity resolves competing layout elements
        // on one object by layoutPriority, so a LayoutElement left at the
        // default priority is silently outvoted and the list grows with the
        // number of colonies. That is what happened in the game while this
        // very check passed -- it asserted a height was declared, never that
        // anything obeyed it, and a dozen colonies pushed the dialog's title
        // bar off the top of the screen.
        // Matched as assignments, not as words: this method's own remarks name
        // layoutPriority, and ToFullString includes the doc comment, so a bare
        // substring check passes on the prose alone -- which is how the first
        // attempt at this very assertion survived deleting the line it meant
        // to protect.
        string bound = Method(root, "BoundHeight");
        Require(bound.Contains("layout.preferredHeight =", StringComparison.Ordinal)
                && bound.Contains("layout.minHeight =", StringComparison.Ordinal)
                && bound.Contains("layout.flexibleHeight =", StringComparison.Ordinal),
            "the height bound does not pin min, preferred, and flexible height");
        Require(bound.Contains("layout.layoutPriority =", StringComparison.Ordinal),
            "the height bound does not outrank PLib's own scroll-pane layout");
        Require(method.Contains("BoundHeight(", StringComparison.Ordinal),
            "the save list does not apply the height bound");
    }

    /// <summary>
    /// Every way to join owns its own input. The page once multiplexed one
    /// address box between LAN addresses and Steam lobby ids, so using either
    /// path meant retyping for the other and each path's validation fired on
    /// the other's values.
    /// </summary>
    private static void VerifyIndependentJoinChannels()
    {
        CompilationUnitSyntax root = LobbyRoot();
        string steamJoin = Method(root, "JoinSteam");
        Require(steamJoin.Contains("_joinLobbyCode", StringComparison.Ordinal),
            "joining by code does not read a dedicated lobby-code input");
        Require(!steamJoin.Contains("_joinAddress", StringComparison.Ordinal),
            "joining by code reads the direct-connect address input");
        string lanJoin = Method(root, "JoinLan");
        Require(lanJoin.Contains("_joinAddress", StringComparison.Ordinal),
            "joining by address does not read the direct-connect address input");
        Require(!lanJoin.Contains("_joinLobbyCode", StringComparison.Ordinal),
            "joining by address reads the lobby-code input");

        string join = Method(root, "BuildJoinSection");
        Require(join.Contains("_joinLobbyCode", StringComparison.Ordinal),
            "the join page has no lobby-code input");
        Require(join.Contains("BuildLobbyBrowser", StringComparison.Ordinal)
                && join.Contains("RefreshLobbyBrowser", StringComparison.Ordinal),
            "the join page has no Steam lobby browser");
        string browser = Method(root, "RefreshLobbyBrowser");
        Require(browser.Contains("RequestLobbyList", StringComparison.Ordinal),
            "the lobby browser does not ask Steam for the lobby list");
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
