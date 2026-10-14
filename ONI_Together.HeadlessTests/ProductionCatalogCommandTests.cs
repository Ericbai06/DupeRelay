using System.Text.Json;

namespace ONI_Together.HeadlessTests;

internal static class ProductionCatalogCommandTests
{
    private static readonly SyncBuildVariant[] AllVariants =
    [
        Variant("Debug", "OS_MAC", "DEBUG", "OS_MAC"),
        Variant("Debug", "OS_WINDOWS", "DEBUG", "OS_WINDOWS"),
        Variant("Debug", "OS_LINUX", "DEBUG", "OS_LINUX"),
        Variant("Debug", "OS_FREEBSD", "DEBUG", "OS_FREEBSD"),
        Variant("Release", "OS_MAC", "OS_MAC"),
        Variant("Release", "OS_WINDOWS", "OS_WINDOWS"),
        Variant("Release", "OS_LINUX", "OS_LINUX"),
        Variant("Release", "OS_FREEBSD", "OS_FREEBSD")
    ];

    private const string CommandFixture = """
        using System.IO;
        public interface IPacket
        {
            void Deserialize(BinaryReader reader);
            void OnDispatched();
        }
        public sealed class FixturePacket : IPacket
        {
            public FixturePacket() { }
            public void Deserialize(BinaryReader reader) { }
            public void OnDispatched() { }
        }
        public static class PacketRegistry
        {
            public static void Register<T>() where T : IPacket, new() { }
        }
        public static class PacketSender
        {
            public static void Send(IPacket packet) { }
        }
        public static class FixtureBootstrap
        {
            public static void Register() => PacketRegistry.Register<FixturePacket>();
            public static void Send(IPacket packet) => PacketSender.Send(packet);
        }
        """;

    private const string MinimalProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net8.0</TargetFramework>
            <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
          </PropertyGroup>
          <ItemGroup>
            <Compile Include="Fixture.cs" />
          </ItemGroup>
        </Project>
        """;

    private const string HostOsProps = """
        <Project>
          <PropertyGroup>
            <DefineConstants>$(DefineConstants);OS_MAC;HOST_DIRECTORY_PROPS</DefineConstants>
          </PropertyGroup>
        </Project>
        """;

    public static void LoaderIsolatesRequestedOsSymbols()
    {
        string parent = Directory.CreateTempSubdirectory("oni-catalog-os-props-").FullName;
        string root = Path.Combine(parent, "child");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(parent, "Directory.Build.props"), HostOsProps);
            string projectPath = WriteProject(root, MinimalProject, CommandFixture);
            IReadOnlyList<SyncVariantInput> inputs = SyncMsBuildProjectLoader.Load(
                projectPath, AllVariants);

            Equal(AllVariants.Length, inputs.Count);
            foreach (SyncVariantInput input in inputs)
            {
                string[] osSymbols = input.Variant.Symbols
                    .Where(symbol => symbol.StartsWith("OS_", StringComparison.Ordinal))
                    .Order(StringComparer.Ordinal)
                    .ToArray();
                EqualSequence(new[] { input.Variant.Platform }, osSymbols);
                bool isDebug = input.Variant.Configuration == "Debug";
                Equal(isDebug, input.Variant.Symbols.Contains("DEBUG"));
            }
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    public static void CatalogCommandWritesDeterministicInventoryAndValidatesCoverage()
    {
        string root = Directory.CreateTempSubdirectory("oni-catalog-command-").FullName;
        try
        {
            string projectPath = WriteProject(root, MinimalProject, CommandFixture);
            string firstInventory = Path.Combine(root, "inventory-a.json");
            SyncCatalogCommandResult first = SyncCatalogCommand.Run(
                Options(projectPath, firstInventory));

            True(first.Catalog.Entries.Count > 0, "command catalog has no entries");
            Equal(0, first.Catalog.Errors.Count);
            True(File.Exists(firstInventory), "command did not write inventory");
            string firstJson = File.ReadAllText(firstInventory);
            string coveragePath = Path.Combine(root, "coverage.json");
            File.WriteAllText(coveragePath, CoverageJson(first.Catalog,
                "headless:catalog-command", first.InventoryDigest));

            string secondInventory = Path.Combine(root, "inventory-b.json");
            SyncCatalogCommandResult second = SyncCatalogCommand.Run(
                Options(projectPath, secondInventory, coveragePath));
            Equal(firstJson, File.ReadAllText(secondInventory));
            Equal(first.InventoryDigest, second.InventoryDigest);
            Equal(0, second.CoverageErrors.Count);

            string invalidCoveragePath = Path.Combine(root, "coverage-invalid.json");
            File.WriteAllText(invalidCoveragePath, CoverageJson(first.Catalog,
                "unknown:test-id", first.InventoryDigest));
            SyncCatalogCommandResult invalid = SyncCatalogCommand.Run(
                Options(projectPath, Path.Combine(root, "inventory-invalid.json"),
                    invalidCoveragePath));
            True(invalid.CoverageErrors.Any(error =>
                error.Code == "manifest_unknown_test_id"),
                "coverage validation did not fail closed for unknown test ID");

            using JsonDocument document = JsonDocument.Parse(firstJson);
            True(document.RootElement.TryGetProperty("digest", out JsonElement digest) &&
                digest.GetString() == first.InventoryDigest,
                "inventory digest does not match command result");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    public static void CatalogCommandRejectsCoverageInventoryDigestMismatch()
    {
        string root = Directory.CreateTempSubdirectory(
            "oni-catalog-inventory-digest-").FullName;
        try
        {
            string projectPath = WriteProject(root, MinimalProject, CommandFixture);
            SyncCatalogCommandResult baseline = SyncCatalogCommand.Run(Options(
                projectPath, Path.Combine(root, "inventory.json")));
            string coveragePath = Path.Combine(root, "coverage-mismatch.json");
            File.WriteAllText(coveragePath, CoverageJson(
                baseline.Catalog, "headless:catalog-command", new string('9', 64)));

            SyncCatalogCommandResult result = SyncCatalogCommand.Run(Options(
                projectPath, Path.Combine(root, "inventory-mismatch.json"), coveragePath));

            True(result.CoverageErrors.Any(error =>
                error.Code == "coverage_inventory_digest_mismatch"),
                "coverage inventory digest drift was accepted");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    public static void CatalogCommandRejectsMalformedAndUnresolvedProjects()
    {
        string malformedRoot = Directory.CreateTempSubdirectory("oni-catalog-malformed-").FullName;
        string unresolvedRoot = Directory.CreateTempSubdirectory("oni-catalog-unresolved-").FullName;
        try
        {
            string malformedProject = Path.Combine(malformedRoot, "Malformed.csproj");
            File.WriteAllText(malformedProject, "<Project><PropertyGroup>");
            ExpectThrows(() => SyncCatalogCommand.Run(
                Options(malformedProject, Path.Combine(malformedRoot, "inventory.json"))),
                "malformed project was accepted");

            string unresolvedProject = Path.Combine(unresolvedRoot, "Unresolved.csproj");
            File.WriteAllText(unresolvedProject, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net8.0</TargetFramework>
                    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
                  </PropertyGroup>
                  <ItemGroup><Compile Include="does-not-exist.cs" /></ItemGroup>
                </Project>
                """);
            ExpectThrows(() => SyncCatalogCommand.Run(
                Options(unresolvedProject, Path.Combine(unresolvedRoot, "inventory.json"))),
                "unresolved Compile item was accepted");
        }
        finally
        {
            Directory.Delete(malformedRoot, recursive: true);
            Directory.Delete(unresolvedRoot, recursive: true);
        }
    }

    /// <summary>
    /// Starts the real-project catalog scan so it runs underneath the rest of
    /// the suite instead of in front of two checks.
    /// </summary>
    /// <remarks>
    /// The scan is CPU-bound -- eight Roslyn compilations over the whole
    /// production source, about thirty seconds even with the variants running
    /// concurrently. The checks it does not serve are dominated by `dotnet
    /// msbuild` subprocesses, which leave the cores idle. Overlapping the two
    /// costs nothing and hides most of the scan.
    ///
    /// Returns quietly when the project or the game libraries are missing:
    /// this is a warm-up, and the checks that need them fail with their own
    /// message rather than through a background task nobody is awaiting.
    /// </remarks>
    internal static void WarmUpActualCatalog()
    {
        string repositoryRoot = FindRepositoryRoot();
        string gameLibsFolder = ModAssemblyFixture.ResolveGameLibs();
        string projectPath = Path.Combine(
            repositoryRoot, "ONI_Together", "ONI_Together.csproj");
        if (!File.Exists(projectPath) || !Directory.Exists(gameLibsFolder))
            return;
        ActualOniCatalogFixture.Load(projectPath, AllVariants, gameLibsFolder);
    }

    public static void ActualOniProjectCatalogAudit()
    {
        string repositoryRoot = FindRepositoryRoot();
        string gameLibsFolder =
            ModAssemblyFixture.ResolveGameLibs();
        string projectPath = Path.Combine(repositoryRoot, "ONI_Together", "ONI_Together.csproj");
        True(File.Exists(projectPath), $"ONI project was not found: {projectPath}");
        True(Directory.Exists(gameLibsFolder),
            $"GameLibsFolder is unavailable: {gameLibsFolder}");
        True(File.Exists(Path.Combine(gameLibsFolder, "Assembly-CSharp.dll")),
            "GameLibsFolder does not contain Assembly-CSharp.dll");

        // Shared with the classification check, which scans the same project,
        // the same variants and the same game libs; see ActualOniCatalogFixture.
        (IReadOnlyList<SyncVariantInput> inputs, SyncCatalogScan catalog) =
            ActualOniCatalogFixture.Load(projectPath, AllVariants, gameLibsFolder);
        Equal(AllVariants.Length, inputs.Count);
        foreach (SyncVariantInput input in inputs)
        {
            True(input.MetadataReferences.Count > 0,
                $"{input.Variant.Key} has no metadata references");
            True(input.MetadataReferences.All(File.Exists),
                $"{input.Variant.Key} contains missing metadata references");
        }

        True(catalog.Entries.Count > 0, "actual ONI catalog has no entries");
        // 18 since the critter search-timer offsets landed: one more
        // harmony.Patch call site, transpiling the one Random.value draw in
        // each of the three monitors' Refresh methods. It is one entry and not
        // three because the three targets are patched from a single call site
        // in a loop over catalog ids. The draw counter beside it adds none:
        // it goes through PatchPrefix, which the scanner counts by callback
        // name rather than as a dynamic Harmony entry.
        //
        // It was 17 when the presentation draw bracket landed: two more
        // harmony.Patch call sites, one for AnimEvent.Play and one for
        // FallingWater.SpawnLiquidSplash, which the scanner counts as dynamic
        // Harmony entries rather than by callback name.
        //
        // It was 15 when the wall-clock gates landed: one Transpiler each for
        // the timeinstate readers, the named critter monitors, and the falling
        // liquid's camera read. The entry stamp beside them is a postfix the
        // scanner does not count, because it is named EntryStampPostfix rather
        // than Postfix -- Harmony binds it by hand from the catalog, not by
        // convention. The bracket's own prefixes and finalizers are named the
        // same way and are counted for the same reason the entry stamp is not:
        // only their harmony.Patch call sites appear.
        // Tree selection and the comet initialization scope add two direct
        // Harmony call sites, and loaded clothing adds one more. Its deserialization
        // postfix uses the shared PatchPostfix helper, so it is not another callsite.
        // Loaded emote cooldown initialization adds one production callsite.
        // The paired shared-work timer adds two source call sites, and the
        // bucket dispatch view adds one. Their exact ABIs are checked below.
        // Two registry-retirement prefixes retain factory identities across
        // manager.Clear and scheduler.Reset without changing their cleanup.
        // The entombed-item prefix also sorts a simulation HashSet before its
        // destruction callbacks submit native chunk writes.
        // Fetch ordering uses two comparers and one main-thread batch boundary.
        // Research effects use two explicit targets; speed refresh and inactive
        // spawn defaults each add one paired effect site.
        // Preview isolation adds the factory and exact instantiation call sites.
        // Exact skill mastery installation adds one more production call site.
        // Receptacle proposal/effect installation and the two precise UI
        // write isolations plus deferred presentation refresh add five source
        // call sites (verified by the scanner). Assignment capture plus its
        // three execution-only effects add four exact catalog-bound sites.
        // Filter selection and suit-dock intent/effect installation add seven
        // exact sites, including all three native configuration callbacks.
        // Four read-only thermal census hooks cover spawn, cleanup, native
        // readback and world reset. Their exact signatures are checked below.
        Equal(88, catalog.Entries.Count(entry =>
            entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.Variants.Any(variant => variant.Configuration == "Release")));
        VerifySharedMechanismHooks(catalog);
        VerifyDebugCellWatchHook(catalog);
        // This Debug observer selects an explicit set of SimMessages methods
        // at runtime. Validate those actual assembly bodies and the observer's
        // non-mutating behavior before allowing its dynamic source call site.
        DesyncMessagesRegressionTests.Verify();
        Equal(1, catalog.Entries.Count(entry =>
            entry.Kind == SyncEntryKind.EventPublish));
        True(catalog.Entries.All(entry => entry.Status == SyncEntryStatus.Active),
            "actual ONI catalog contains a non-active production entry");
        string[] expectedVariants = AllVariants.Select(variant => variant.Key)
            .Order(StringComparer.Ordinal).ToArray();
        string[] actualVariants = catalog.Entries.SelectMany(entry => entry.Variants)
            .Select(variant => variant.Key).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToArray();
        EqualSequence(expectedVariants, actualVariants);
        True(!catalog.Errors.Any(error => error.Code is "catalog_compilation_error"or
            "catalog_metadata_reference_missing"or "catalog_metadata_reference_invalid"),
            "actual ONI catalog has compilation or metadata reference errors: "
            + string.Join("\n", catalog.Errors));
        string[] unresolvedHarmony = catalog.Entries
            .Where(entry => entry.Status == SyncEntryStatus.Active
                && entry.Kind == SyncEntryKind.HarmonyPatch
                && !IsVerifiedDesyncObserver(entry)
                && string.IsNullOrWhiteSpace(entry.ResolvedTargetSignature))
            .Select(entry => entry.Id + "=" + entry.FullyQualifiedSymbol
                + "via " + entry.Bootstrap)
            .Order(StringComparer.Ordinal)
            .ToArray();
        True(unresolvedHarmony.Length == 0,
            "actual ONI catalog has unresolved active Harmony targets: "
            + string.Join(", ", unresolvedHarmony));
        True(!catalog.Entries.Any(entry =>
            entry.Status == SyncEntryStatus.Active &&
            entry.Kind == SyncEntryKind.HarmonyPatch &&
            !IsVerifiedDesyncObserver(entry) &&
            string.IsNullOrWhiteSpace(entry.ResolvedTargetSignature)),
            "actual ONI catalog has unresolved active Harmony targets");
    }

    private static bool IsVerifiedDesyncObserver(SyncEntry entry)
        => entry.FullyQualifiedSymbol ==
            "ONI_Together.DebugTools.AgentControl.AgentDesyncMessages.Install(HarmonyLib.Harmony)"
            && entry.Variants.Any()
            && entry.Variants.All(variant => variant.Configuration == "Debug");

    internal static void VerifySharedMechanismHooks(SyncCatalogScan catalog)
    {
        SyncCatalogTests.CatalogResolvesBoundReflectionArguments();
        const string prefix = "ONI_Together.Multiplayer.GameBridge.Native.Harmony.";
        SyncEntry[] work = catalog.Entries.Where(entry => entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.FullyQualifiedSymbol.StartsWith(prefix + "NativeWorkCompletionClockPatch.Install(", StringComparison.Ordinal)).ToArray();
        SyncEntry[] dispatch = catalog.Entries.Where(entry => entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.FullyQualifiedSymbol.StartsWith(prefix + "NativeBucketDispatchPatch.Install(", StringComparison.Ordinal)).ToArray();
        SyncEntry[] breath = catalog.Entries.Where(entry => entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.FullyQualifiedSymbol.StartsWith(prefix + "NativeBreathRecoveryClockPatch.Install(", StringComparison.Ordinal)).ToArray();
        SyncEntry[] carry = catalog.Entries.Where(entry => entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.FullyQualifiedSymbol.StartsWith(prefix + "NativeCarriedTrackerClockPatch.Install(", StringComparison.Ordinal)).ToArray();
        SyncEntry[] serialization = catalog.Entries.Where(entry => entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.FullyQualifiedSymbol.StartsWith(prefix + "NativeSerializationTemperatureCachePatch.Install(", StringComparison.Ordinal)).ToArray();
        Equal(1, serialization.Length);
        EqualSequence(new[] { "KSerialization.SerializationTemplate.SerializeData(object, System.IO.BinaryWriter)" },
            serialization.Select(entry => entry.ResolvedTargetSignature));
        SyncEntry[] thermal = catalog.Entries.Where(entry => entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.FullyQualifiedSymbol.StartsWith("ONI_Together.Multiplayer.GameBridge.Native.Simulation.NativeThermalObjectObservation.Install(", StringComparison.Ordinal)).ToArray();
        Equal(4, thermal.Length);
        EqualSequence(new[] { "PrimaryElement.OnSpawn()", "PrimaryElement.OnCleanUp()",
            "Sim.HandleMessage(SimMessageHashes, int, byte[])", "SimTemperatureTransfer.ClearInstanceMap()" }.Order(StringComparer.Ordinal),
            thermal.Select(entry => entry.ResolvedTargetSignature).Order(StringComparer.Ordinal));
        SyncEntry[] enabled = catalog.Entries.Where(entry => entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.FullyQualifiedSymbol.StartsWith(prefix + "NativeBuildingEnabledPolicyApi.Install(", StringComparison.Ordinal)).ToArray();
        Equal(2, enabled.Length);
        EqualSequence(new[] { "BuildingEnabledButton.OnMenuToggle()", "BuildingEnabledButton.OnSpawn()" }.Order(StringComparer.Ordinal),
            enabled.Select(entry => entry.ResolvedTargetSignature).Order(StringComparer.Ordinal));
        SyncEntry[] assignment = catalog.Entries.Where(entry => entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.FullyQualifiedSymbol.StartsWith(prefix + "NativeAssignmentProposalIngress.Install(", StringComparison.Ordinal)).ToArray();
        Equal(4, assignment.Length);
        EqualSequence(new[] {
            "AssignableSideScreen.ChangeAssignment(IAssignableIdentity)",
            "Assignable.Assign(IAssignableIdentity)",
            "Assignable.Assign(IAssignableIdentity, AssignableSlotInstance)",
            "Assignable.Unassign()"
        }.Order(StringComparer.Ordinal), assignment.Select(entry => entry.ResolvedTargetSignature).Order(StringComparer.Ordinal));
        foreach (SyncEntry entry in assignment)
        {
            Equal(SyncEntryStatus.Active, entry.Status);
            EqualSequence(AllVariants.Select(variant => variant.Key).Order(StringComparer.Ordinal),
                entry.Variants.Select(variant => variant.Key).Order(StringComparer.Ordinal));
        }
        SyncEntry[] filterDock = catalog.Entries.Where(entry => entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.FullyQualifiedSymbol.StartsWith(prefix + "NativeFilterDockProposalIngress.Install(", StringComparison.Ordinal)).ToArray();
        Equal(7, filterDock.Length);
        EqualSequence(new[] {
            "FilterSideScreen.ItemRowClicked(SingleItemSelectionRow) | SingleItemSelectionSideScreenBase.ItemRowClicked(SingleItemSelectionRow)",
            "Filterable.SelectedTag.set",
            "SuitLockerSideScreen.<SetTarget>b__11_0()",
            "SuitLockerSideScreen.<SetTarget>b__11_1()",
            "SuitLockerSideScreen.<SetTarget>b__11_2()",
            "SuitLocker.ConfigRequestSuit()",
            "SuitLocker.ConfigNoSuit()"
        }.Order(StringComparer.Ordinal), filterDock.Select(entry => entry.ResolvedTargetSignature).Order(StringComparer.Ordinal));
        foreach (SyncEntry entry in filterDock)
        {
            Equal(SyncEntryStatus.Active, entry.Status);
            EqualSequence(AllVariants.Select(variant => variant.Key).Order(StringComparer.Ordinal),
                entry.Variants.Select(variant => variant.Key).Order(StringComparer.Ordinal));
        }
        Equal(6, carry.Length);
        EqualSequence(new[] { "KBatchedAnimTracker.Start()", "KBatchedAnimTracker.SetAnimControllers(KBatchedAnimController, KBatchedAnimController)",
            "KBatchedAnimTracker.OnDestroy()", "KBatchedAnimTracker.LateUpdate()", "MinionBrain.AddAnimTracker(UnityEngine.GameObject)", "MinionBrain.RemoveTracker(UnityEngine.GameObject)" }.Order(StringComparer.Ordinal),
            carry.Select(entry => entry.ResolvedTargetSignature).Order(StringComparer.Ordinal));
        Equal(1, breath.Length);
        EqualSequence(new[] { "BreathMonitor.InitializeStates(out StateMachine.BaseState)" },
            breath.Select(entry => entry.ResolvedTargetSignature));
        Equal(2, work.Length);
        Equal(3, dispatch.Length);
        EqualSequence(new[] { "StandardWorker.StartPlayingPostAnim()", "StandardWorker.Work(float)" },
            work.Select(entry => entry.ResolvedTargetSignature).Order(StringComparer.Ordinal));
        EqualSequence(new[] { "SimAndRenderScheduler.Reset()", "StateMachineManager.Clear()",
            "StateMachineUpdater.BucketGroup.AdvanceOneSubTick(float)" }.Order(StringComparer.Ordinal),
            dispatch.Select(entry => entry.ResolvedTargetSignature).Order(StringComparer.Ordinal));
        foreach (SyncEntry entry in work.Concat(dispatch).Concat(breath).Concat(carry))
        {
            Equal(SyncEntryStatus.Active, entry.Status);
            EqualSequence(AllVariants.Select(variant => variant.Key).Order(StringComparer.Ordinal),
                entry.Variants.Select(variant => variant.Key).Order(StringComparer.Ordinal));
        }
    }

    private static void VerifyMechanismObserverHooks(SyncEntry[] hooks)
    {
        SyncEntry[] Of(string type) => hooks.Where(hook => hook.FullyQualifiedSymbol.StartsWith(
            "ONI_Together.DebugTools.AgentControl." + type + ".", StringComparison.Ordinal)).ToArray();
        SyncEntry[] native = Of("AgentNativeConsumerTrace");
        Equal(3, native.Length);
        EqualSequence(new[] { "Sim.Start()", "SimMessages.NewGameFrame(float, System.Collections.Generic.List<Game.SimActiveRegion>)", "SimTemperatureTransfer.OnSimRegistered(int)" }.Order(StringComparer.Ordinal),
            native.Select(hook => hook.ResolvedTargetSignature).Order(StringComparer.Ordinal));
        True(native.All(hook => hook.Variants.All(variant => variant.Configuration == "Debug"
            && variant.Symbols.Contains("OS_MAC") && !variant.Symbols.Contains("OS_WINDOWS"))),
            "native consumer observer escaped its verified Debug macOS ABI");
        SyncEntry[] work = Of("AgentWorkTransitionTrace");
        Equal(1, work.Length);
        EqualSequence(new[] {
            "StandardWorker.Work(float)", "StandardWorker.StartWork(WorkerBase.StartWorkInfo)",
            "StandardWorker.StopWork()", "StandardWorker.CompleteWork()", "StandardWorker.StartPlayingPostAnim()",
            "StandardWorker.OnChoreInterrupt(object)", "Workable.WorkTick(WorkerBase, float)",
            "StandardChoreBase.End(string)", "Diggable.OnSolidChanged(object)",
            "KBatchedAnimController.TriggerStop()", "Navigator.AdvancePath(bool)"
        }.Order(StringComparer.Ordinal), work[0].ResolvedTargetSignature.Split(" | ").Order(StringComparer.Ordinal));
        SyncEntry[] thermal = Of("AgentThermalRegulatorTrace");
        Equal(2, thermal.Length);
        EqualSequence(new[] {
            "WarmBlooded.WarmingRegulator(WarmBlooded.StatesInstance, float)",
            "WarmBlooded.CoolingRegulator(WarmBlooded.StatesInstance, float)",
            "CreatureSimTemperatureTransfer.Sim200ms(float)"
        }.Order(StringComparer.Ordinal), thermal.SelectMany(hook => hook.ResolvedTargetSignature.Split(" | ")).Order(StringComparer.Ordinal));
        foreach (SyncEntry hook in work.Concat(thermal))
            EqualSequence(AllVariants.Where(variant => variant.Configuration == "Debug").Select(variant => variant.Key).Order(StringComparer.Ordinal),
                hook.Variants.Select(variant => variant.Key).Order(StringComparer.Ordinal));
    }

    private static void VerifyDebugCellWatchHook(SyncCatalogScan catalog)
    {
        SyncEntry[] debugHooks = catalog.Entries.Where(entry =>
            entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.Variants.All(variant => variant.Configuration == "Debug")).ToArray();
        // Dynamic message targets are verified against all actual game method
        // bodies by DesyncMessagesRegressionTests, not by counting this loop's
        // one source call site as if it were one installed runtime method.
        True(debugHooks.Any(hook => hook.FullyQualifiedSymbol.Contains(
                "AgentDesyncMessages", StringComparison.Ordinal)),
            "missing Debug-only desync message observation hook");
        True(debugHooks.All(hook => hook.FullyQualifiedSymbol.Contains("AgentCellSampleWatch", StringComparison.Ordinal)
                || hook.FullyQualifiedSymbol.Contains("AgentNativeFrameTrace", StringComparison.Ordinal)
                || hook.FullyQualifiedSymbol.Contains("AgentSolidWriteTrace", StringComparison.Ordinal)
                || hook.FullyQualifiedSymbol.Contains("AgentThermalProbe", StringComparison.Ordinal)
                || hook.FullyQualifiedSymbol.Contains("AgentDesyncCaptureHooks", StringComparison.Ordinal)
                || hook.FullyQualifiedSymbol.Contains("AgentDesyncMessages", StringComparison.Ordinal)
                || hook.FullyQualifiedSymbol.Contains("AgentNativeConsumerTrace", StringComparison.Ordinal)
                || hook.FullyQualifiedSymbol.Contains("AgentWorkTransitionTrace", StringComparison.Ordinal)
                || hook.FullyQualifiedSymbol.Contains("AgentThermalRegulatorTrace", StringComparison.Ordinal)
                || IsExactChunkIdentityObserver(hook) || IsExactNavigationObserver(hook) || IsExactThermalSubmissionObserver(hook) || IsExactThermalWriterObserver(hook)),
            "unexpected Debug-only Harmony hook: " + string.Join(", ", debugHooks.Select(hook => hook.FullyQualifiedSymbol)));
        SyncEntry[] writers = debugHooks.Where(IsExactThermalWriterObserver).ToArray();
        Equal(4, writers.Length);
        foreach (SyncEntry writer in writers)
        {
            True(!IsExactThermalWriterObserver(writer with { FullyQualifiedSymbol = writer.FullyQualifiedSymbol.Replace("AgentThermalWriterTrace", "UnknownWriterTrace", StringComparison.Ordinal) })
                && !IsExactThermalWriterObserver(writer with { ResolvedTargetSignature = "" })
                && !IsExactThermalWriterObserver(writer with { Variants = Array.Empty<SyncBuildVariant>() })
                && !IsExactThermalWriterObserver(writer with { Variants = new[] { Variant("Release", "OS_MAC", "OS_MAC") } }),
                "writer observer allowed unknown owner/target, empty or Release variants");
            EqualSequence(AllVariants.Where(variant => variant.Configuration == "Debug").Select(variant => variant.Key).Order(StringComparer.Ordinal),
                writer.Variants.Select(variant => variant.Key).Order(StringComparer.Ordinal));
        }
        SyncEntry thermal = debugHooks.Single(IsExactThermalSubmissionObserver);
        True(!IsExactThermalSubmissionObserver(thermal with { FullyQualifiedSymbol = thermal.FullyQualifiedSymbol.Replace("AgentThermalSubmissionTrace", "UnknownThermalSubmissionTrace", StringComparison.Ordinal) })
            && !IsExactThermalSubmissionObserver(thermal with { ResolvedTargetSignature = "StructureTemperatureComponents.UpdateSimState(StructureTemperaturePayload)" })
            && !IsExactThermalSubmissionObserver(thermal with { ResolvedTargetSignature = "" })
            && !IsExactThermalSubmissionObserver(thermal with { Variants = Array.Empty<SyncBuildVariant>() })
            && !IsExactThermalSubmissionObserver(thermal with { Variants = new[] { Variant("Release", "OS_MAC", "OS_MAC") } }),
            "thermal observer allowed unknown owner/target, empty or Release variant");
        EqualSequence(AllVariants.Where(variant => variant.Configuration == "Debug").Select(variant => variant.Key).Order(StringComparer.Ordinal),
            thermal.Variants.Select(variant => variant.Key).Order(StringComparer.Ordinal));
        SyncEntry chunkObserver = debugHooks.Single(IsExactChunkIdentityObserver);
        SyncEntry[] navigation = debugHooks.Where(IsExactNavigationObserver).ToArray();
        Equal(5, navigation.Length);
        foreach (SyncEntry hook in navigation)
        {
            EqualSequence(AllVariants.Where(variant => variant.Configuration == "Debug").Select(variant => variant.Key).Order(StringComparer.Ordinal),
                hook.Variants.Select(variant => variant.Key).Order(StringComparer.Ordinal));
            True(!IsExactNavigationObserver(hook with { FullyQualifiedSymbol = hook.FullyQualifiedSymbol.Replace("AgentNavigationDecisionTrace", "UnknownNavigationTrace", StringComparison.Ordinal) })
                && !IsExactNavigationObserver(hook with { ResolvedTargetSignature = "" })
                && !IsExactNavigationObserver(hook with { ResolvedTargetSignature = "Navigator.ValidatePath(PathFinder.Path, bool)" })
                && !IsExactNavigationObserver(hook with { Variants = Array.Empty<SyncBuildVariant>() })
                && !IsExactNavigationObserver(hook with { Variants = new[] { Variant("Release", "OS_MAC", "OS_MAC") } }),
                "navigation observer accepted unknown owner/target/Release/empty shape");
        }
        EqualSequence(NavigationTargets.Order(StringComparer.Ordinal), navigation.Select(entry => entry.ResolvedTargetSignature).Order(StringComparer.Ordinal));
        EqualSequence(AllVariants.Where(variant => variant.Configuration == "Debug").Select(variant => variant.Key).Order(StringComparer.Ordinal),
            chunkObserver.Variants.Select(variant => variant.Key).Order(StringComparer.Ordinal));
        True(!IsExactChunkIdentityObserver(chunkObserver with { FullyQualifiedSymbol = chunkObserver.FullyQualifiedSymbol.Replace("AgentElementChunkIdentity", "AgentElementChunkIdentityUnknown", StringComparison.Ordinal) }),
            "unknown Debug observer accepted through a partial name");
        True(!IsExactChunkIdentityObserver(chunkObserver with { ResolvedTargetSignature = "CellChangeMonitor.RenderEveryTick()" })
            && !IsExactChunkIdentityObserver(chunkObserver with { ResolvedTargetSignature = "" }),
            "chunk observer allowed an unexpected or unresolved target");
        True(!IsExactChunkIdentityObserver(chunkObserver with { Variants = new[] { Variant("Release", "OS_MAC", "OS_MAC") } })
            && !IsExactChunkIdentityObserver(chunkObserver with { Variants = Array.Empty<SyncBuildVariant>() }),
            "chunk observer allowed Release or empty variants");
        foreach (string method in new[] { "BeginSimEveryTick", "CompleteSimEveryTick", "AbortSimEveryTick", "Write" })
            True(debugHooks.Any(hook => hook.FullyQualifiedSymbol.Contains("AgentDesyncCaptureHooks", StringComparison.Ordinal)
                && hook.ResolvedTargetSignature?.Contains(method, StringComparison.Ordinal) == true),
                "missing typed recorder hook: " + method);
        VerifyMechanismObserverHooks(debugHooks);
        debugHooks = debugHooks.Where(hook => !hook.FullyQualifiedSymbol.Contains("AgentNativeConsumerTrace", StringComparison.Ordinal)
            && !hook.FullyQualifiedSymbol.Contains("AgentWorkTransitionTrace", StringComparison.Ordinal)
            && !hook.FullyQualifiedSymbol.Contains("AgentThermalRegulatorTrace", StringComparison.Ordinal)
            && !hook.FullyQualifiedSymbol.Contains(
            "AgentDesyncMessages", StringComparison.Ordinal) && !hook.FullyQualifiedSymbol.Contains(
            "AgentDesyncCaptureHooks", StringComparison.Ordinal)).ToArray();
        Equal(20, debugHooks.Length);
        foreach (var target in new[] { ("StateHashCollector", "Collect", 1),
                     ("SimMessages", "NewGameFrame", 1), ("Sim", "HandleMessage", 2),
                     ("GameClock", "Sim33ms", 1), ("SimMessages", "ModifyCell", 1),
                     ("SimMessages", "Dig", 1), ("SimTemperatureTransfer", "OnSimRegistered", 1),
                     ("SimTemperatureTransfer", "ClearInstanceMap", 1), ("CellChangeMonitor", "MarkDirty", 1) })
            Equal(target.Item3, debugHooks.Count(hook =>
                hook.ResolvedTargetSignature.Contains(target.Item1, StringComparison.Ordinal)
                && hook.ResolvedTargetSignature.Contains(target.Item2, StringComparison.Ordinal)));
    }

    private static bool IsExactThermalWriterObserver(SyncEntry entry)
        => entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.FullyQualifiedSymbol == "ONI_Together.DebugTools.AgentControl.AgentThermalWriterTrace.Install(HarmonyLib.Harmony)"
            && new[] {
                "StructureTemperatureComponents.OnActiveChanged(HandleVector<int>.Handle)",
                "StructureTemperatureComponents.OnSetTemperature(PrimaryElement, float)",
                "PrimaryElement.OnSerializing()",
                "KSplitCompactedVector<StructureTemperatureHeader, StructureTemperaturePayload>.GetData(HandleVector<int>.Handle, out StructureTemperatureHeader, out StructureTemperaturePayload)"
            }.Contains(entry.ResolvedTargetSignature, StringComparer.Ordinal)
            && entry.Variants.Count > 0 && entry.Variants.All(variant => variant.Configuration == "Debug");

    private static bool IsExactThermalSubmissionObserver(SyncEntry entry)
        => entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.FullyQualifiedSymbol == "ONI_Together.DebugTools.AgentControl.AgentThermalSubmissionTrace.Install(HarmonyLib.Harmony)"
            && entry.ResolvedTargetSignature == "StructureTemperatureComponents.UpdateSimState(ref StructureTemperaturePayload)"
            && entry.Variants.Count > 0 && entry.Variants.All(variant => variant.Configuration == "Debug");

    private static bool IsExactChunkIdentityObserver(SyncEntry entry)
        => entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.FullyQualifiedSymbol == "ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.Install(HarmonyLib.Harmony)"
            && entry.ResolvedTargetSignature == "CellChangeMonitor.MarkDirty(UnityEngine.Transform)"
            && entry.Variants.Count > 0
            && entry.Variants.All(variant => variant.Configuration == "Debug");

    private static readonly string[] NavigationTargets = {
        "NavTactic.GetCellPreferences(int, CellOffset[], Navigator)", "Navigator.SetReservedCell(int)",
        "Navigator.GetNavigationCost(int)", "Navigator.CanReach(int)", "Navigator.ValidatePath(ref PathFinder.Path, out bool)" };
    private static bool IsExactNavigationObserver(SyncEntry entry)
        => entry.Kind == SyncEntryKind.HarmonyPatch
            && entry.FullyQualifiedSymbol == "ONI_Together.DebugTools.AgentControl.AgentNavigationDecisionTrace.Install(HarmonyLib.Harmony)"
            && NavigationTargets.Contains(entry.ResolvedTargetSignature, StringComparer.Ordinal)
            && entry.Variants.Count > 0 && entry.Variants.All(variant => variant.Configuration == "Debug");

    private static SyncCatalogCommandOptions Options(
        string projectPath, string inventoryPath, string? coveragePath = null)
    {
        return new SyncCatalogCommandOptions
        {
            ProjectPath = projectPath,
            Variants = AllVariants,
            InventoryPath = inventoryPath,
            CoveragePath = coveragePath,
            GlobalProperties = new Dictionary<string, string>(),
            KnownTestIds = new HashSet<string>(["headless:catalog-command"]),
            KnownScenarioIds = new HashSet<string>(["catalog-fixture"])
        };
    }

    private static string CoverageJson(
        SyncCatalogScan catalog, string testId, string inventoryDigest)
    {
        var entries = catalog.Entries.Select(entry => new
        {
            id = entry.Id,
            domain = "catalog-fixture",
            testIds = new[] { testId },
            negativeTestIds = Array.Empty<string>(),
            scenarioIds = new[] { "catalog-fixture" },
            variants = entry.Variants.Select(variant => variant.Key)
                .Order(StringComparer.Ordinal).ToArray(),
            status = entry.Status.ToString()
        });
        return JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            inventoryDigest,
            entries,
        });
    }

    private static string WriteProject(string root, string project, string source)
    {
        string projectPath = Path.Combine(root, "Fixture.csproj");
        File.WriteAllText(projectPath, project);
        File.WriteAllText(Path.Combine(root, "Fixture.cs"), source);
        return projectPath;
    }

    private static SyncBuildVariant Variant(
        string configuration, string platform, params string[] symbols)
    {
        return new SyncBuildVariant(configuration, platform,
            new HashSet<string>(symbols, StringComparer.Ordinal));
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            DirectoryInfo? directory = new(start);
            while (directory is not null)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "Shared")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "ONI_Together")))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }
        throw new InvalidOperationException("ONI_Together repository root was not found");
    }

    private static void ExpectThrows(Action action, string message)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private static void True(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"expected {expected}, actual {actual}");
    }

    private static void EqualSequence<T>(IEnumerable<T> expected, IEnumerable<T> actual)
    {
        if (!expected.SequenceEqual(actual))
            throw new InvalidOperationException(
                $"expected [{string.Join(", ", expected)}], actual [{string.Join(", ", actual)}]");
    }
}
