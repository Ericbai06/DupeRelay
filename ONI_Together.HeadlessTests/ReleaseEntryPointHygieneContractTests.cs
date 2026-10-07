using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// The three defects a Release build showed on real hardware that every
/// offline gate had passed: the multiplayer entry point died for the rest of
/// the process after one host, the main-menu button renamed itself on hover,
/// and a session world was written on top of the player's own save.
/// </summary>
internal static class ReleaseEntryPointHygieneContractTests
{
    internal static void VerifyAll()
    {
        var failures = new List<string>();
        Verify("lobby survives a scene load", VerifyLobbyReopensAfterSceneLoad, failures);
        Verify("main menu label is stable", VerifyMainMenuLabelIsStable, failures);
        Verify("session world owns its save", VerifySessionWorldOwnsItsSave, failures);
        Verify("stopping a session frees it", VerifyTerminateReturnsToIdle, failures);
        Verify("host list obeys the DLC gate", VerifyHostListObeysDlcGate, failures);
        Verify("a launch can host more than once", VerifySessionsDoNotOutliveThemselves, failures);
        if (failures.Count > 0)
            throw Failure(string.Join("; ", failures));
    }

    internal static int RunCli()
    {
        try
        {
            VerifyAll();
            Console.WriteLine("PASS release entry point hygiene contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL release entry point hygiene contract: " + error.Message);
            return 1;
        }
    }

    /// <summary>
    /// Hosting loads a world, and the scene load destroys the dialog without
    /// running PDialog's close callback. The singleton slot must therefore be
    /// released by the realized root's own destruction, and reopening must not
    /// trust a slot whose root is already gone.
    /// </summary>
    private static void VerifyLobbyReopensAfterSceneLoad()
    {
        CompilationUnitSyntax root = LobbyRoot();

        string open = Method(root, "Open");
        Require(!OnlyGatesOnSlotPresence(open),
            "Open refuses to rebuild whenever the slot is set, so a dialog "
            + "destroyed by a scene load blocks every later open");

        MethodDeclarationSyntax destroy = MethodNode(root, "OnDestroy");
        string retire = ReleaseMethodName(root)
            ?? throw Failure("no method releases the static lobby slot");
        Require(destroy.ToFullString().Contains(retire + "()", StringComparison.Ordinal),
            "the realized root's OnDestroy does not release the static lobby slot");

        string release = Method(root, retire);
        Require(release.Contains("_open = null", StringComparison.Ordinal),
            retire + " does not clear the static lobby slot");
        Require(release.Contains("ReferenceEquals(_open, this)", StringComparison.Ordinal),
            retire + " may clear a slot a newer dialog already owns");
    }

    private static bool OnlyGatesOnSlotPresence(string open)
    {
        int guard = open.IndexOf("if (_open != null", StringComparison.Ordinal);
        if (guard < 0) return false;
        int end = open.IndexOf(')', guard);
        if (end < 0) return true;
        string condition = open[guard..end];
        return !condition.Contains("&&", StringComparison.Ordinal);
    }

    private static string? ReleaseMethodName(CompilationUnitSyntax root)
        => root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.ToFullString()
                .Contains("_open = null", StringComparison.Ordinal))
            .Select(method => method.Identifier.ValueText)
            .FirstOrDefault(name => name != "Open");

    /// <summary>
    /// The main-menu entry keeps the name the player read. A hover probe used
    /// to overwrite it with an internal literal, permanently.
    /// </summary>
    private static void VerifyMainMenuLabelIsStable()
    {
        string source = ProductionSource(Path.Combine(
            "Multiplayer", "Integration", "Presentation", "MainMenuEntryPoint.cs"));
        Require(!source.Contains("onPointerEnter", StringComparison.Ordinal)
                && !source.Contains("onPointerExit", StringComparison.Ordinal),
            "the main-menu multiplayer button rewrites itself on hover");
        Require(!source.Contains("MP ENTER", StringComparison.Ordinal),
            "the main-menu multiplayer button still carries a probe literal");

        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        string[] writers = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.ToFullString()
                .Contains("SetLiteralText", StringComparison.Ordinal))
            .Select(method => method.Identifier.ValueText)
            .Where(name => name != "SetLiteralText")
            .ToArray();
        Require(writers.SequenceEqual(new[] { "SetButtonLabels" }, StringComparer.Ordinal),
            "only button construction may write the multiplayer label, actual: "
            + string.Join(", ", writers));
    }

    /// <summary>
    /// A session world is written to a folder the mod owns, outside the
    /// player's save library. Writing it to the active save path replaced the
    /// host's chosen colony and, on a joiner, whichever colony that player had
    /// last opened; writing it under <c>cloud_save_files</c> filed it among
    /// the player's colonies and handed it to Steam to replicate, with only a
    /// literal folder name keeping it off a real one.
    /// </summary>
    private static void VerifySessionWorldOwnsItsSave()
    {
        string source = ProductionSource(Path.Combine(
            "Multiplayer", "GameBridge", "Native", "NativeWorldLoadOperationSlot.cs"));
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();

        string load = Method(root, "LoadSnapshotArtifact");
        Require(load.Contains("File.WriteAllBytes", StringComparison.Ordinal),
            "the snapshot load no longer writes the world it was handed");
        Require(!load.Contains("GetActiveSaveFilePath", StringComparison.Ordinal),
            "the session world is written on top of the player's active save");

        string resolve = Method(root, "ResolveSessionSavePath");
        Require(!resolve.Contains("GetActiveSaveFilePath", StringComparison.Ordinal),
            "the session save path is derived from the player's active save");
        Require(resolve.Contains("Directory.CreateDirectory", StringComparison.Ordinal),
            "the session save folder is never created");

        // The anchor. Nothing in this file may ask the game for a save-library
        // prefix at all -- that is what pointed the write at cloud_save_files,
        // and re-introducing either call points it straight back.
        Require(!source.Contains("GetCloudSavePrefix", StringComparison.Ordinal),
            "the session world is written into the Steam-synced save library");
        Require(!source.Contains("GetSavePrefix", StringComparison.Ordinal),
            "the session world is written into the player's local save library");
        string anchor = Method(root, "ResolveSessionWorldsRoot");
        Require(anchor.Contains("Application.persistentDataPath", StringComparison.Ordinal),
            "the session world root is not anchored to the game's own data folder");
        Require(anchor.Contains("ModOwnedFolderName", StringComparison.Ordinal)
                && anchor.Contains("SessionWorldsFolderName", StringComparison.Ordinal),
            "the session world root is not the mod's own folder");

        // A name that cannot collide, rather than a name that is unlikely to.
        Require(resolve.Contains("Guid.NewGuid()", StringComparison.Ordinal),
            "every session world shares one folder name, so the next load "
            + "overwrites whatever is already there");

        // And a guard that outlives whoever edits the anchor next.
        Require(resolve.Contains("RequireOutsideTheSaveLibrary(root)", StringComparison.Ordinal),
            "the resolved session path is never checked against the save library");
        string guard = Method(root, "RequireOutsideTheSaveLibrary");
        Require(guard.Contains("throw new InvalidOperationException", StringComparison.Ordinal),
            "the save-library guard does not fail the load");
        foreach (string library in new[] { "cloud_save_files", "save_files" })
            Require(source.Contains("\"" + library + "\"", StringComparison.Ordinal),
                "the save-library guard does not name " + library);

        // One session world at a time. The world is 2 MB and the game's own
        // autosave loop adds ten more beside it with a preview each.
        Require(resolve.Contains("RetireEarlierSessionWorlds(root)", StringComparison.Ordinal),
            "session worlds accumulate, one per join, and are never dropped");
        string retire = Method(root, "RetireEarlierSessionWorlds");
        Require(retire.Contains("_retirement.Queue(retired)", StringComparison.Ordinal),
            "the session-world sweep no longer queues its scoped retirement snapshot");
        Require(retire.Contains("IsSessionWorldFolder", StringComparison.Ordinal),
            "the session-world sweep can reach folders it did not write");

        VerifyOnlyTheSaveCatalogTouchesTheSaveLibrary();
    }

    /// <summary>
    /// The save library is the player's, and this mod reads it in exactly one
    /// place -- the catalog that lists colonies a host may open. No production
    /// file may name a save-library prefix for any other reason, and the one
    /// that does may not write.
    /// </summary>
    private static void VerifyOnlyTheSaveCatalogTouchesTheSaveLibrary()
    {
        const string catalogRelativePath =
            "Multiplayer/GameBridge/Native/NativeSnapshotArtifactAdapter.cs";
        string productionRoot = Path.Combine(FindRepositoryRoot(), "ONI_Together");
        var offenders = new List<string>();
        foreach (string path in Directory.EnumerateFiles(
                     productionRoot, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(productionRoot, path)
                .Replace(Path.DirectorySeparatorChar, '/');
            if (relative.StartsWith("obj/", StringComparison.Ordinal)
                || relative.StartsWith("bin/", StringComparison.Ordinal))
                continue;
            string text = File.ReadAllText(path);
            if (!text.Contains("GetCloudSavePrefix", StringComparison.Ordinal)
                && !text.Contains("GetSavePrefix", StringComparison.Ordinal))
                continue;
            if (relative == catalogRelativePath) continue;
            offenders.Add(relative);
        }
        Require(offenders.Count == 0,
            "the player's save library is named outside the save catalog: "
            + string.Join(", ", offenders));

        // And the one file that may name it reads it. Its only filesystem
        // mutations are on its own scratch names, listed here by name so that
        // a mutation aimed anywhere else has to come through this test first.
        string catalog = ProductionSource(catalogRelativePath.Replace(
            '/', Path.DirectorySeparatorChar));
        CompilationUnitSyntax catalogRoot = CSharpSyntaxTree.ParseText(catalog)
            .GetCompilationUnitRoot();
        string[] mutations =
        [
            "File.WriteAllBytes", "File.WriteAllText", "File.AppendAllText",
            "File.Create", "File.CreateText", "File.Move", "File.Copy",
            "File.Delete", "File.Open", "Directory.CreateDirectory",
            "Directory.Delete", "Directory.Move"
        ];
        string[] scratchTargets = ["temporaryPath", "retiredCaptureArtifact"];
        foreach (InvocationExpressionSyntax call in catalogRoot.DescendantNodes()
                     .OfType<InvocationExpressionSyntax>())
        {
            if (!mutations.Contains(call.Expression.ToString(), StringComparer.Ordinal))
                continue;
            string target = call.ArgumentList.Arguments.Count == 0
                ? string.Empty
                : call.ArgumentList.Arguments[0].ToString();
            Require(scratchTargets.Contains(target, StringComparer.Ordinal),
                "the save catalog mutates the filesystem somewhere other than "
                + "its own scratch artifacts: " + call);
        }

        // The capture's scratch file is not the only thing the game writes for
        // it -- the timelapser renders a preview beside it a frame later -- so
        // the capture must sweep, not just delete what it named.
        string capture = Method(catalogRoot, "Capture");
        Require(capture.Contains("RetireEarlierCaptureArtifacts()", StringComparison.Ordinal),
            "capture artifacts accumulate, one preview per host activation");
        string sweep = Method(catalogRoot, "RetireEarlierCaptureArtifacts");
        Require(sweep.Contains("CapturePrefix", StringComparison.Ordinal),
            "the capture sweep can reach files it did not name");
    }

    /// <summary>
    /// Tearing a session down unloads its world, and the unload calls back
    /// into the reset. The reset used to refuse a session that terminate had
    /// not finished stopping; that refusal aborted the teardown, stranded a
    /// published authority generation, and parked the owner in a state that
    /// accepts neither host nor join.
    /// </summary>
    private static void VerifyTerminateReturnsToIdle()
    {
        string source = ProductionSource(Path.Combine(
            "Multiplayer", "Integration", "Runtime",
            "ProductionSessionActivationOwner.cs"));
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();

        string reset = Method(root, "ResetAfterWorldUnloadCore");
        Require(!reset.Contains(
                "World unload cannot reset a live session activation",
                StringComparison.Ordinal),
            "a world unload still refuses to reset a live session");
        Require(reset.Contains("DispatchTerminate()", StringComparison.Ordinal),
            "leaving the colony does not stop the session it was running");
        Require(reset.Contains("_terminating", StringComparison.Ordinal),
            "the reset does not stand aside for a terminate already in flight");

        // The name is also carried by the state-table handler classes; the
        // owner's own method is the one that runs the teardown.
        string terminate = Method(root, "HandleTerminate", "_sessions.TerminateSession");
        Require(terminate.Contains("_terminating = true", StringComparison.Ordinal)
                && terminate.Contains("_terminating = false", StringComparison.Ordinal),
            "terminate does not mark the teardown it owns");
        Require(terminate.Contains("ClearSessionBindings(", StringComparison.Ordinal),
            "terminate leaves the session bound after the teardown");

        string clear = Method(root, "ClearSessionBindings");
        Require(clear.Contains("SessionState.Idle", StringComparison.Ordinal),
            "clearing the session bindings does not reach the state that "
            + "accepts a new host or join");

        // Stopping a session leaves its world loaded, so no unload comes along
        // to hand the root's session-scoped state back. Without this the next
        // host is refused by a world-load gate still holding the last load.
        string tryTerminate = Method(root, "TryTerminate");
        Require(tryTerminate.Contains("_root.ResetSession()", StringComparison.Ordinal),
            "stopping a session leaves the root's session state bound");
        // The root takes its own session gate and then the owner's; taking
        // them the other way round here would invert that order. The lock in
        // TryTerminate must therefore cover the dispatch alone.
        Require(tryTerminate.Contains(
                "lock (_gate)\n                outcome = DispatchTerminate();",
                StringComparison.Ordinal),
            "the owner's lock in TryTerminate covers more than the dispatch");

        // The world-load lifecycle is shared and had no reset on the host
        // reload fence at all, so it stayed Completed for the life of the
        // process and refused every host after the first.
        Require(clear.Contains("_hostReloadFence.ResetAfterTeardown()",
                StringComparison.Ordinal),
            "the host world-load fence is never returned to Idle");
        string fence = ProductionSource(Path.Combine(
            "Multiplayer", "Host", "Joining", "HostWorldReloadFence.cs"));
        Require(fence.Contains("_lifecycle.TryReset(", StringComparison.Ordinal),
            "the host reload fence cannot reset its world-load lifecycle");
    }

    /// <summary>
    /// The host list may only offer colonies the running DLC configuration can
    /// actually open. The game's own load screen disables the rest; hosting
    /// one regardless threw inside ManagementMenu, which ONI reports as a mod
    /// crash and answers by switching the mod off.
    /// </summary>
    private static void VerifyHostListObeysDlcGate()
    {
        string catalog = ProductionSource(Path.Combine(
            "Multiplayer", "GameBridge", "Native",
            "NativeSnapshotArtifactAdapter.cs"));
        Require(catalog.Contains(
                "IsCompatableWithCurrentDlcConfiguration", StringComparison.Ordinal),
            "the save catalog never asks the game whether a save can be opened");
        CompilationUnitSyntax catalogRoot = CSharpSyntaxTree.ParseText(catalog)
            .GetCompilationUnitRoot();
        string resolve = Method(catalogRoot, "TryResolve");
        Require(resolve.Contains("IsHostable", StringComparison.Ordinal)
                && resolve.Contains("return false", StringComparison.Ordinal),
            "an incompatible save still resolves into the host path");

        CompilationUnitSyntax lobby = LobbyRoot();
        string row = Method(lobby, "BuildSaveRow");
        Require(row.Contains("IsHostable", StringComparison.Ordinal),
            "the save list draws every colony as if it were hostable");
        Require(!WiresClickUnconditionally(row),
            "an incompatible save row is still clickable");

        string select = Method(lobby, "SelectArtifact");
        Require(select.Contains("IsHostable", StringComparison.Ordinal),
            "selection accepts a colony the game cannot open");
        string host = Method(lobby, "StartHosting");
        Require(host.Contains("IsHostable", StringComparison.Ordinal),
            "hosting accepts a colony the game cannot open");
    }

    private static bool WiresClickUnconditionally(string buildSaveRow)
    {
        int click = buildSaveRow.IndexOf("MakeRowClickable", StringComparison.Ordinal);
        if (click < 0) return false;
        string before = buildSaveRow[..click];
        return !before.Contains("hostable", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Three slots held one session's state for the life of the process, so a
    /// second host in the same launch could not assemble: the sealed native
    /// layout, the generation's deterministic state, and the canonical
    /// control-execution sink. Each failed one step later than the last.
    /// </summary>
    private static void VerifySessionsDoNotOutliveThemselves()
    {
        string layout = ProductionSource(Path.Combine(
            "Multiplayer", "GameBridge", "Native", "Simulation",
            "NativeLayoutTransition.cs"));
        CompilationUnitSyntax layoutRoot = CSharpSyntaxTree.ParseText(layout)
            .GetCompilationUnitRoot();
        string reset = Method(layoutRoot, "ResetSessionLayout", "_current = null");
        Require(reset.Contains("_transitionScope = null", StringComparison.Ordinal),
            "the layout reset leaves a transition scope behind");
        string coordinator = ProductionSource(Path.Combine(
            "Multiplayer", "Integration", "Runtime",
            "GenerationAssemblyCoordinator.cs"));
        Require(coordinator.Contains("_nativeLayout.ResetSessionLayout()",
                StringComparison.Ordinal),
            "the generation teardown keeps the sealed native layout");

        string state = ProductionSource(Path.Combine(
            "Multiplayer", "Integration", "Runtime",
            "ProductionGenerationStateSlot.cs"));
        Require(!state.Contains("A generation deterministic state is already bound",
                StringComparison.Ordinal),
            "an unreleased deterministic state still refuses the next generation");
        // And no generation ordering rule of any kind. A canonical generation
        // is the *host session's* counter; a process that hosted three of its
        // own and then joins somebody else's fresh host is handed 1 again. The
        // slot may only refuse an occupied slot, which is released on teardown.
        Require(!state.Contains("monotonic", StringComparison.OrdinalIgnoreCase),
            "the deterministic state still orders generations across sessions");
        Require(state.Contains("internal void ClearExact(", StringComparison.Ordinal),
            "the deterministic state slot has no release");

        string control = ProductionSource(Path.Combine(
            "Multiplayer", "Host", "Joining",
            "CanonicalControlRegistrationSource.cs"));
        Require(control.Contains("public void ReleaseExact(", StringComparison.Ordinal),
            "the canonical control-execution slot cannot be unbound");
        string cut = ProductionSource(Path.Combine(
            "Multiplayer", "Host", "Joining", "CanonicalCutCoordinator.cs"));
        Require(cut.Contains("slot?.ReleaseExact(this)", StringComparison.Ordinal),
            "the cut coordinator never hands its control-execution slot back");
        string authority = ProductionSource(Path.Combine(
            "Multiplayer", "Host", "HostAuthorityCoordinator.cs"));
        Require(authority.Contains("_cut.ReleaseControlExecution()",
                StringComparison.Ordinal),
            "terminating the host authority leaves control execution bound");
    }

    private static CompilationUnitSyntax LobbyRoot()
    {
        string directory = Path.Combine(FindRepositoryRoot(), "ONI_Together",
            "Multiplayer", "Integration", "Presentation");
        string[] files = Directory
            .GetFiles(directory, "MultiplayerLobbyDialog*.cs",
                SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();
        Require(files.Length > 0, "MultiplayerLobbyDialog production source is missing");
        return CSharpSyntaxTree
            .ParseText(string.Join(Environment.NewLine, files.Select(File.ReadAllText)))
            .GetCompilationUnitRoot();
    }

    private static string ProductionSource(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw Failure("production source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Method(CompilationUnitSyntax root, string name)
        => MethodNode(root, name).ToFullString();

    /// <summary>
    /// The one method of this name whose body carries <paramref name="marker"/>,
    /// for names an interface or base class also declares.
    /// </summary>
    private static string Method(
        CompilationUnitSyntax root,
        string name,
        string marker)
    {
        string[] bodies = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText == name)
            .Select(method => method.ToFullString())
            .Where(body => body.Contains(marker, StringComparison.Ordinal))
            .ToArray();
        if (bodies.Length != 1)
            throw Failure(
                $"expected one {name} containing '{marker}', actual {bodies.Length}");
        return bodies[0];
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
