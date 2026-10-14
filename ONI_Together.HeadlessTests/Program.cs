namespace ONI_Together.HeadlessTests;

internal static partial class Program
{
    private static readonly string RepositoryRoot = FindRepositoryRoot();
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "physical-grid-recovery")
            return PhysicalGridRecoveryRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "physical-grid-correction")
            return PhysicalGridCorrectionProtocolTests.RunCli();
        if (args.Length > 0 && args[0] == "physical-grid-benchmark")
            return PhysicalGridRecoveryRegressionTests.RunBenchmark();
        if (args.Length > 0 && args[0] == "same-session-resume-eligibility")
            return SameSessionResumeEligibilityTests.RunCli();
        if (args.Length > 0 && args[0] == "thermal-object-observation")
            return NativeThermalObjectObservationTests.RunCli();
        if (args.Length > 0 && args[0] == "native-oxygen-air-timer-regression")
            return NativeOxygenAirTimerRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-entity-preview-isolation-regression")
            return NativeEntityPreviewIsolationRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-biped-experience-clock-regression")
            return NativeBipedExperienceClockRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-building-enabled-policy-regression")
            return NativeBuildingEnabledPolicyRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-filter-dock-proposal-ingress-regression")
            return NativeFilterDockProposalIngressRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-assignment-proposal-ingress-regression")
            return NativeAssignmentProposalIngressRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-serialization-temperature-cache-regression")
            return NativeSerializationTemperatureCacheRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "thermal-writer-regression")
            return AgentThermalWriterRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-duplicant-policy-api-regression")
            return NativeDuplicantPolicyApiRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-fetch-pickup-order-regression")
            return NativeFetchPickupOrderRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "room-chat")
            return RoomChatContractTests.RunCli();
        if (args.Length > 0 && args[0] == "room-chat-presentation")
            return RoomChatPresentationTests.RunCli();
        if (args.Length > 0 && args[0] == "host-genesis-plant-admission-regression")
            return HostGenesisPlantAdmissionRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "agent-element-chunk-identity-regression")
            return AgentElementChunkIdentityRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "canonical-carried-tracker-clock-regression")
            return CanonicalCarriedTrackerClockRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-breath-recovery-clock-regression")
            return NativeBreathRecoveryClockRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "agent-navigation-decision-regression")
            return AgentNavigationDecisionRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "host-genesis-minion-admission-regression")
            return HostGenesisMinionAdmissionRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-uproot-proposal-ingress-regression")
            return NativeUprootProposalIngressRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-proposal-incarnation-regression")
            return NativeProposalIncarnationRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-terminal-world-barrier-regression")
            return NativeTerminalSimulationBarrierRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-fabricator-proposal-ingress-regression")
            return NativeFabricatorProposalIngressRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-receptacle-ingress-regression")
            return NativeReceptacleIngressRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-skill-mastery-ingress-regression")
            return NativeSkillMasteryIngressRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-duplicant-priority-ingress-regression")
            return NativeDuplicantPriorityIngressRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-world-proposal-ingress-regression")
            return NativeWorldProposalIngressRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "canonical-construction-identity-regression")
            return CanonicalConstructionIdentityRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "unkeyed-fall-speed")
            return CanonicalUnkeyedFallSpeedRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "minion-thermal-census-regression")
            return AgentMinionThermalCensusRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "canonical-utility-path-regression")
            return CanonicalUtilityPathRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "canonical-build-priority")
            return CanonicalBuildPriorityRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "release-logging-regression")
            return ReleaseLoggingRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "network-logging-regression")
            return NetworkLoggingRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "host-tick-pacing-regression")
            return HostTickPacingRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "journal-query-regression")
            return JournalQueryPerformanceTests.RunCli();
        if (args.Length > 0 && args[0] == "journal-query-benchmark")
            return JournalQueryBenchmarks.RunCli();
        if (args.Length > 0 && args[0] == "authority-encoding-performance")
            return AuthorityEncodingPerformanceTests.RunCli();
        if (args.Length > 0 && args[0] == "authority-encoding-benchmark")
            return AuthorityEncodingBenchmarks.RunCli();
        if (args.Length > 0 && args[0] == "native-sha256-regression")
            return MacNativeSha256RegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "immutable-payload-sharing-regression")
            return ImmutablePayloadSharingRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "immutable-payload-sharing-benchmark")
            return ImmutablePayloadSharingBenchmarks.RunCli();
        if (args.Length > 0 && args[0] == "player-presence-performance")
            return PlayerPresencePerformanceTests.RunCli();
        if (args.Length > 0 && args[0] == "player-presence-benchmark")
            return PlayerPresencePerformanceTests.RunBenchmarkCli();
        if (args.Length > 0 && args[0] == "native-wire-allocation-regression")
            return NativeWireAllocationRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "client-snapshot-material-failure-regression")
            return ClientSnapshotMaterialFailureRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "player-presence-contract")
            return PlayerPresenceContractTests.RunCli();
        if (args.Length > 0 && args[0] == "canonical-gameplay-pause-regression")
            return CanonicalGameplayPauseRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "session-loading-progress-regression")
            return SessionLoadingProgressRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "lifecycle-cleanup-regression")
            return CanonicalComponentLifecycleRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "harmony-nested-tool-execution-regression")
            return HarmonyNestedToolExecutionRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "bucket-dispatch-regression")
            return CanonicalBucketDispatchRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "canonical-entombed-item-regression")
            return CanonicalEntombedItemDispatchRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "canonical-ordered-due-queue-regression")
            return CanonicalOrderedDueQueueRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "canonical-sleep-wake-clock-regression")
            return CanonicalSleepWakeClockRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "work-completion-clock-regression")
            return CanonicalWorkCompletionClockRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "native-world-transient-regression")
            return NativeWorldTransientStateRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "steam-host-connection-cleanup-regression")
            return SteamHostConnectionCleanupRegressionTests.RunCli();
        if (args.Length > 0 && args[0] == "steam-callback-cleanup-regression")
            return SteamCallbackCleanupRegressionTests.RunCli();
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

        // The in-mod DebugTools/UnitTests tree and its UnitTestRegistry were
        // retired: they tested a packet plane that no longer exists, so 107 of
        // their 132 files could not compile against the shipped assembly. Every
        // command that loaded that tree by reflection went with it --
        // actual-unit-{probe,batch,skip-metadata,coverage-digest,export,
        // preflight,batch-once,batch-milestone}, coverage-migrate-red and
        // execution-probe-red. The coverage machinery they fed still stands on
        // its own fixtures and stays under the default run.

        if (args.Length > 0 && string.Equals(args[0], "coverage-migrate",
                StringComparison.OrdinalIgnoreCase))
            return new SyncCoverageManifestMigrator().RunCli(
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

        if (args.Length > 0 && string.Equals(args[0],
                "host-peer-tail-cursor-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return HostPeerTailCursorContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "join-catch-up-continuity-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return JoinCatchUpContinuityContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "wired-seam-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return WiredSeamContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "bucket-graph-settle-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return BucketGraphSettleContractTests.RunCli();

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
                "canonical-join-point-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return CanonicalJoinPointControlContractTests.RunCli();
        if (args.Length > 0 && string.Equals(args[0],
                "canonical-join-point-cut-stage-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return CanonicalJoinPointCutStageContractTests.RunCli();
        if (args.Length > 0 && string.Equals(args[0],
                "canonical-join-point-world-reload-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return CanonicalJoinPointWorldReloadContractTests.RunCli();
        if (args.Length > 0 && string.Equals(args[0],
                "client-canonical-control-sink-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return ClientCanonicalControlSinkContractTests.RunCli();
        if (args.Length > 0 && string.Equals(args[0],
                "canonical-reload-window-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return CanonicalReloadWindowContractTests.RunCli();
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
                "multiplayer-lobby-user-visible-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return MultiplayerLobbyUserVisibleContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "multiplayer-lobby-live-refresh-red",
                StringComparison.OrdinalIgnoreCase))
            return MultiplayerLobbyUserVisibleContractTests.RunLiveRefreshCli();

        if (args.Length > 0 && string.Equals(args[0],
                "authority-egress-disconnected-peer-red",
                StringComparison.OrdinalIgnoreCase))
            return AuthorityEgressDisconnectedPeerTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "harmony-patch-terminal-containment-red",
                StringComparison.OrdinalIgnoreCase))
            return HarmonyPatchTerminalContainmentTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "release-entry-point-hygiene-red",
                StringComparison.OrdinalIgnoreCase))
            return ReleaseEntryPointHygieneContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "native-ingress-installation-red",
                StringComparison.OrdinalIgnoreCase))
            return NativeIngressInstallationContractTests.RunCli();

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
                "multiplayer-localization-registration-red",
                StringComparison.OrdinalIgnoreCase))
            return MultiplayerLocalizationRegistrationTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "multiplayer-english-copy-contract-red",
                StringComparison.OrdinalIgnoreCase))
            return MultiplayerEnglishCopyContractTests.RunCli();

        if (args.Length > 0 && string.Equals(args[0],
                "configuration-retired-settings-red",
                StringComparison.OrdinalIgnoreCase))
            return ConfigurationRetiredSettingsContractTests.RunCli();

        (string Name, Action Test)[] tests =
        [
            ("Uproot UI and normal dig intents execute canonically without speculative mutations", NativeUprootProposalIngressRegressionTests.Verify),
            ("Restarted proposers retain distinct causal identities and strict retry semantics", NativeProposalIncarnationRegressionTests.Verify),
            ("Terminal multiplayer worlds stop simulation across generation teardown", NativeTerminalSimulationBarrierRegressionTests.Verify),
            ("Research and speed mutations enter the canonical sequence with native queue and pause semantics", NativeWorldProposalIngressRegressionTests.Verify),
            ("Native management API submits schedule and consumable policy before mutation", NativeDuplicantPolicyApiRegressionTests.Verify),
            ("Native fetch ties select portable material and saved stack identities", NativeFetchPickupOrderRegressionTests.Verify),
            ("Personal priorities submit once and execute identically on both peers", NativeDuplicantPriorityIngressRegressionTests.Verify),
            ("Loaded plants acquire host identities and clients restore exact uproot targets", HostGenesisPlantAdmissionRegressionTests.Verify),
            ("Host genesis admits starting minions before snapshot capture and clients restore exact identities", HostGenesisMinionAdmissionRegressionTests.Verify),
            ("Room chat authenticates authors, confirms ordered messages and isolates bounded history", RoomChatContractTests.Verify),
            ("Room chat native presentation keeps Unicode literal and blocks only its own input", RoomChatPresentationTests.Verify),
            ("Build materialization applies the authoritative priority", CanonicalBuildPriorityRegressionTests.Verify),
            ("Utility paths preserve native connection masks", CanonicalUtilityPathRegressionTests.Verify),
            ("Construction preserves canonical identities across completion", CanonicalConstructionIdentityRegressionTests.Verify),
            ("System SHA-256 preserves every physical grid bit and portable fallback", MacNativeSha256RegressionTests.Verify),
            ("Release keeps essential logs and pacing while removing developer diagnostics", ReleaseLoggingRegressionTests.Verify),
            ("Network warning throttles preserve delivery and live transfer progress", NetworkLoggingRegressionTests.Verify),
            ("Host pacing preserves frame remainder and clears reload timing debt", HostTickPacingRegressionTests.Verify),
            ("Journal ordinal queries retain exact immutable tail boundaries", JournalQueryPerformanceTests.Verify),
            ("Authority envelope caches preserve exact bytes and commitment validation", AuthorityEncodingPerformanceTests.Verify),
            ("Immutable egress shares sealed bytes without weakening caller isolation", ImmutablePayloadSharingRegressionTests.Verify),
            ("Presence sends changes promptly and repairs idle packet loss with heartbeats", PlayerPresencePerformanceTests.Verify),
            ("Native framing copies each large body once and preserves isolation", NativeWireAllocationRegressionTests.Verify),
            ("Invalid client snapshots fail visibly and release the join attempt", ClientSnapshotMaterialFailureRegressionTests.Verify),
            ("Gameplay pause holds native simulation while commands stay live", CanonicalGameplayPauseRegressionTests.Verify),
            ("Chinese multiplayer interface and peer presence", MultiplayerChinesePresentationTests.Verify),
            ("Player presence authenticates identities and expires stale previews", PlayerPresenceContractTests.Verify),
            ("Player awareness UI preserves focus and shows genuine progress", PlayerAwarenessPresentationTests.Verify),
            ("Session loading reports measured stages and transfer progress", SessionLoadingProgressRegressionTests.Verify),
            // First, because every source-reading suite below stands on it: a
            // negative assertion that "this identifier is absent" is only worth
            // anything if the comments really came out of the text first, and
            // the helper that takes them out has been wrong in both directions.
            ("Comment stripping is shared, blanks by span, and keeps lines", SourceCommentBlankingContractTests.Verify),
            ("Debug tool target camera window is bounded", ToolTargetQueryContractTests.Verify),
            ("Steam lobby entry failures preserve the actual cause", SteamEntryFailureRegressionTests.Verify),
            ("Steam invites publish and consume the loaded colony identity", SteamColonyMetadataRegressionTests.Verify),
            ("Debug cell watch selection cadence and retention are bounded", CellSampleWatchRegressionTests.Verify),
            // Beside the sample-response guard because it is the other half of
            // the same arithmetic: the per-band named cells are what that
            // response has no room for, so they are recorded in the same seal
            // and read through their own query, with their own budget.
            ("Per-band cell census names cells without touching the sample cap", GridCellCensusRegressionTests.Verify),
            ("Solid mass is measured, one band is dumped, and its writers are watched", SolidMassAttributionRegressionTests.Verify),
            ("Debug native frame counters preserve submissions and readbacks", NativeFrameCounterRegressionTests.Verify),
            ("Disconnected client indicator survives leaving live state", SessionTerminalIndicatorRegressionTests.Verify),
            ("Canonical tool commands authorize only their declared nested building callbacks", HarmonyNestedToolExecutionRegressionTests.Verify),
            ("Canonical native frames refresh sunlight before capturing inputs", CanonicalSunlightBoundaryRegressionTests.Verify),
            ("Canonical sessions replace the scheduler's local first-step offset", CanonicalSchedulerOffsetRegressionTests.Verify),
            ("Canonical sub-steps draw from a canonical random stream", CanonicalRandomStreamRegressionTests.Verify),
            ("Falling water advances on the canonical clock, not the render clock", CanonicalFallingWaterRegressionTests.Verify),
            ("Path probing runs as one ordered bounded batch per canonical sub-step", CanonicalPathProbeRegressionTests.Verify),
            ("Scheduled game-time callbacks are dispatched on the canonical clock", CanonicalGameSchedulerRegressionTests.Verify),
            ("Falling terrain lands only on canonical sub-steps", CanonicalUnstableGroundRegressionTests.Verify),
            ("Native initial random state is set before its worker starts", CanonicalNativeSeedRegressionTests.Verify),
            ("New native worlds retire pending managed work before loading entities", NativeWorldTransientStateRegressionTests.Verify),
            ("Entombed pickups enqueue native writes in saved-entity order", CanonicalEntombedItemDispatchRegressionTests.Verify),
            ("Sealed thermal objects use bounded readback and physical selection", ThermalProbeRegressionTests.Verify),
            ("Bucket observations distinguish state identity from dispatch order", BucketObservationIdentityRegressionTests.Verify),
            ("Loaded spawn clothing refresh is ordered only within its canonical pump", CanonicalSpawnClothesRefreshRegressionTests.Verify),
            ("Loaded idle queries isolate their one random budget draw", CanonicalIdleQueryRandomRegressionTests.Verify),
            ("Loaded idle timers isolate their duration draw", CanonicalIdleTimerRandomRegressionTests.Verify),
            ("Loaded emote timers reproduce scheduled delays", CanonicalEmoteTimerRandomRegressionTests.Verify),
            ("Physical inputs cross the canonical frame boundary", CanonicalPhysicalInputBoundaryRegressionTests.Verify),
            ("Physical grid hashes preserve all cell state bits", NativePhysicalGridStateRegressionTests.Verify),
            ("Grid recovery preserves seal identity and verifies writeback", PhysicalGridRecoveryRegressionTests.Verify),
            ("Grid correction authenticates messages and preserves the tick barrier", PhysicalGridCorrectionProtocolTests.Verify),
            ("Session resume requires complete authenticated state evidence", SameSessionResumeEligibilityTests.Verify),
            ("Thermal observations use stable identities without getter effects", NativeThermalObjectObservationTests.Verify),
            ("Thermal histories sample canonical simulation frames", CanonicalThermalSamplingRegressionTests.Verify),
            ("Utility inputs run only on canonical simulation time", CanonicalUtilityInputsRegressionTests.Verify),
            ("Thermal registrations preserve payloads in stable native allocation order", CanonicalElementChunkRegistrationRegressionTests.Verify),
            ("Resource activation closes the render-dependent merge window", CanonicalResourceActivationRegressionTests.Verify),
            ("Dissolving materials use canonical time and stable object order", CanonicalDissolvingInputsRegressionTests.Verify),
            ("Component lifecycle cannot compact a canonical gravity pass from a render frame", CanonicalComponentLifecycleRegressionTests.Verify),
            ("Speech and FX callbacks cannot advance gameplay random state", CanonicalPresentationCallbackRegressionTests.Verify),
            ("Loaded comets initialize from physical state and restore the random stream", CanonicalCometInitializationRegressionTests.Verify),
            ("Climbable tree selection canonicalizes structural candidates", CanonicalClimbableTreeSelectionRegressionTests.Verify),
            // Next to the scheduler-offset contract because they are two halves
            // of the same axis: that one removed the per-process first-step
            // discount a registration was stamped with, this one removes the
            // per-process sub-tick it was placed on.
            ("Sub-tick placement follows the updater's name, not registration order", CanonicalBucketAxisRegressionTests.Verify),
            ("Liquid fall speed is keyed by entity id, not by a Unity instance id", CanonicalFallSpeedKeyRegressionTests.Verify),
            ("Unkeyed falling terrain uses machine-independent gravity", CanonicalUnkeyedFallSpeedRegressionTests.Verify),
            ("Flopping critters move without asking the local camera", CanonicalFlopVisibilityRegressionTests.Verify),
            // After the bucket axis, because this step is only interpretable
            // once the scheduling variable underneath it is gone: dwell times
            // could not be compared while the two peers were updating the same
            // entity on different sub-ticks.
            ("Storage tile filter decisions are stable", CanonicalStorageTileSelectionRegressionTests.Verify),
            ("Desync evidence preserves grid bits and bounded retention", AgentDesyncCaptureRegressionTests.Verify),
            ("Minion thermal census reads cached fields without changing history or state", AgentMinionThermalCensusRegressionTests.Verify),
            ("Desync message evidence records inputs without changing simulation", DesyncMessagesRegressionTests.Verify),
            ("Thermal submission evidence preserves exact original payload scope", AgentThermalSubmissionRegressionTests.Verify),
            ("Building enabled controls enter the full canonical boundary", NativeBuildingEnabledPolicyRegressionTests.Verify),
            ("Assignment UI enters canonical admission and native slot effects", NativeAssignmentProposalIngressRegressionTests.Verify),
            ("Filter and mask dock UI enter canonical admission before native effects", NativeFilterDockProposalIngressRegressionTests.Verify),
            ("Native serialization preserves saved bytes without unilateral live cache changes", NativeSerializationTemperatureCacheRegressionTests.Verify),
            ("Thermal writer evidence preserves original cache writers and watched budgets", AgentThermalWriterRegressionTests.Verify),
            ("Element chunk identity and dirty observations preserve native behavior and stamps", AgentElementChunkIdentityRegressionTests.Verify),
            ("Navigation decision evidence observes original inputs and results without recomputing queries", AgentNavigationDecisionRegressionTests.Verify),
            ("Loaded worlds restore the live prefab allocator", CanonicalPrefabAllocatorRegressionTests.Verify),
            ("Loaded trait deadlines are independent of process random state", CanonicalLoadedTraitRandomRegressionTests.Verify),
            ("Unstable dig rechecks use stable canonical deadlines", CanonicalOrderedDueQueueRegressionTests.Verify),
            ("Utility shuffles use canonical random coordinates", CanonicalUtilityRandomRegressionTests.Verify),
            ("Wall-clock gates read the canonical clock, and never Time.time", CanonicalWallClockGateRegressionTests.Verify),
            ("Biped Athletics experience credits only the native simulation interval", NativeBipedExperienceClockRegressionTests.Verify),
            ("Native thermal growth initializes only new worker delta rows", CanonicalNativeElementChunkInfoRegressionTests.Verify),
            ("Native entity previews stay outside gameplay heat and identity allocation", NativeEntityPreviewIsolationRegressionTests.Verify),
            ("Fabricator queues preserve ordered click and infinite semantics", NativeFabricatorProposalIngressRegressionTests.Verify),
            ("Planting orders preserve confirmed native lifecycle effects", NativeReceptacleIngressRegressionTests.Verify),
            ("Oxygen availability delay uses one saved simulation clock", NativeOxygenAirTimerRegressionTests.Verify),
            ("Shared worker completion preserves timer domains and animation completion", CanonicalWorkCompletionClockRegressionTests.Verify),
            ("Sleeping workers preserve one canonical wake deadline", CanonicalSleepWakeClockRegressionTests.Verify),
            ("Canonical bucket dispatch preserves factory identities and registration graph", CanonicalBucketDispatchRegressionTests.Verify),
            ("Breath recovery periodic queries use canonical SIM time and native local Render time", NativeBreathRecoveryClockRegressionTests.Verify),
            ("Carried thermal object bone samples run before canonical cell changes", CanonicalCarriedTrackerClockRegressionTests.Verify),
            // Beside the wall-clock gates, because it is the instrument that
            // says whether that substitution finished the job: dwell records
            // now carry how they were stamped, and the census counts the two
            // origins per navigator, so the residual difference after a join
            // point is attributable rather than guessable.
            ("Dwell records say whether they were stamped at entry or lazily", CanonicalDwellStampRegressionTests.Verify),
            ("World animation advances on the canonical clock, UI on the render clock", CanonicalAnimationClockRegressionTests.Verify),
            // Immediately after the animation clock, because it is the
            // exposure that repair created: pulling AnimEventManager.Update
            // inside the seeded window put the whole sound-event surface on the
            // canonical draw stream, where a camera position or a Time.time
            // deadline decides whether a peer takes the draw.
            ("Presentation draws borrow the canonical stream and give it back", CanonicalPresentationDrawBracketRegressionTests.Verify),
            ("Critter search timers are keyed by entity id, and draws are counted per window", CanonicalSearchTimerOffsetRegressionTests.Verify),
            // The first inert step of the canonical join point: the third
            // control command exists and every sink that cannot execute one
            // refuses it by name. Nothing publishes a join point yet.
            ("The canonical join point is a third control command every stale sink refuses", CanonicalJoinPointControlContractTests.Verify),
            ("The canonical join point has its own cut stages and its own reload recycle",
                () => RunSubcommand(
                    CanonicalJoinPointCutStageContractTests.RunCli,
                    "canonical join point cut stage")),
            ("A mid-session world reload is told from a session's first one by purpose",
                () => RunSubcommand(
                    CanonicalJoinPointWorldReloadContractTests.RunCli,
                    "canonical join point world reload")),
            ("A client binds the canonical control plane and hands it back",
                () => RunSubcommand(
                    ClientCanonicalControlSinkContractTests.RunCli,
                    "client canonical control sink")),
            ("The transport survives a world reload and no action is raised across one",
                () => RunSubcommand(
                    CanonicalReloadWindowContractTests.RunCli,
                    "canonical reload window")),
            ("packet discovery follows runtime registration", PacketDiscoveryFollowsRuntime),
            ("packet structure errors are reported", PacketStructureErrorsAreReported),
            ("Harmony patches expose entrypoints", HarmonyPatchesExposeEntrypoints),
            ("production sync surface is structurally complete", ProductionSurfaceIsComplete),
            ("the legacy packet plane stays retired", LegacyPacketPlaneStaysRetired),
            ("Personality precedes MinionIdentity.OnSpawn", PersonalityPrecedesOnSpawn),
            ("Flatulence runs on every peer except printing-pod previews", FlatulenceRunsOnEveryPeerExceptPreview),
            ("controller precedes SetMinion", ControllerPrecedesSetMinion),
            ("save artifact catalog and presentation boundary are fail closed",
                SaveArtifactCatalogContractTests
                    .CatalogAndPresentationBoundaryAreFailClosed),
            ("MainMenu and PauseScreen presentation entries are exact and fail closed",
                PresentationEntryContractTests
                    .MainMenuAndPauseEntriesAreExactAndFailClosed),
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
            ("catalog resolves nested infrastructure callback", SyncCatalogTests.CatalogResolvesNestedInfrastructureCallback),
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
            (" retired DLC command subsystem stays retired",
                ClassMigrationContractTests.RetiredDlcCommandSubsystemStaysRetired),
            (" Release markers include DebugTools",
                ClassMigrationContractTests.ReleaseForbiddenMarkersIncludeDebugTools),
            (" retired flat packet marker interfaces stay retired",
                ClassMigrationContractTests.RetiredPacketMarkerInterfacesStayRetired),
            (" retired configuration knobs stay retired and stay pruned",
                ClassMigrationContractTests.RetiredConfigurationKnobsStayRetired),
            ("Release entry points survive a host and keep their labels",
                ReleaseEntryPointHygieneContractTests.VerifyAll),
            ("Proposal ingress routes are patched into the game",
                NativeIngressInstallationContractTests.VerifyAll),
            // Next to the ingress installation contract because it guards the
            // other way a Harmony target can be wrong: not unwired, but wired
            // to a shape Mono cannot patch. SimAndRenderScheduler.Schedule<T>
            // was patched per instantiation and took the host's world spawn
            // down on the live rig; this refuses the shape offline instead.
            ("A generic method is refused as a Harmony target before a rig finds out",
                NativeGenericTargetRefusalRegressionTests.VerifyAll),
            ("A departed player can rejoin and a refused one is told why",
                SessionRejoinAndRefusalContractTests.VerifyAll),
            // Sits next to the refusal contract because it guards the other
            // half of the same live defect: the refusal itself was reported
            // correctly, and reporting it at LogType.Error is what armed ONI's
            // crash dialog and killed the joiner on its next scene load.
            ("The mod never raises a Unity error, which would quit the game",
                ModErrorSeverityContractTests.VerifyAll),
            ("A joiner reproduces the host lifecycle seal, or is told which entry did not",
                LifecycleRestoreReproductionContractTests.VerifyAll),
            // Beside it because it answers the question that one raises: the
            // seal and the snapshot section are two readers of one list, and
            // both are canonical only because the snapshot orders it.
            ("The lifecycle encoding and its seal are ordered, not insertion-ordered",
                LifecycleEncodingCanonicalOrderContractTests.VerifyAll),
            // Three contracts that guard live-verified defects and were
            // reachable only as named CLI subcommands, so nothing ran them
            // between one person remembering to and the next. A contract
            // outside the default run rots silently, which is the failure mode
            // the state-hash seal generation defect took.
            ("state hash seals are scoped to one canonical generation",
                () => RunSubcommand(
                    StateHashObservationContractTests.RunCli,
                    "state hash observation")),
            ("session activation owner table and route are frozen",
                () => RunSubcommand(
                    SessionActivationOwnerContractTests.RunCli,
                    "session activation owner")),
            ("Steam lobby UI flow is frozen",
                () => RunSubcommand(
                    SteamLobbyUiFlowContractTests.RunCli,
                    "Steam lobby UI flow")),
            ("A live peer's accepted journal cursor follows the journal",
                () => RunSubcommand(
                    HostPeerTailCursorContractTests.RunCli,
                    "host peer tail accepted cursor")),
            // Beside it because it guards the other half of the same
            // fact: the cursor stamp at Ready commit asserts a hand-over, and
            // the join point is the first thing that appended a frame the
            // joiner was never handed.
            ("A joiner is handed every frame appended while it was loading",
                () => RunSubcommand(
                    JoinCatchUpContinuityContractTests.RunCli,
                    "join catch-up continuity")),
            ("Every fail-closed seam still has both of its halves",
                () => RunSubcommand(
                    WiredSeamContractTests.RunCli,
                    "wired seam")),
            ("A joiner's wait for the bucket graph is bounded and audible",
                () => RunSubcommand(
                    BucketGraphSettleContractTests.RunCli,
                    "bucket graph settle")),
            // The rest of the contract CLIs. Every one of these was reachable
            // only by typing its subcommand, which is how two of them
            // (host-canonical-bootstrap-tick, unique-world-load-lifecycle)
            // came to be pinning code that no longer existed without anyone
            // hearing about it. They are all self-contained and fast; the four
            // that stay out -- catalog, coverage-migrate, release-audit and
            // save-artifact-catalog-dlc-regression -- are argument-taking
            // tools, not contracts, and need a project path, a built assembly
            // or a real ONI save plus its Managed directory to say anything.
            ("A client's applied checkpoint and its store stay fail closed",
                () => RunSubcommand(
                    ClientAppliedCheckpointContractTests.RunCli,
                    "client applied checkpoint")),
            ("A client's checkpoint store keeps nothing on disk",
                () => RunSubcommand(
                    ClientAppliedCheckpointContractTests.RunStoreContractCli,
                    "client checkpoint store")),
            ("A client session survives a second join in one process",
                () => RunSubcommand(
                    ClientCheckpointSessionRegressionTests.RunCli,
                    "client checkpoint session regressions")),
            ("A locally completed tick is not armed twice",
                () => RunSubcommand(
                    ClientPendingTickNoRearmTests.RunCli,
                    "client pending tick no rearm")),
            ("A client's session activation is exact",
                () => RunSubcommand(
                    ClientSessionActivationContractTests.RunCli,
                    "client session activation")),
            ("A client session owner closes over exactly its own session",
                () => RunSubcommand(
                    ClientSessionOwnerClosureContractTests.RunCli,
                    "client session owner closure")),
            ("Retired configuration knobs stay unreadable",
                () => RunSubcommand(
                    ConfigurationRetiredSettingsContractTests.RunCli,
                    "configuration retired settings")),
            ("The debug session actions stay Debug-only",
                () => RunSubcommand(
                    DebugSessionActionContractTests.RunCli,
                    "debug session action")),
            ("Entity lifecycle commands encode and decode as one contract",
                () => RunSubcommand(
                    EntityLifecycleCommandContractTests.RunCli,
                    "entity lifecycle command")),
            ("Entity lifecycle execution is registered and fail closed",
                () => RunSubcommand(
                    EntityLifecycleExecutionContractTests.RunCli,
                    "entity lifecycle execution")),
            ("The entity lifecycle owner graph has one owner per edge",
                () => RunSubcommand(
                    EntityLifecycleOwnerGraphContractTests.RunCli,
                    "entity lifecycle owner graph")),
            ("Every entity family route has exactly one materializer",
                () => RunSubcommand(
                    EntityMaterializerRegistryContractTests.RunCli,
                    "entity materializer registry")),
            ("A native completion says which generation completed",
                () => RunSubcommand(
                    GenerationNativeCompletionLoggingContractTests.RunCli,
                    "generation native completion logging")),
            ("A native plan rearm says why it rearmed",
                () => RunSubcommand(
                    GenerationNativePlanRearmLoggingContractTests.RunCli,
                    "generation native plan rearm logging")),
            ("The operational owner coordinator runs against the installed ABI",
                () => RunSubcommand(
                    GenerationOperationalOwnerCoordinatorRuntimeContractTests.RunCli,
                    "generation operational owner coordinator runtime")),
            ("A generation provider assembles only from a complete composition",
                () => RunSubcommand(
                    GenerationProviderAssemblyCompositionContractTests.RunCli,
                    "generation provider assembly composition")),
            ("Generation provider composition integrates as one graph",
                () => RunSubcommand(
                    GenerationProviderCompositionIntegrationContractTests.RunCli,
                    "generation provider composition integration")),
            ("The generation provider's operational owner is typed",
                () => RunSubcommand(
                    ProductionGenerationProviderOperationalOwnerContractTests.RunCli,
                    "generation provider operational owner")),
            ("A generation provider root terminates every wire it opened",
                () => RunSubcommand(
                    GenerationProviderRootWireTerminationContractTests.RunCli,
                    "generation provider root wire termination")),
            ("A Harmony patch cannot escape its terminal containment",
                () => RunSubcommand(
                    HarmonyPatchTerminalContainmentTests.RunCli,
                    "harmony patch terminal containment")),
            ("Host activation commits through the pump exactly once",
                () => RunSubcommand(
                    HostActivationCommitPumpContractTests.RunCli,
                    "host activation commit pump")),
            ("The host is ready to admit before it says so",
                () => RunSubcommand(
                    HostAdmissionReadinessContractTests.RunCli,
                    "host admission readiness")),
            ("A host routes only its exact canonical bootstrap tick",
                () => RunSubcommand(
                    HostCanonicalBootstrapTickContractTests.RunCli,
                    "host canonical bootstrap tick")),
            ("Canonical control binds to exactly one execution slot",
                () => RunSubcommand(
                    HostCanonicalControlBindingContractTests.RunCli,
                    "host canonical control binding")),
            ("A host failure names its own root cause",
                () => RunSubcommand(
                    HostDebugRootCauseRegressionTests.RunCli,
                    "host debug root cause regression")),
            ("A host genesis completion is consumed by the world it belongs to",
                () => RunSubcommand(
                    HostGenesisCompletionMigrationContractTests.RunCli,
                    "host genesis completion migration")),
            ("Host native element-resource spawns become canonical commands",
                () => RunSubcommand(
                    HostNativeAuthorityContractTests.RunCli,
                    "host native element resource lifecycle")),
            ("Every English string a player can see is spelled once",
                () => RunSubcommand(
                    MultiplayerEnglishCopyContractTests.RunCli,
                    "multiplayer english copy")),
            ("The lobby screen shows what the session is actually doing",
                () => RunSubcommand(
                    MultiplayerLobbyUserVisibleContractTests.RunCli,
                    "multiplayer lobby user visible")),
            ("The lobby screen refreshes while a session runs",
                () => RunSubcommand(
                    MultiplayerLobbyUserVisibleContractTests.RunLiveRefreshCli,
                    "multiplayer lobby live refresh")),
            ("The every-tick debug probe stays out of Release",
                () => RunSubcommand(
                    NativeSimEveryTickDebugProbeContractTests.RunCli,
                    "native sim every-tick debug probe")),
            ("A native simulation lease is released by the session that took it",
                () => RunSubcommand(
                    NativeSimulationLeaseCleanupTests.RunCli,
                    "native simulation lease cleanup")),
            ("Immigrant rehydration cannot reach random generation",
                () =>
                {
                    ImmigrantRehydrationRngContractTests
                        .RestoredOfferRehydrationCannotReachRandomGeneration();
                    ImmigrantRehydrationRngContractTests
                        .HarmonyReshufflePrefixesBindToInstalledTargetParameters();
                }),
            ("A joiner's snapshot transfer matches the rwmt contract",
                () => RunSubcommand(
                    RwmtSnapshotTransferContractTests.RunCli,
                    "rwmt snapshot transfer")),
            ("A Steam client is promoted only by its own admission",
                () => RunSubcommand(
                    SteamClientAdmissionPromotionContractTests.RunCli,
                    "steam client admission promotion")),
            ("A lease does not cross from one transport to another",
                () => RunSubcommand(
                    SteamCrossTransportLeaseContractTests.RunCli,
                    "steam cross-transport lease")),
            ("A Steam ingress exception names its cause",
                () => RunSubcommand(
                    SteamIngressExceptionCauseContractTests.RunCli,
                    "steam ingress exception cause")),
            ("A terminal Steam ingress names its cause",
                () => RunSubcommand(
                    SteamIngressTerminalCauseContractTests.RunCli,
                    "steam ingress terminal cause")),
            ("A pre-generation Steam admission is refused, not dropped",
                () => RunSubcommand(
                    SteamPreGenerationAdmissionIngressContractTests.RunCli,
                    "steam pre-generation admission ingress")),
            ("A snapshot larger than one datagram is fragmented and rebuilt",
                () => RunSubcommand(
                    SteamSnapshotFragmentationTests.RunCli,
                    "steam snapshot fragmentation")),
            ("A departed Steam peer releases its own native connection",
                () => RunSubcommand(SteamHostConnectionCleanupRegressionTests.RunCli,
                    "steam host connection cleanup")),
            ("Stopping Steam unregisters the session callback",
                () => RunSubcommand(SteamCallbackCleanupRegressionTests.RunCli,
                    "steam callback cleanup")),
            ("A Steam transport fault reports its details",
                () => RunSubcommand(
                    SteamTransportFaultDetailsContractTests.RunCli,
                    "steam transport fault details")),
            ("A transport pump reports a typed outcome",
                () => RunSubcommand(
                    TransportPumpOutcomeContractTests.RunCli,
                    "transport pump outcome")),
            ("One world load completes as exactly itself",
                () => RunSubcommand(
                    UniqueWorldLoadLifecycleContractTests.RunCli,
                    "unique world-load lifecycle")),
            ("Egress retains only the peers whose outbox took the frame",
                () => RunSubcommand(
                    AuthorityEgressDisconnectedPeerTests.RunCli,
                    "authority egress disconnected peer")),
            ("An authority delivery receipt binds to its exact attempt",
                () => RunSubcommand(
                    AuthorityDeliveryReceiptContractTests.RunCli,
                    "authority delivery receipt")),
            ("The release assembly audit still refuses every shape it must",
                () => RunSubcommand(
                    () => ReleaseAssemblyAuditFixtureTests.Run(
                        new[] { "release-audit-fixture" },
                        Console.Out,
                        Console.Error),
                    "release assembly audit fixture")),
        ];

        tests = tests.Append(("Multi-client reload protocol and acknowledgement barriers", (Action)RoomReloadProtocolTests.Verify)).ToArray();
        tests = tests.Append(("Multi-client reload traverses authenticated native transport", (Action)RoomReloadChannelTests.Verify)).ToArray();
        tests = tests.Append(("Multi-client reload preserves live client state and exact releases", (Action)SharedClientReloadTests.Verify)).ToArray();
        tests = tests.Append(("Multi-client admission waits at an authenticated sealed boundary", (Action)DeferredHostHelloTests.Verify)).ToArray();
        tests = tests.Append(("Multi-client reload contains authority publication failures", (Action)SharedReloadPublicationFailureTests.Verify)).ToArray();
        tests = tests.Append(("Recovery admission requires a shared reload", (Action)AdmissionCommonReloadTests.Verify)).ToArray();
        tests = tests.Append(("Recovery failure classification preserves commit boundaries", (Action)SessionFailurePolicyTests.Verify)).ToArray();
        tests = tests.Append(("Recovery native proposals report refusals without throwing", (Action)NativeProposalRefusalTests.Verify)).ToArray();
        tests = tests.Append(("Recovery checkpoints preserve verified history and bound storage", (Action)RecoveryCheckpointRetentionTests.Verify)).ToArray();
        tests = tests.Append(("Recovery state limits retries and holds failed worlds", (Action)SessionRecoveryRegressionTests.Verify)).ToArray();
        tests = tests.Append(("Recovery host checkpoint restores exact canonical state", (Action)(() => RunSubcommand(HostCheckpointRecoveryTests.RunCli, "host checkpoint recovery")))).ToArray();
        tests = tests.Append(("Skill mastery preserves native eligibility and resolves concurrent point purchases", (Action)NativeSkillMasteryIngressRegressionTests.Verify)).ToArray();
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

        // Kicked off before the loop so the suite's single most expensive
        // check -- the real-project catalog scan -- runs underneath the
        // subprocess-bound checks ahead of it instead of stalling them. The
        // fixture behind it is locked and keyed, so whichever check reaches it
        // first either finds the answer or waits for exactly one computation.
        // Faults are deliberately dropped: the checks that need the scan run it
        // themselves and report their own failure.
        Task warmUp = selectedTests.Any(entry =>
            entry.Name.StartsWith("actual ONI ", StringComparison.Ordinal))
            ? Task.Run(() =>
            {
                try { ProductionCatalogCommandTests.WarmUpActualCatalog(); }
                catch { }
            })
            : Task.CompletedTask;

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

        warmUp.Wait();
        Console.WriteLine(
            $"{selectedTests.Length - failures}/{selectedTests.Length} passed");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// Runs a contract that reports through a process exit code, and turns a
    /// non-zero code into the failure the default run understands.
    /// </summary>
    private static void RunSubcommand(Func<int> contract, string name)
    {
        if (contract() != 0)
            throw new InvalidOperationException(name + " contract failed");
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
        string[] missingEntrypoints = scan.HarmonyPatches
            .Where(patch => patch.Entrypoints.Count == 0)
            .Select(patch => patch.Name)
            .ToArray();
        True(missingEntrypoints.Length == 0,
            $"production Harmony patch has no executable entrypoint: {string.Join(", ", missingEntrypoints)}");
        Equal(0, scan.Errors.Count);
    }

    /// <summary>
    /// The reflection-driven packet registry is gone, and so are the marker
    /// interfaces it discovered types by.
    /// </summary>
    /// <remarks>
    /// This replaces a check that the helper's discovery predicate excluded
    /// abstract types. The helper had no caller anywhere -- the flat packet
    /// plane it served was retired -- so the check was verifying a property of
    /// code that could never run. What is worth pinning now is that nothing
    /// brings it back: an assembly-scanning registrar is the mechanism by which
    /// a type becomes part of the protocol without anyone declaring it, which
    /// is precisely what the frozen registries exist to prevent.
    /// </remarks>
    private static void LegacyPacketPlaneStaysRetired()
    {
        string[] retired =
        [
            "Shared/Helpers/PacketRegistrationHelper.cs",
            "Shared/Interfaces/Networking/IPacket.cs",
            "Shared/Interfaces/Networking/IPacketSkipRegistration.cs",
        ];
        foreach (string relative in retired)
            True(!File.Exists(Path.Combine(RepositoryRoot, relative)),
                "a retired legacy packet source is back in the tree: " + relative);

        string[] offenders = new[] { "Shared", "ONI_Together" }
            .Select(area => Path.Combine(RepositoryRoot, area))
            .Where(Directory.Exists)
            .SelectMany(area => Directory.EnumerateFiles(
                area, "*.cs", SearchOption.AllDirectories))
            .Where(path => !path.Contains(
                    $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal)
                && !path.Contains(
                    $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path).Contains(
                "AutoRegisterPackets", StringComparison.Ordinal))
            .ToArray();
        True(offenders.Length == 0,
            "an assembly-scanning packet registrar reappeared: "
            + string.Join(", ", offenders));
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
