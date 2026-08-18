using System.Text.RegularExpressions;

namespace ONI_Together.HeadlessTests;

internal static class ClassMigrationContractTests
{
    internal static void
        ProductionTopologyRequiresOperationalGenerationAssemblyBeforeRootPublication()
    {
        string topology = Source(
            "Multiplayer/Integration/Bootstrap/ProductionProcessTopology.cs");
        string composition = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");

        string rootConstruction = ExtractInvocation(
            composition, "new MultiplayerPersistentRoot(");
        RequireAbsent(rootConstruction, "null");
        RequireAbsent(rootConstruction, "default");
        Require(topology, "MultiplayerPersistentRoot root");
        Require(topology,
            "Root = root ?? throw new ArgumentNullException(nameof(root));");
        RequireAbsent(topology, "Root = null");
        RequireAbsent(topology, "Root = default");
        RequireAbsent(topology, "persistent_root_dependencies_not_composed");
        RequireAbsent(composition, "persistent_root_dependencies_not_composed");
        Require(composition, "RequireOperationalAssembly(preRoot);");
        Require(composition, "generation_assembly_providers_not_composed");
        Require(composition, "owners.RequireOwnerOf(preRoot);");

        Require(topology,
            "ProductionCompositionTerminalCode.NativeRuntimeUnavailable");
        RequireOrdered(topology,
            "if (preRoot.Protocol.NativeLayout == null)",
            "ProductionCompositionTerminalCode.NativeLayoutProviderUnavailable");
        RequireOrdered(topology,
            "catch (Exception exception)",
            "ProductionCompositionTerminalCode.RootCompositionIncomplete",
            "persistent_root_composition_failed");
    }

    internal static void FreshGenesisUsesExactNativeExecutionPortInCutOrder()
    {
        string source = Source(
            "Multiplayer/Host/Simulation/FreshGenesisTickTransaction.cs");

        Require(source,
            "public ICanonicalNativeSimulationExecutionPort NativeSimulation { get; }");
        Require(source,
            "ICanonicalNativeSimulationExecutionPort nativeSimulation");
        Require(source,
            "NativeSimulation = nativeSimulation");
        RequireOrdered(source,
            "FreshGenesisTickFrames frames = CreateCommandAndStart(request);",
            "_ports.Simulator.ExecuteCommands(frames.Execution);",
            "_ports.NativeSimulation.ExecuteArmedCanonicalPlan(",
            "request.CanonicalGeneration,",
            "request.NativeStepPlan);",
            "_ports.StateHash.ComputeStateHash(",
            "frames = Complete(frames, stateHash);",
            "return new FreshGenesisTickResult(");
    }

    /// <summary>
    /// The DLC command subsystem stays retired.
    /// </summary>
    /// <remarks>
    /// <c>GameBridge/Dlc</c> and <c>GameBridge/Native/Dlc</c> were 13 files
    /// and roughly 1,500 lines that declared 13 DLC proposal/commit pairs, two
    /// competing registration catalogues for the same contract ids
    /// (<c>DlcProposalCatalog</c> and <c>DlcPlannerCatalog</c>), an aggregate
    /// <c>IDlcHostPlanner</c>, and a native adapter pair. Not one of them was
    /// ever reachable: no registration source in
    /// <c>ProductionProcessTopology</c> referenced them, so
    /// <c>ProductionCommandCatalog.Freeze()</c> never saw a single
    /// <c>dlc.*.v1</c> contract id, and no file outside those two directories
    /// referenced any of their 68 types. The only consumer in the repository
    /// was a source-text assertion in this file.
    ///
    /// This is pinned rather than merely deleted because the shape invites
    /// reintroduction: the two catalogues registered the *same* thirteen
    /// contract ids, so restoring either one alone looks like a plausible
    /// "wire up the DLC domain" change while restoring both is a duplicate
    /// binding crash at freeze time. A DLC command domain should be rebuilt
    /// against the observation/revision sources it actually needs, not
    /// resurrected from this shell.
    ///
    /// The 24 <c>dlc.*</c> Harmony target ids in
    /// <c>NativeHarmonyTargetCatalog.Dlc.cs</c> were retired on 2026-08-18 and
    /// are pinned here too. They outlived their only consumer: the file
    /// registered them as ingress targets, <c>ResolveAll()</c> resolved all 24
    /// against Assembly-CSharp, and they entered <c>NativeGameAbiManifest</c>
    /// -- but nothing called <c>Bind</c> for any of them once the DLC ingress
    /// bindings went. Restoring the ids alone would silently reopen the
    /// admission fingerprint (the manifest feeds <c>ValidateHello</c>) without
    /// making a single DLC action replicate, so the ids and the partial that
    /// declared them must come back together with real bindings or not at all.
    /// Retiring them moved <c>ExpectedProtocolTargetCount</c> 118 -&gt; 94 and
    /// the manifest fingerprint in
    /// <c>GenerationOperationalOwnerRuntimeTests.Abi.cs</c>.
    ///
    /// This does NOT cover DLC *content* support. Active-DLC admission
    /// (<c>ProductionBuildFacts.ActiveDlcIds</c>), save-header DLC gating
    /// (<c>NativeSnapshotArtifactAdapter.DescribeDlc</c> /
    /// <c>IsCompatableWithCurrentDlcConfiguration</c>) and the
    /// <c>dlc.family-*</c> fault cases are a different subject and are
    /// deliberately untouched.
    /// </remarks>
    internal static void RetiredDlcCommandSubsystemStaysRetired()
    {
        string root = FindRepositoryRoot();
        var offenders = new List<string>();
        foreach (string retired in new[]
                 {
                     "ONI_Together/Multiplayer/GameBridge/Dlc",
                     "ONI_Together/Multiplayer/GameBridge/Native/Dlc",
                 })
        {
            if (Directory.Exists(Path.Combine(
                    root, retired.Replace('/', Path.DirectorySeparatorChar))))
                offenders.Add("directory " + retired);
        }

        const string retiredCatalogPartial =
            "ONI_Together/Multiplayer/GameBridge/Native/Harmony/"
            + "NativeHarmonyTargetCatalog.Dlc.cs";
        if (File.Exists(Path.Combine(
                root, retiredCatalogPartial.Replace('/', Path.DirectorySeparatorChar))))
            offenders.Add("file " + retiredCatalogPartial);

        // Only the production trees are scanned, so this contract never
        // matches its own marker list.
        foreach (string path in ProductionSources(root))
        {
            string text = File.ReadAllText(path);
            foreach (string marker in RetiredDlcMarkers)
            {
                if (text.Contains(marker, StringComparison.Ordinal))
                    offenders.Add(marker + " in " + path.Substring(root.Length + 1));
            }
            Match id = RetiredDlcContractId.Match(text);
            if (id.Success)
                offenders.Add(id.Value + " in " + path.Substring(root.Length + 1));
            foreach (string targetId in RetiredDlcHarmonyTargetIds)
            {
                if (text.Contains('"' + targetId + '"', StringComparison.Ordinal))
                    offenders.Add(targetId + " in " + path.Substring(root.Length + 1));
            }
        }

        if (offenders.Count > 0)
            throw new InvalidOperationException(
                "the retired DLC command subsystem reappeared: "
                + string.Join(", ", offenders));
    }

    private static readonly string[] RetiredDlcMarkers =
    [
        "GameBridge.Dlc", "GameBridge.Native.Dlc",
        "DlcContractIds", "DlcProposalCatalog", "DlcPlannerCatalog",
        "DlcExecutionCatalog", "IDlcHostPlanner", "IDlcNativePorts",
        "IDlcTargetPort", "DlcHarmonyIngressBindings",
        "NativeDlcNativePorts", "NativeDlcTargetPort",
        "RegisterDlcTargets",
    ];

    /// <summary>
    /// The 24 Harmony target ids the retired <c>NativeHarmonyTargetCatalog.Dlc</c>
    /// partial registered. Each one resolved against Assembly-CSharp and entered
    /// the ABI manifest that <c>ValidateHello</c> compares, while no
    /// <c>Bind</c> call ever named it.
    /// </summary>
    private static readonly string[] RetiredDlcHarmonyTargetIds =
    [
        "dlc.bionic.assign", "dlc.bionic.unassign", "dlc.minnow.action",
        "dlc.fossil-bits.action", "dlc.fossil-minor.action",
        "dlc.fossil-major.action", "dlc.studyable.action",
        "dlc.particle-spawner.direction", "dlc.manual-particle.direction",
        "dlc.particle-redirector.direction", "dlc.set-locker.action",
        "dlc.poi-tech.action", "dlc.poi-tech.acknowledge",
        "dlc.cryo-tank.action", "dlc.temporal-tear.fire",
        "dlc.cluster-filter.location", "dlc.cluster-filter.space",
        "dlc.remote-dock.future", "dlc.rocket.destination",
        "dlc.rocket.destination-pad", "dlc.rocket.repeat",
        "dlc.rocket.return-trip", "dlc.rocket.restrict-grounded",
        "dlc.geothermal.action",
    ];

    /// <summary>
    /// The thirteen retired proposal ids and the fourteen retired commit ids
    /// all had this exact shape. The retired Harmony target ids
    /// (<c>dlc.bionic.assign</c>) do not -- they are pinned by
    /// <see cref="RetiredDlcHarmonyTargetIds"/> instead -- and neither do the
    /// live <c>dlc.family-*</c> fault case ids, which this must never match.
    /// </summary>
    private static readonly Regex RetiredDlcContractId = new(
        @"dlc\.[a-z0-9-]+\.(?:proposal|commit)\.v[0-9]+",
        RegexOptions.CultureInvariant);

    private static IEnumerable<string> ProductionSources(string root)
    {
        foreach (string area in new[] { "Shared", "ONI_Together" })
        {
            string directory = Path.Combine(root, area);
            if (!Directory.Exists(directory)) continue;
            foreach (string path in Directory.EnumerateFiles(
                         directory, "*.cs", SearchOption.AllDirectories))
            {
                if (path.Contains(
                        $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal)
                    || path.Contains(
                        $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal))
                    continue;
                yield return path;
            }
        }
    }

    /// <summary>
    /// The six mod settings that did nothing stay gone, and stay pruned.
    /// </summary>
    /// <remarks>
    /// <c>SaveFileTransferChunkKB</c>, <c>PauseSimOnPlayerDisconnect</c>,
    /// <c>UseRandomPlayerColor</c>, <c>CursorColor</c>,
    /// <c>PuftAsLoadingIcon</c> and <c>UseCustomLoadingScreenColor</c> were
    /// PLib <c>[Option]</c> knobs on the mod settings screen with no reader
    /// anywhere in the mod: <c>Configuration.GetHostProperty</c> /
    /// <c>GetClientProperty</c> and the direct
    /// <c>Configuration.Instance.Host.Lobby</c> reads are the complete consumer
    /// set, and none of them names these. Moving them changed nothing a player
    /// could observe, which is worse than a dead field -- it is a live control
    /// that lies.
    ///
    /// Two halves are pinned, because either half alone leaves the retirement
    /// unfinished. The knobs and their persisted fields must stay absent; and
    /// the prune that removes their keys from an existing <c>config.json</c>
    /// must stay wired into <c>MultiplayerMod.OnLoad</c>, because without it a
    /// player's file keeps carrying settings this build has no meaning for.
    /// The prune's behaviour on a real file is proved by the
    /// <c>configuration-retired-settings-red</c> suite.
    /// </remarks>
    internal static void RetiredConfigurationKnobsStayRetired()
    {
        string configuration = Source("Configuration.cs");

        // Four knobs are left, and all four are read: Host/Client
        // MaxMessagesPerPoll and TimeoutSeconds, through
        // Configuration.Get{Host,Client}Property in
        // ProductionSessionActivationOwner.
        RequireCount(configuration, "[Option(", 4);

        // Each retired knob named a STRINGS path no live knob uses, so these
        // are absent from both the settings class and the string table.
        string strings = Source("STRINGS.cs");
        foreach (string retiredPath in new[]
                 {
                     "SAVE_FILE_TRANSFER_CHUNK",
                     "PAUSE_SIM_ON_PLAYER_DISCONNECT",
                     "CURSOR_SETTINGS", "MISC_SETTINGS",
                     "D_CURSOR_SETTINGS", "E_MISC_SETTINGS",
                 })
        {
            RequireAbsent(configuration, retiredPath);
            RequireAbsent(strings, retiredPath);
        }

        // The types that existed only to carry a retired knob's value.
        RequireAbsent(configuration, "class ServerSettings");
        RequireAbsent(configuration, "class ColorRGB");
        RequireAbsent(configuration, "Color32");
        RequireAbsent(configuration, "public ServerSettings Server");
        RequireAbsent(configuration, "public ColorRGB PlayerColor");

        // Retiring the knob is only half of it: the keys it already wrote have
        // to leave the player's file too.
        Require(configuration,
            "private static readonly string[][] RetiredSettingKeys");
        Require(configuration,
            "public static bool PruneRetiredSettings(string configFilePath)");
        foreach (string key in new[]
                 {
                     "{ \"Host\", \"SaveFileTransferChunkKB\" }",
                     "{ \"Host\", \"Server\" }",
                     "{ \"Client\", \"UseRandomPlayerColor\" }",
                     "{ \"Client\", \"PlayerColor\" }",
                     "{ \"Client\", \"PuftAsLoadingIcon\" }",
                     "{ \"Client\", \"UseCustomLoadingScreenColor\" }",
                 })
            Require(configuration, key);

        Require(Source("MultiplayerMod.cs"),
            "Configuration.PruneRetiredSettings();");
    }

    internal static void ReleaseForbiddenMarkersIncludeDebugTools()
    {
        string source = RepositoryFile("scripts/release_forbidden_markers.txt");
        string[] markers = source.Split(
            new[] { "\r\n", "\n" },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (!markers.Contains("DebugTools", StringComparer.Ordinal))
            throw new InvalidOperationException(
                "release forbidden markers must include exact DebugTools marker");
    }

    /// <summary>
    /// The retired flat packet marker interfaces stay retired.
    /// </summary>
    /// <remarks>
    /// <c>IHostOnlyPacket</c>, <c>IClientRelayable</c>, <c>IBulkablePacket</c>,
    /// <c>ISenderBoundRelay</c>, <c>IViewportCullable</c> and
    /// <c>PacketSendMode</c> were a routing scheme carried in the Shared
    /// package: a packet declared its own direction by implementing a marker,
    /// and any layer that wanted to know asked the type system. Authority
    /// routing is now a property of the command plane, not of the packet type,
    /// and 850551e deleted all six.
    ///
    /// This is pinned rather than merely deleted because the shape invites
    /// reintroduction -- an empty marker interface is a one-line change that
    /// looks harmless in review and quietly re-splits routing across two
    /// sources of truth. The scan covers Shared and the mod tree, so a
    /// reappearance anywhere is caught rather than only in its old home.
    /// </remarks>
    internal static void RetiredPacketMarkerInterfacesStayRetired()
    {
        string root = FindRepositoryRoot();
        var offenders = new List<string>();
        foreach (string area in new[] { "Shared", "ONI_Together" })
        {
            string directory = Path.Combine(root, area);
            if (!Directory.Exists(directory)) continue;
            foreach (string path in Directory.EnumerateFiles(
                         directory, "*.cs", SearchOption.AllDirectories))
            {
                if (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal)
                    || path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal))
                    continue;
                string text = File.ReadAllText(path);
                foreach (string marker in new[]
                         {
                             "IHostOnlyPacket", "IClientRelayable",
                             "IBulkablePacket", "ISenderBoundRelay",
                             "IViewportCullable", "PacketSendMode",
                         })
                {
                    if (text.Contains(marker, StringComparison.Ordinal))
                        offenders.Add(marker + " in " + path.Substring(root.Length + 1));
                }
            }
        }
        if (offenders.Count > 0)
            throw new InvalidOperationException(
                "retired flat packet marker interfaces reappeared: "
                + string.Join(", ", offenders));
    }

    private static string Source(string relativePath)
        => RepositoryFile(Path.Combine("ONI_Together", relativePath));

    private static string RepositoryFile(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("contract source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory);
             current != null;
             current = current.Parent)
        {
            if (File.Exists(Path.Combine(
                    current.FullName, "ONI_Together/ONI_Together.csproj")))
                return current.FullName;
        }
        throw new InvalidOperationException(
            "could not locate ONI_Together repository root");
    }

    private static string ExtractInvocation(string source, string startToken)
    {
        int start = source.IndexOf(startToken, StringComparison.Ordinal);
        if (start < 0)
            throw new InvalidOperationException(
                "source contract is missing: " + startToken);
        int depth = 0;
        for (int index = start + startToken.Length - 1;
             index < source.Length;
             index++)
        {
            if (source[index] == '(')
                depth++;
            else if (source[index] == ')' && --depth == 0)
                return source.Substring(start, index - start + 1);
        }
        throw new InvalidOperationException(
            "source contract invocation is unterminated: " + startToken);
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("source contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("source contract forbids: " + token);
    }

    private static void RequireCount(string source, string token, int expected)
    {
        int actual = source.Split(token, StringSplitOptions.None).Length - 1;
        if (actual != expected)
            throw new InvalidOperationException(
                $"source contract expected {expected} occurrences of {token}, found {actual}");
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    "source contract is missing or out of order: " + token);
            previous = current;
        }
    }
}
