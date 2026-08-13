namespace ONI_Together.HeadlessTests;

internal static partial class Program
{
    private static readonly string RepositoryRoot = FindRepositoryRoot();
    public static int Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "fault-debug-only",
                StringComparison.OrdinalIgnoreCase))
            return FaultDebugOnlyAssemblyTests.Run(args.Skip(1).ToArray());

        if (args.Length > 0 && string.Equals(args[0], "catalog",
                StringComparison.OrdinalIgnoreCase))
            return SyncCatalogCli.Run(args, Console.Out, Console.Error);

        if (args.Length > 0 && string.Equals(args[0],
                "actual-oni-catalog-audit-red",
                StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                ProductionCatalogCommandTests.ActualOniProjectCatalogAudit();
                Console.WriteLine("PASS actual ONI catalog audit");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("FAIL actual ONI catalog audit: " + error);
                return 1;
            }
        }

        if (args.Length > 0 && string.Equals(args[0],
                "save-artifact-catalog-dlc-regression-red",
                StringComparison.OrdinalIgnoreCase))
            return SaveArtifactCatalogRegressionTests.RunCli(args.Skip(1).ToArray());

        if (args.Length > 0 && string.Equals(args[0], "execution-probe-red",
                StringComparison.OrdinalIgnoreCase))
            return SyncExecutionProbeRedSuite.Run();

        if (args.Length > 0 && string.Equals(args[0], "actual-unit-probe-red",
                StringComparison.OrdinalIgnoreCase))
            return SyncActualUnitTestExecutionRedSuite.Run();

        if (args.Length > 0 && string.Equals(args[0], "actual-unit-batch-red",
                StringComparison.OrdinalIgnoreCase))
            return ActualDebugUnitTestBatchRunnerRedSuite.Run();

        if (args.Length > 0 && string.Equals(args[0], "actual-unit-skip-metadata",
                StringComparison.OrdinalIgnoreCase))
            return ActualDebugUnitTestSkipMetadataContractSuite.Run();

        if (args.Length > 0 && string.Equals(args[0],
                "actual-unit-coverage-digest-red",
                StringComparison.OrdinalIgnoreCase))
            return ActualDebugUnitTestCoverageDigestContractSuite.Run();

        if (args.Length > 0 && string.Equals(args[0], "coverage-migrate-red",
                StringComparison.OrdinalIgnoreCase))
            return SyncCoverageManifestMigratorRedSuite.Run();

        if (args.Length > 0 && string.Equals(args[0], "coverage-migrate",
                StringComparison.OrdinalIgnoreCase))
            return new SyncCoverageManifestMigrator().RunCli(
                args, Console.Out, Console.Error);

        if (args.Length > 0 && string.Equals(args[0], "actual-unit-export",
                StringComparison.OrdinalIgnoreCase))
            return new ActualDebugUnitTestExporter().RunCli(
                args, Console.Out, Console.Error);

        if (args.Length > 0 && string.Equals(args[0],
                ActualDebugUnitTestExecutionCommands.Preflight,
                StringComparison.OrdinalIgnoreCase))
            return new ActualDebugUnitTestPreflight().RunCli(
                args, Console.Out, Console.Error);

        if (args.Length > 0 && string.Equals(args[0],
                ActualDebugUnitTestExecutionCommands.BatchOnce,
                StringComparison.OrdinalIgnoreCase))
            return new ActualDebugUnitTestBatchOnce().RunCli(
                args, Console.Out, Console.Error);

        if (args.Length > 0 && string.Equals(args[0],
                ActualDebugUnitTestExecutionCommands.BatchMilestone,
                StringComparison.OrdinalIgnoreCase))
            return new ActualDebugUnitTestBatchMilestone().RunCli(
                args, Console.Out, Console.Error);

        if (args.Length > 0 && string.Equals(args[0], "release-audit",
                StringComparison.OrdinalIgnoreCase))
            return ReleaseAssemblyAudit.RunCli(
                args, Console.Out, Console.Error);

        if (args.Length > 0 && string.Equals(args[0],
                "actual-oni-catalog-status-red",
                StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                SyncCatalogClassificationTests.ActualOniCatalogStatusClassification();
                Console.WriteLine("PASS actual ONI catalog status classification");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(
                    "FAIL actual ONI catalog status classification: " + error);
                return 1;
            }
        }

        if (args.Length > 0 && string.Equals(args[0],
                "client-pending-tick-no-rearm-red",
                StringComparison.OrdinalIgnoreCase))
            return ClientPendingTickNoRearmTests.RunCli();

        if (args.Length > 0 && string.Equals(
                args[0], "release-audit-fixture",
                StringComparison.OrdinalIgnoreCase))
            return ReleaseAssemblyAuditFixtureTests.Run(
                args, Console.Out, Console.Error);

        if (args.Length > 0 && string.Equals(args[0], "tick-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return TickLifecycleContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "state-hash-observation-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return StateHashObservationContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "native-simulation-lease-cleanup-red",
                StringComparison.OrdinalIgnoreCase))
            return NativeSimulationLeaseCleanupTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "client-checkpoint-session-regressions-red",
                StringComparison.OrdinalIgnoreCase))
            return ClientCheckpointSessionRegressionTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0], "journal-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return JournalContractTests.RunCli();

        if (args.Length > 0 && string.Equals(
                args[0], "client-snapshot-tail-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return ClientSnapshotTailContractTests.RunCli();

        if (args.Length > 0 && string.Equals(
                args[0], "client-session-owner-closure-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return ClientSessionOwnerClosureContractTests.RunCli();

        if (args.Length > 0 && string.Equals(
                args[0], "client-session-activation-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return ClientSessionActivationContractTests.RunCli();

        if (args.Length > 0 && string.Equals(
                args[0], "client-applied-checkpoint-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return ClientAppliedCheckpointContractTests.RunCli();

        if (args.Length > 0 && string.Equals(
                args[0], "client-checkpoint-store-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return ClientAppliedCheckpointContractTests.RunStoreContractCli();

        if (args.Length > 0 && string.Equals(
                args[0], "client-restore-execution-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return ClientRestoreExecutionContractTests.RunCli();

        if (args.Length > 0 && string.Equals(
                args[0], "client-native-world-rebind-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return ClientNativeWorldRebindContractTests.RunCli();

        if (args.Length > 0 && string.Equals(
                args[0], "admission-mode-restore-plan-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return D22AdmissionRestoreContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "generation-assembly-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return GenerationAssemblyCompositionContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "generation-command-plane-transport-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return GenerationCommandPlaneTransportContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "native-layout-manifest-contract-red",
                StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                ProductionContractTests.NativeLayoutManifestTransitionAndSchemaFailClosed();
                Console.WriteLine("PASS native layout manifest contract");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(
                    "FAIL native layout manifest contract: " + error);
                return 1;
            }
        }

        if (args.Length > 0 && string.Equals(args[0],
                "host-genesis-completion-migration-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return HostGenesisCompletionMigrationContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "unique-world-load-lifecycle-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return UniqueWorldLoadLifecycleContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "session-activation-owner-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return SessionActivationOwnerContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "host-debug-root-cause-regression-red",
                StringComparison.OrdinalIgnoreCase))
            return HostDebugRootCauseRegressionTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "host-admission-readiness-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return HostAdmissionReadinessContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "host-canonical-bootstrap-tick-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return HostCanonicalBootstrapTickContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "host-canonical-control-binding-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return HostCanonicalControlBindingContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "host-activation-commit-pump-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return HostActivationCommitPumpContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "transport-pump-outcome-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return TransportPumpOutcomeContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "steam-transport-fault-details-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return SteamTransportFaultDetailsContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "steam-ingress-terminal-cause-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return SteamIngressTerminalCauseContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "steam-ingress-exception-cause-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return SteamIngressExceptionCauseContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "steam-client-admission-promotion-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return SteamClientAdmissionPromotionContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "steam-cross-transport-lease-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return SteamCrossTransportLeaseContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "steam-pre-generation-admission-ingress-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return SteamPreGenerationAdmissionIngressContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "steam-lobby-ui-flow-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return SteamLobbyUiFlowContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "rwmt-snapshot-transfer-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return RwmtSnapshotTransferContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "steam-snapshot-fragmentation-red",
                StringComparison.OrdinalIgnoreCase))
            return SteamSnapshotFragmentationTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "debug-session-action-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return DebugSessionActionContractTests.RunCli();



        if (args.Length > 0 && string.Equals(args[0],
                "generation-publication-input-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return GenerationPublicationInputContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "generation-native-completion-logging-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return GenerationNativeCompletionLoggingContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "generation-native-plan-rearm-logging-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return GenerationNativePlanRearmLoggingContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "native-native-layout-live-graph-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return NativeLayoutLiveGraphContractTests.RunCli();
        if (args.Length > 0 && string.Equals(args[0],
                "native-sim-every-tick-debug-probe-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return NativeSimEveryTickDebugProbeContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "native-native-layout-runtime-regression-red",
                StringComparison.OrdinalIgnoreCase))
            return NativeLayoutRuntimeRegressionTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "generation-provider-closure-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return ProductionGenerationProviderClosureContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "entity-materializer-registry-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return EntityMaterializerRegistryContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "host-native-element-resource-lifecycle-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return HostNativeAuthorityContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "entity-lifecycle-command-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return EntityLifecycleCommandContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "entity-lifecycle-execution-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return EntityLifecycleExecutionContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "entity-lifecycle-owner-graph-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return EntityLifecycleOwnerGraphContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "generation-provider-root-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return GenerationProviderRootCompositionContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "generation-provider-root-wire-termination-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return GenerationProviderRootWireTerminationContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "generation-provider-composition-integration-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return GenerationProviderCompositionIntegrationContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "generation-provider-assembly-composition-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return GenerationProviderAssemblyCompositionContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "generation-provider-operational-owner-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return ProductionGenerationProviderOperationalOwnerContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "generation-operational-runtime",
                StringComparison.OrdinalIgnoreCase))
            return GenerationOperationalOwnerRuntimeTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "generation-random-owner-regression-red",
                StringComparison.OrdinalIgnoreCase))
            return GenerationOperationalOwnerRuntimeTests.RunRandomStateCli();

        if (args.Length > 0 && string.Equals(args[0],
                "generation-operational-owner-coordinator-runtime-red",
                StringComparison.OrdinalIgnoreCase))
            return GenerationOperationalOwnerCoordinatorRuntimeContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "native-native-layout-runtime-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return NativeLayoutRuntimeContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "native-native-ingress-patch-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return NativeIngressPatchContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "native-building-lifecycle-ingress-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return NativeBuildingLifecycleIngressContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "authority-delivery-receipt-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return AuthorityDeliveryReceiptContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "ready-claim-send-linearization-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return ReadyClaimSendLinearizationContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "retired-immigrant-rehydration-contract-red",
                StringComparison.OrdinalIgnoreCase))
        {
            ImmigrantRehydrationRngContractTests
                .RestoredOfferRehydrationCannotReachRandomGeneration();
            ImmigrantRehydrationRngContractTests
                .HarmonyReshufflePrefixesBindToInstalledTargetParameters();
            Console.WriteLine("PASS retired immigrant rehydration contract");
            return 0;
        }

        if (args.Length > 0 && string.Equals(args[0],
                "client-checkpoint-release-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return ClientCheckpointReleaseContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "client-scheduled-command-frontier-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return ClientScheduledCommandFrontierContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "world-entity-execution-lifecycle-contract-red",
                StringComparison.OrdinalIgnoreCase))
        {
            WorldEntityExecutionLifecycleContractTests
                .WorldEntityExecutionLifecycleIsFailClosed();
            Console.WriteLine(
                "PASS world entity execution lifecycle contract");
            return 0;
        }

        if (args.Length > 0 && string.Equals(args[0],
                "coverage-migrate-process-red",
                StringComparison.OrdinalIgnoreCase))
            return SyncCoverageMigrateProcessRedSuite.Run();

        if (args.Length > 0 && string.Equals(args[0],
                "tmp-conversion-regression-red",
                StringComparison.OrdinalIgnoreCase))
            return TmpConversionRegressionTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "multiplayer-localization-registration-red",
                StringComparison.OrdinalIgnoreCase))
            return MultiplayerLocalizationRegistrationTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "multiplayer-english-copy-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return MultiplayerEnglishCopyContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "finputfield-editable-wiring-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return FInputFieldEditableWiringContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "finputfield-converted-visual-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return FInputFieldConvertedVisualContractTests.RunCli();

        (string Name, Action Test)[] tests =
        [
            ("packet discovery follows runtime registration", PacketDiscoveryFollowsRuntime),
            ("packet structure errors are reported", PacketStructureErrorsAreReported),
            ("Harmony patches expose entrypoints", HarmonyPatchesExposeEntrypoints),
            ("production sync surface is structurally complete", ProductionSurfaceIsComplete),
            ("runtime registration excludes abstract packets", RegistrationExcludesAbstract),
            ("Personality precedes MinionIdentity.OnSpawn", PersonalityPrecedesOnSpawn),
            ("Flatulence runs on every peer except printing-pod previews", FlatulenceRunsOnEveryPeerExceptPreview),
            ("controller precedes SetMinion", ControllerPrecedesSetMinion),
            ("save artifact catalog and presentation boundary are fail closed",
                SaveArtifactCatalogContractTests
                    .CatalogAndPresentationBoundaryAreFailClosed),
            ("MainMenu and PauseScreen presentation entries are exact and fail closed",
                PresentationEntryContractTests
                    .MainMenuAndPauseEntriesAreExactAndFailClosed),
            ("TMP conversion regression preserves the captured owner after destroy",
                TmpConversionRegressionTests.RunDefault),
            ("multiplayer localization uses whole-assembly PLib registration",
                MultiplayerLocalizationRegistrationTests
                    .MultiplayerLocalizationUsesAssemblyRegistrationLifecycle),
            ("tick scheduler and client lifecycle ordering is fail closed", TickLifecycleContractTests.SchedulerAndClientLifecycleOrderingIsFailClosed),
            ("journal ordering and cut-tail boundary is fail closed", JournalContractTests.JournalPreviewRestoreAndPublicationAreFailClosed),
            ("client snapshot/tail pipeline is fail closed", ClientSnapshotTailContractTests.ClientSnapshotTailIsFailClosed),
            ("admission mode and restore plan are fail closed", D22AdmissionRestoreContractTests.AdmissionModeAndRestorePlanContractsAreFailClosed),
            ("client restore execution is fail closed", ClientRestoreExecutionContractTests.ClientRestoreExecutionIsFailClosed),
            ("Ready claim validation and send linearization are fail closed", ReadyClaimSendLinearizationContractTests.ExactAdmissionClaimValidationAndSendOrdering),
            ("Release excludes fault injection surface", FaultDebugOnlyAssemblyTests.ReleaseAssemblyExcludesFaultSurface),
            ("Debug excludes removed fault injection surface", FaultDebugOnlyAssemblyTests.DebugAssemblyExcludesFaultSurface),
            ("catalog finds method Harmony and dynamic patch", SyncCatalogTests.CatalogFindsMethodHarmonyAndDynamicPatch),
            ("catalog finds event subscribe and unsubscribe", SyncCatalogTests.CatalogFindsEventSubscribeAndUnsubscribe),
            ("catalog finds Trigger publisher", SyncCatalogTests.CatalogFindsTriggerPublisher),
            ("catalog links coroutine to IEnumerator", SyncCatalogTests.CatalogLinksCoroutineToIterator),
            ("catalog resolves generalized coroutine identity", SyncCoverageBlockerAdversarialTests.CoroutineIdentityResolvesDirectLocalAndAssignedForms),
            ("catalog finds state machine hooks", SyncCatalogTests.CatalogFindsStateMachineHooks),
            ("catalog tracks Debug Release and OS variants", SyncCatalogTests.CatalogTracksDebugReleaseAndOsVariants),
            ("catalog stable IDs ignore line numbers", SyncCatalogTests.CatalogStableIdsIgnoreLineNumbers),
            ("manifest accepts complete catalog mapping", SyncCatalogTests.ManifestAcceptsCompleteCatalogMapping),
            ("manifest rejects missing entry", SyncCatalogTests.ManifestRejectsMissingEntry),
            ("manifest rejects orphan entry", SyncCatalogTests.ManifestRejectsOrphanEntry),
            ("manifest rejects duplicate entry", SyncCatalogTests.ManifestRejectsDuplicateEntry),
            ("manifest rejects unknown test ID", SyncCatalogTests.ManifestRejectsUnknownTestId),
            ("manifest rejects unresolved active target", SyncCatalogTests.ManifestRejectsUnresolvedActiveTarget),
            ("manifest rejects undeclared variant", SyncCatalogTests.ManifestRejectsUndeclaredVariant),
            ("manifest requires negative execution for registered-disabled", SyncCatalogTests.ManifestRequiresNegativeExecutionForRegisteredDisabled),
            ("catalog evaluates eight build variants", SyncCatalogProjectTests.CatalogEvaluatesEightBuildVariants),
            ("MSBuild loader evaluates compile items and references", SyncCatalogProjectTests.MsBuildLoaderEvaluatesCompileItemsAndReferences),
            ("catalog includes full packet transport chain", SyncCatalogProjectTests.CatalogIncludesFullPacketTransportChain),
            ("inventory serialization is deterministic and complete", SyncCatalogProjectTests.InventorySerializationIsDeterministicAndComplete),
            ("coverage validator fails closed for execution and runtime layers", SyncCatalogProjectTests.CoverageValidatorFailsClosedForExecutionAndRuntimeLayers),
            ("repeated callsites have distinct stable IDs", SyncCatalogProjectTests.RepeatedCallsitesHaveDistinctStableIds),
            ("MSBuild loader isolates requested OS symbols", ProductionCatalogCommandTests.LoaderIsolatesRequestedOsSymbols),
            ("catalog command writes deterministic inventory and validates coverage", ProductionCatalogCommandTests.CatalogCommandWritesDeterministicInventoryAndValidatesCoverage),
            ("catalog command rejects coverage inventory digest mismatch", ProductionCatalogCommandTests.CatalogCommandRejectsCoverageInventoryDigestMismatch),
            ("catalog command rejects malformed and unresolved projects", ProductionCatalogCommandTests.CatalogCommandRejectsMalformedAndUnresolvedProjects),
            ("catalog CLI writes inventory and summaries", SyncCatalogCliTests.CatalogCliWritesInventory),
            ("catalog CLI rejects missing and unknown options", SyncCatalogCliTests.CatalogCliRejectsInvalidOptions),
            ("catalog CLI rejects missing project and game libs", SyncCatalogCliTests.CatalogCliRejectsMissingPaths),
            ("catalog CLI rejects invalid coverage", SyncCatalogCliTests.CatalogCliRejectsInvalidCoverage),
            ("actual ONI project catalog audit is fail closed", ProductionCatalogCommandTests.ActualOniProjectCatalogAudit),
            ("catalog classifies path ownership and status conflicts", SyncCatalogClassificationTests.CatalogClassifiesPathOwnership),
            ("registered-disabled status propagates to packet sends", SyncCatalogClassificationTests.RegisteredDisabledPropagatesToPacketSend),
            ("catalog records reflection packet registrations", SyncCatalogClassificationTests.CatalogRecordsReflectionPacketRegistrations),
            ("packet registration names do not match fingerprints", SyncCatalogClassificationTests.PacketRegistrationNamesAreExact),
            ("actual ONI catalog has complete status classification", SyncCatalogClassificationTests.ActualOniCatalogStatusClassification),
            ("skip-capable actual Debug UnitTests require explicit headless metadata", ActualDebugUnitTestSkipMetadataContractTests.Validate),
            ("coverage registry requires stable four-tier IDs", SyncCoverageExecutionReceiptTests.RegistryRequiresStableIdsForAllFourTiers),
            ("coverage registry rejects a missing tier", SyncCoverageExecutionReceiptTests.RegistryRejectsMissingExecutionTier),
            ("coverage receipt JSON is exact and fail closed", SyncCoverageExecutionReceiptTests.ReceiptJsonUsesExactFailClosedSchema),
            ("coverage receipt requires typed provenance fields", SyncExecutionReceiptProvenanceParityTests.ExactReceiptRequiresTypedProvenanceFields),
            ("coverage receipt rejects invalid provenance shapes", SyncExecutionReceiptProvenanceParityTests.ReceiptProvenanceRejectsInvalidPolarityAndWitnessShapes),
            ("type-only registration owner matches method owner", SyncExecutionReceiptProvenanceParityTests.TypeOnlyRegistrationOwnerMatchesMethodOwner),
            ("coverage receipt must execute mapped entry", SyncCoverageExecutionReceiptTests.GateRequiresMappedEntryInActualReceipt),
            ("coverage gate rejects unknown and duplicate receipts", SyncCoverageExecutionReceiptTests.GateRejectsUnknownAndDuplicateReceipts),
            ("coverage gate rejects digest scenario and tier drift", SyncCoverageExecutionReceiptTests.GateRejectsDigestScenarioAndTierDrift),
            ("unity-only mapping requires runtime artifact", SyncCoverageExecutionReceiptTests.UnityOnlyMappingRequiresRuntimeArtifact),
            ("registered-disabled mapping requires negative receipt", SyncCoverageExecutionReceiptTests.RegisteredDisabledRequiresNegativeReceipt),
            ("complete execution receipts satisfy coverage gate", SyncCoverageExecutionReceiptTests.CompleteExecutionReceiptsSatisfyGate),
            ("runtime probe records observed entry kinds", SyncExecutionProbeContractTests.RuntimeFixtureRecordsObservedEntryKinds),
            ("runtime probe distinguishes repeated callsites", SyncExecutionProbeContractTests.DuplicateCallsitesRemainDistinctAndUntriggeredStayAbsent),
            ("PDB identity is required for execution provenance", SyncExecutionProbeContractTests.PdbIdentityIsRequiredForExecutionProvenance),
            ("coroutine probe requires start and terminal observation", SyncExecutionProbeContractTests.CoroutineRequiresStartAndTerminalObservation),
            ("manual IDs cannot forge execution receipts", SyncExecutionProbeContractTests.ManualIdsAndStaticClaimsCannotForgeReceipt),
            ("registered-disabled probe proves registration without send", SyncExecutionProbeContractTests.RegisteredDisabledProvesRegistrationWithoutSend),
            ("registered-disabled absence requires same-owner registration", SyncExecutionProbeContractTests.RegisteredDisabledAbsenceRequiresSameOwnerRegistration),
            ("synthetic proof cannot authenticate another catalog origin", SyncCoverageBlockerAdversarialTests.SyntheticProofCannotAuthenticateAnotherCatalogOrigin),
            ("ingame and real artifacts verify log and result hashes", SyncExecutionArtifactContractTests.IngameAndRealArtifactsRequireAuthenticLogAndResultHashes),
            ("runtime artifact mutations fail closed", SyncExecutionArtifactContractTests.ArtifactMutationsFailClosed),
            ("coverage without root digest uses canonical parity hash", SyncCoverageAdversarialTests.CoverageWithoutRootDigestUsesCanonicalParityHash),
            ("synthetic coverage digest cannot override content", SyncCoverageAdversarialTests.SyntheticCoverageDigestCannotOverrideContent),
            ("missing coverage rows and orphan receipts fail", SyncCoverageAdversarialTests.MissingCoverageRowsAndKnownOrphanReceiptsFail),
            ("active positive proof cannot use negative mapping", SyncCoverageAdversarialTests.ActivePositiveProofCannotUseNegativeMapping),
            ("receipt binds to run and envelope digests", SyncCoverageAdversarialTests.ReceiptBindsToRunAndEnvelopeDigests),
            ("missing execution envelope fails closed", SyncCoverageAdversarialTests.MissingEnvelopeFailsClosed),
            ("mixed receipt runs fail closed", SyncCoverageAdversarialTests.MixedReceiptRunsFailClosed),
            ("runtime artifact binds controlled path and control flow", SyncCoverageAdversarialTests.RuntimeArtifactMustBindControlledPathAndControlFlow),
            ("runtime artifact rejects hash root and manual observe", SyncCoverageAdversarialTests.RuntimeArtifactRejectsHashRootAndManualObserve),
            ("Common/Syncing registries freeze and validate typed contracts",
                ProductionContractTests.CommonSyncRegistryFreezeAndTypedValidation),
            ("production registration sources are role-typed and provenance-bound",
                ProductionRegistrationSourceContractTests
                    .TypedSourcesFreezeWithProvenanceAndLifecycleSeparation),
            ("Common/Syncing patch registrations are typed and fail closed",
                SyncPatchRegistryContractTests.SyncPatchRegistryContractIsTypedAndFailClosed),
            ("native entity cleanup is fail closed and canonical",
                LifecycleCleanupContractTests.NativeCleanupIsFailClosedAndCanonical),
            ("client checkpoint release is explicit and fail closed",
                ClientCheckpointReleaseContractTests
                    .ClientCheckpointReleaseIsExplicitAndFailClosed),
            ("client scheduled command frontier is fail closed",
                () =>
                {
                    if (ClientScheduledCommandFrontierContractTests.RunCli() != 0)
                        throw new InvalidOperationException(
                            "client scheduled command frontier contract failed");
                }),
            ("entity reservations publish through lifecycle admission",
                EntityReservationLifecycleContractTests.ReservationsAreObservedByTheLifecycleRegistry),
            ("Native Harmony proposal ingress is bound to the frozen patch registry",
                () =>
                {
                    if (!SyncPatchRegistryIntegrationContractTests
                            .SyncPatchRegistryIntegrationIsWired(
                                RepositoryRoot,
                                out string failure))
                    {
                        throw new InvalidOperationException(failure);
                    }
                }),
            ("native layout contracts fail closed across schema and transitions",
                ProductionContractTests.NativeLayoutManifestTransitionAndSchemaFailClosed),
            ("production topology exposes structured terminal one-shot guards",
                ProductionContractTests.ProductionTopologyUsesStructuredTerminalOneShotGuards),
            ("generation assembly composition is typed and fail closed",
                GenerationAssemblyCompositionContractTests.GenerationAssemblyContractsAreFailClosed),
            ("generation command-plane and native transport contracts are fail closed",
                GenerationCommandPlaneTransportContractTests.GenerationCommandPlaneAndNativeTransportContractsAreFailClosed),
            ("generation publication and input seams are source-backed and fail closed",
                GenerationPublicationInputContractTests.GenerationPublicationInputContractsAreFailClosed),
            ("native live-graph layout contracts are fail closed",
                NativeLayoutLiveGraphContractTests.LiveGraphLayoutContractsAreFailClosed),
            ("native live-graph identity preserves mutable cursor separation",
                NativeLayoutRuntimeRegressionTests
                    .LiveGraphIdentityPreservesCursorSeparation),
            ("generation provider closure is typed and fail closed",
                ProductionGenerationProviderClosureContractTests.GenerationProviderClosureIsFailClosed),
            ("generation operational owners execute against production and installed ABI",
                () =>
                {
                    if (GenerationOperationalOwnerRuntimeTests.RunCli() != 0)
                        throw new InvalidOperationException(
                            "generation operational runtime tests failed");
                }),
            ("root composition blocks partial native generation provider assembly",
                GenerationProviderRootCompositionContractTests
                    .RootCompositionBlockersAreTypedAndFailClosed),
            ("native layout runtime is canonical and fail closed",
                NativeLayoutRuntimeContractTests
                    .RuntimeLayoutWiringIsCanonicalAndOneShot),
            ("native ingress patches use exact catalog targets",
                NativeIngressPatchContractTests.NativeIngressPatchWiringIsExact),
            ("Native building lifecycle ingress is exact and fail closed",
                NativeBuildingLifecycleIngressContractTests
                    .NativeBuildingLifecycleIngressIsFailClosed),
            ("world/entity execution and lifecycle restore are fail closed",
                WorldEntityExecutionLifecycleContractTests.WorldEntityExecutionLifecycleIsFailClosed),
            (" requires operational generation assembly before root publication",
                ClassMigrationContractTests.ProductionTopologyRequiresOperationalGenerationAssemblyBeforeRootPublication),
            (" fresh genesis uses exact native execution order",
                ClassMigrationContractTests.FreshGenesisUsesExactNativeExecutionPortInCutOrder),
            (" DLC planners retain proposal and commit constraints",
                ClassMigrationContractTests.DlcPlannerRetainsProposalAndCommitConstraints),
            (" Release markers include DebugTools",
                ClassMigrationContractTests.ReleaseForbiddenMarkersIncludeDebugTools),
        ];

        IEnumerable<(string Name, Action Test)> selected = tests;
        if (args.Length > 0)
        {
            if (args.Length != 2 || !string.Equals(
                    args[0], "--filter", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(args[1]))
            {
                Console.Error.WriteLine(
                    "Usage: ONI_Together.HeadlessTests [--filter <name-fragment>]");
                return 2;
            }
            selected = tests.Where(test => test.Name.Contains(
                args[1], StringComparison.OrdinalIgnoreCase));
        }
        (string Name, Action Test)[] selectedTests = selected.ToArray();
        if (selectedTests.Length == 0)
        {
            Console.Error.WriteLine(
                $"No headless tests matched filter '{args[1]}'.");
            return 2;
        }

        int failures = 0;
        foreach ((string name, Action test) in selectedTests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception error)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {name}: {error}");
            }
        }

        Console.WriteLine(
            $"{selectedTests.Length - failures}/{selectedTests.Length} passed");
        return failures == 0 ? 0 : 1;
    }

    private static void PacketDiscoveryFollowsRuntime()
    {
        var scan = SyncSurfaceScanner.ScanSources(
            new Dictionary<string, string> { ["Packets.cs"] = PacketFixture });
        string[] names = scan.Packets.Select(packet => packet.Name).Order().ToArray();

        EqualSequence(new[] { "DirectPacket", "IndirectPacket" }, names);
    }

    private static void PacketStructureErrorsAreReported()
    {
        var scan = SyncSurfaceScanner.ScanSources(
            new Dictionary<string, string> { ["BrokenPackets.cs"] = BrokenPacketFixture });

        True(scan.Errors.Any(error => error.Code == "conflicting_direction_markers" &&
            error.Subject == "ConflictPacket"), "missing conflict marker error");
        True(scan.Errors.Any(error => error.Code == "missing_packet_member" &&
            error.Subject == "MissingMemberPacket"), "missing packet member error");
        True(scan.Errors.Any(error => error.Code == "packet_not_constructible" &&
            error.Subject == "PrivateConstructorPacket"), "missing constructor error");
    }

    private static void HarmonyPatchesExposeEntrypoints()
    {
        var scan = SyncSurfaceScanner.ScanSources(
            new Dictionary<string, string> { ["Patches.cs"] = HarmonyFixture });

        Equal(3, scan.HarmonyPatches.Count);
        EqualSequence(new[] { "Prefix" }, scan.HarmonyPatches.Single(patch =>
            patch.Name == "PrefixPatch").Entrypoints);
        EqualSequence(new[] { "TargetMethod" }, scan.HarmonyPatches.Single(patch =>
            patch.Name == "TargetPatch").Entrypoints);
        True(scan.Errors.Any(error => error.Code == "harmony_patch_missing_entrypoint" &&
            error.Subject == "MissingEntrypointPatch"), "missing Harmony entrypoint error");
    }

    private static void ProductionSurfaceIsComplete()
    {
        var scan = SyncSurfaceScanner.ScanDirectory(RepositoryRoot);

        Console.WriteLine(
            $"INFO production packets={scan.Packets.Count} Harmony patches={scan.HarmonyPatches.Count}");
        True(scan.Packets.All(packet => packet.Direction is
                "host_to_clients"or "client_relay"or "bidirectional_direct"),
            "production packet registration contains an invalid direction");
        string[] missingEntrypoints = scan.HarmonyPatches
            .Where(patch => patch.Entrypoints.Count == 0)
            .Select(patch => patch.Name)
            .ToArray();
        True(missingEntrypoints.Length == 0,
            $"production Harmony patch has no executable entrypoint: {string.Join(", ", missingEntrypoints)}");
        Equal(0, scan.Errors.Count);
    }

    private static void RegistrationExcludesAbstract()
    {
        string helper = File.ReadAllText(Path.Combine(
            RepositoryRoot, "Shared/Helpers/PacketRegistrationHelper.cs"));

        True(SyncSurfaceScanner.RegistrationHelperExcludesAbstract(helper),
            "AutoRegisterPackets does not exclude abstract packet types");
    }

    private static void PersonalityPrecedesOnSpawn()
    {
        var trace = LifecycleSimulator.Run(
            LifecycleEvent.ActorCreated("preview", "MinionSelectPreview", "host"),
            LifecycleEvent.MinionIdentityOnSpawn("preview"),
            LifecycleEvent.PersonalityAssigned("preview", "Ada"));

        True(trace.Violations.Any(violation =>
                violation.Code == "personality_missing_at_minion_identity_on_spawn"),
            "missing personality lifecycle violation");
    }

    private static void FlatulenceRunsOnEveryPeerExceptPreview()
    {
        var trace = LifecycleSimulator.Run(
            LifecycleEvent.ActorCreated("preview", "MinionSelectPreview", "host"),
            LifecycleEvent.FlatulenceEmitRequested("preview"),
            LifecycleEvent.ActorCreated("host", "Minion", "host"),
            LifecycleEvent.FlatulenceEmitRequested("host"),
            LifecycleEvent.ActorCreated("client", "Minion", "client"),
            LifecycleEvent.FlatulenceEmitRequested("client"));

        EqualSequence(new[] { "host", "client" }, trace.EmittedActorIds);
    }

    private static void ControllerPrecedesSetMinion()
    {
        var trace = LifecycleSimulator.Run(
            LifecycleEvent.ActorCreated("container", "MinionSelectPreview", "host"),
            LifecycleEvent.SetMinion("container", "Ada"),
            LifecycleEvent.SetController("container"));

        True(trace.Violations.Any(violation =>
                violation.Code == "container_controller_missing_at_set_minion"),
            "missing controller lifecycle violation");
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
