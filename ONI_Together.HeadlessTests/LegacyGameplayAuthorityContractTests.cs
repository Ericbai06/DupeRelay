using System.Text.RegularExpressions;

namespace ONI_Together.HeadlessTests;

internal static class LegacyGameplayAuthorityContractTests
{
	private static readonly string[] GameplayPatchPaths =
	[
		"Patches/DLC/Aquatic/AquaticPatches.cs",
		"Patches/DLC/Aquatic/PunchClamPatches.cs",
		"Patches/DLC/Aquatic/SeaTreePatches.cs",
		"Patches/DLC/Bionic/BionicMicrochipPatches.cs",
		"Patches/DLC/Bionic/BionicRuntimePatches.cs",
		"Patches/DLC/Bionic/RemoteWorkerDockAuthorityPatches.cs",
		"Patches/DLC/Prehistoric/FossilMarkerPatches.cs",
		"Patches/DLC/Prehistoric/LargeImpactorPatches.cs"
	];

	private static readonly string[] GameplayStatePacketPaths =
	[
		"Networking/Packets/DLC/Aquatic/AquaticStatePackets.cs",
		"Networking/Packets/DLC/Aquatic/MinnowPackets.cs",
		"Networking/Packets/DLC/Aquatic/OxyCoralBubblePacket.cs",
		"Networking/Packets/DLC/Aquatic/PunchClamStatePacket.cs",
		"Networking/Packets/DLC/Aquatic/SeaTreeBranchStatePacket.cs",
		"Networking/Packets/DLC/Bionic/BionicElectrobankStatePacket.cs",
		"Networking/Packets/DLC/Bionic/BionicExplosionVelocityPacket.cs",
		"Networking/Packets/DLC/Bionic/BionicMicrochipProgressStatePacket.cs",
		"Networking/Packets/DLC/Bionic/BionicPackets.cs",
		"Networking/Packets/DLC/Bionic/BionicSelfChargingExplosionPacket.cs",
		"Networking/Packets/DLC/Bionic/RemoteWorkerDockPackets.cs",
		"Networking/Packets/DLC/Common/PoiTechPackets.cs",
		"Networking/Packets/DLC/Cosmetics/OutfitPackets.cs",
		"Networking/Packets/DLC/Frosty/GeothermalPackets.cs",
		"Networking/Packets/DLC/Frosty/IceKettleStatePacket.cs",
		"Networking/Packets/DLC/Frosty/MiniCometStatePacket.cs",
		"Networking/Packets/DLC/Frosty/SpaceTreeImpactPacket.cs",
		"Networking/Packets/DLC/LargeImpactorOutcomePacket.cs",
		"Networking/Packets/DLC/LargeImpactorStatePacket.cs",
		"Networking/Packets/DLC/Prehistoric/CarnivorousPlantStatePacket.cs",
		"Networking/Packets/DLC/Prehistoric/FossilMarkerPackets.cs",
		"Networking/Packets/DLC/Prehistoric/MosquitoTargetStatePacket.cs",
		"Networking/Packets/DLC/Prehistoric/VineBranchStatePacket.cs",
		"Networking/Packets/DLC/SpacedOut/ArtifactSystemPackets.cs",
		"Networking/Packets/DLC/SpacedOut/ClusterLocationFilterPackets.cs",
		"Networking/Packets/DLC/SpacedOut/CritterTrapGasPacket.cs",
		"Networking/Packets/DLC/SpacedOut/HighEnergyParticleDirectionPackets.cs",
		"Networking/Packets/DLC/SpacedOut/HighEnergyParticleStatePacket.cs",
		"Networking/Packets/DLC/SpacedOut/PlantMutationStatePacket.cs",
		"Networking/Packets/DLC/SpacedOut/RailGunPayloadStatePacket.cs",
		"Networking/Packets/DLC/SpacedOut/ReactorMeltdownOutcomePacket.cs",
		"Networking/Packets/DLC/SpacedOut/RocketSettingsPackets.cs",
		"Networking/Packets/DLC/SpacedOut/SetLockerPackets.cs",
		"Networking/Packets/World/AssignmentGroupSyncPackets.cs",
		"Networking/Packets/World/AssignmentPacket.cs",
		"Networking/Packets/World/DespawnEntityPacket.cs",
		"Networking/Packets/World/DuplicantDeathStatePacket.cs",
		"Networking/Packets/World/PrioritizeStatePacket.cs",
		"Networking/Packets/World/SpawnPrefabPacket.cs"
	];

	private static readonly (string Path, string Symbol)[] RequiredTransportSymbols =
	[
		("Networking/Packets/Core/HostBroadcastReorder.cs", "HostBroadcastReorder"),
		("Networking/Packets/Architecture/PacketHandler.cs", "CurrentContext"),
		("../Shared/Interfaces/Networking/IHostOnlyPacket.cs", "IHostOnlyPacket"),
		("Networking/ReadyManager.SyncBarrier.cs", "SyncBarrier"),
		("Networking/Packets/Architecture/PacketSender.SyncBarrier.cs", "IsSyncBarrierControl"),
		("Networking/Determinism/DeterministicCommandTimeline.cs", "DeterministicCommandTimeline"),
		("Networking/Packets/Core/DeterministicTickPacket.cs", "DeterministicTickPacket"),
		("Patches/GamePatches/DeterministicFeedbackPatches.cs", "DeterministicFeedback")
	];

	private static readonly Regex LegacyStatePredicate = new(
		@"ShouldApply\s*\(\s*bool\s+localIsHost\s*,\s*bool\s+senderIsHost(?:\s*,[^)]*)?\)\s*(?:=>|\{[\s\S]{0,200}?return)\s*!localIsHost\s*&&\s*senderIsHost",
		RegexOptions.Compiled | RegexOptions.CultureInvariant);

	private static readonly Regex LegacyStateCall = new(
		@"ShouldApply\s*\(\s*MultiplayerSession\.IsHost\s*,\s*PacketHandler\.CurrentContext\.SenderIsHost",
		RegexOptions.Compiled | RegexOptions.CultureInvariant);

	private static readonly Regex PacketDeclaration = new(
		@"\bclass\s+\w+\s*:\s*[^\{;]*\bIPacket\b",
		RegexOptions.Compiled | RegexOptions.CultureInvariant);

	private static readonly Regex MethodDeclaration = new(
		@"(?m)^\s*(?:public|private|internal|protected)\s+(?:static\s+)?[^;{}]+?\s+\w+\s*\([^;{}]*\)\s*\{",
		RegexOptions.Compiled | RegexOptions.CultureInvariant);

	private static readonly Regex DeterministicScheduleFallback = new(
		@"ScheduleHostCommand\s*\(\s*packet\s*\)\s*;\s*SendToAllClients\s*\(\s*packet",
		RegexOptions.Compiled | RegexOptions.CultureInvariant);

	private static readonly Regex DeterministicContextGuard = new(
		@"if\s*\(\s*!\s*(?:context|PacketHandler\.CurrentContext)\.IsDeterministicCommand\s*\)\s*return\s*;",
		RegexOptions.Compiled | RegexOptions.CultureInvariant);

	private static readonly Regex FailedBarrierPauseScheduleRollsBack = new(
		@"if\s*\(\s*!pauseScheduled\s*\)\s*\{[\s\S]*?_syncBarrier\.Complete\s*\([^)]*\)\s*;[\s\S]*?return\s+false\s*;",
		RegexOptions.Compiled | RegexOptions.CultureInvariant);

	internal static void Run()
	{
		string root = FindRepositoryRoot();
		EnsureLegacyAuthorityNamesAreGone(root);
		EnsureGameplayPatchesDoNotGateSimulationByHost(root);
		EnsureGameplayStateDoesNotAcceptHostAuthority(root);
		EnsureDeterministicTransportRemains(root);
		EnsureTransportAuthorityDoesNotAliasSimulation(root);
		EnsureEveryDeterministicGameplayPacketIsMarked(root);
		EnsurePresentationPacketsRemainOutsideGameplayScheduling(root);
		EnsureHostStartTimeIsDeterministic(root);
		EnsureIdentityReconciliationAndHashOrderRemainDeterministic(root);
		EnsureBaselineManifestMapsStableKeysBeforeAllocatorRestore(root);
		EnsureDeterministicGameplayHandlersDoNotRequireOriginalHost(root);
		EnsureDeterministicMarkerDeliveryAndApplicationRemainClosed(root);
		EnsureSpeedChangesUseTheDeterministicTimeline(root);
		EnsureSyncBarrierPauseAuthorityRemainsClosed(root);
		EnsureLocalSpeedControlsRemainDeterministic(root);
		EnsureNativeSimulationAndPrintingPodRemainPeerDeterministic(root);
		EnsureDesyncReportsRequireMatchingVerifiedQuorum(root);
		EnsureWorldLoadReconnectLifecycleRemainsTerminal(root);
		EnsureAllCoroutineOverloadsUseGameplayRootOwnership(root);
		EnsureInstantiationTransportIsGone(root);
	}

	private static void EnsureLegacyAuthorityNamesAreGone(string root)
	{
		string production = Path.Combine(root, "ONI_Together");
		string[] forbidden =
		[
			"SuppressLegacySimulationOutput",
			"ShouldRunAuthoritativeGameplay",
			"HostOwnsGameplay",
			"GameServerHardSync",
			"HardSyncPacket",
			"HardSyncCompletePacket",
			"HardSyncOnCycleStart",
			"HardSyncAtCycleStart",
			"ProductionDesyncRecovery",
			"ProductionRecoveryAction",
			"RequiresAuthoritativeHardSync"
		];
		foreach (string path in Directory.EnumerateFiles(
			production, "*.cs", SearchOption.AllDirectories)
			.Where(path => !path.Contains($"{Path.DirectorySeparatorChar}DebugTools{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
		{
			string source = File.ReadAllText(path);
			foreach (string symbol in forbidden)
				True(!source.Contains(symbol, StringComparison.Ordinal),
					$"legacy gameplay authority symbol remains: {symbol} in {Relative(root, path)}");
		}
	}

	private static void EnsureGameplayPatchesDoNotGateSimulationByHost(string root)
	{
		foreach (string relativePath in GameplayPatchPaths)
		{
			if (!TryRead(root, relativePath, out string source))
				continue;
			True(!source.Contains("MultiplayerSession.IsHost", StringComparison.Ordinal),
				$"gameplay patch still gates simulation through host role: {relativePath}");
		}
	}

	private static void EnsureGameplayStateDoesNotAcceptHostAuthority(string root)
	{
		foreach (string relativePath in GameplayStatePacketPaths)
		{
			if (!TryRead(root, relativePath, out string source))
				continue;
			True(!LegacyStatePredicate.IsMatch(source),
				$"gameplay state still accepts host-authoritative ShouldApply: {relativePath}");
			True(!LegacyStateCall.IsMatch(source),
				$"gameplay state still invokes host-authoritative ShouldApply: {relativePath}");
		}
	}

	private static void EnsureDeterministicTransportRemains(string root)
	{
		foreach ((string relativePath, string symbol) in RequiredTransportSymbols)
			True(Read(root, relativePath).Contains(symbol, StringComparison.Ordinal),
				$"required deterministic transport/control symbol is missing: {symbol}");
	}

	private static void EnsureTransportAuthorityDoesNotAliasSimulation(string root)
	{
		string session = Read(root, "Networking/MultiplayerSession.cs");
		True(!session.Contains(
			"isTransportHost || Determinism.DeterministicSimulation.IsSimulating",
			StringComparison.Ordinal),
			"MultiplayerSession.IsHost still aliases transport authority to simulation state");
	}

	private static void EnsureEveryDeterministicGameplayPacketIsMarked(string root)
	{
		string packetRoot = Path.Combine(root, "ONI_Together", "Networking", "Packets");
		foreach (string path in Directory.EnumerateFiles(packetRoot, "*.cs", SearchOption.AllDirectories))
		{
			string source = File.ReadAllText(path);
			if (!source.Contains("IsDeterministicCommand", StringComparison.Ordinal)
			    || !PacketDeclaration.IsMatch(source))
				continue;
			True(source.Contains("IDeterministicGameCommand", StringComparison.Ordinal),
				$"gameplay packet gates on IsDeterministicCommand without IDeterministicGameCommand: {Relative(root, path)}");
		}
	}

	private static void EnsurePresentationPacketsRemainOutsideGameplayScheduling(string root)
	{
		foreach (string relativePath in new[]
		{
			"Networking/Packets/Social/ChatMessagePacket.cs",
			"Networking/Packets/Social/PingPacket.cs",
			"Networking/Packets/Social/TrailPointsPacket.cs",
			"Networking/Packets/Social/TrailDeletePacket.cs",
			"Networking/Packets/Core/PlayerCursorPacket.cs"
		})
			True(!Read(root, relativePath).Contains("IDeterministicGameCommand", StringComparison.Ordinal),
				$"social or presentation packet is marked as deterministic gameplay: {relativePath}");
	}

	private static void EnsureHostStartTimeIsDeterministic(string root)
	{
		string simulation = Read(root, "Networking/Determinism/DeterministicSimulation.cs");
		True(!simulation.Contains("RestoreSimulationTime(Time.time)", StringComparison.Ordinal),
			"StartHost seeds elapsed simulation time from Unity Time.time");
	}

	private static void EnsureIdentityReconciliationAndHashOrderRemainDeterministic(string root)
	{
		string simulation = Read(root, "Networking/Determinism/DeterministicSimulation.cs");
		string stateHash = Read(root, "Networking/ProductionStateHash.cs");
		True(simulation.Contains("CreatureMultiplayerInitializer.ReconcileAll()", StringComparison.Ordinal)
			&& simulation.Contains("MinionMultiplayerInitializer.ReconcileAll()", StringComparison.Ordinal),
			"deterministic initialization no longer reconciles critter and minion identity registries");
		True(stateHash.Contains("NetworkIdentityRegistry.AllIdentities", StringComparison.Ordinal)
			&& stateHash.Contains("OrderBy(identity => identity.NetId)", StringComparison.Ordinal),
			"production state hashes no longer enumerate registered identities in stable NetId order");
		True(!stateHash.Contains("RemoteMotionPresenter", StringComparison.Ordinal)
			&& !stateHash.Contains("PlayerCursor", StringComparison.Ordinal),
			"production state hash includes peer-local presentation state");
	}

	private static void EnsureInstantiationTransportIsGone(string root)
	{
		string production = Path.Combine(root, "ONI_Together");
		foreach (string path in Directory.EnumerateFiles(production, "*.cs", SearchOption.AllDirectories))
		{
			string source = File.ReadAllText(path);
			True(!source.Contains("InstantiationsPacket", StringComparison.Ordinal)
				&& !source.Contains("InstantiationBatcher", StringComparison.Ordinal),
				$"legacy instantiation transport remains: {Relative(root, path)}");
		}
	}

	private static void EnsureBaselineManifestMapsStableKeysBeforeAllocatorRestore(string root)
	{
		string baseline = Read(root, "Networking/Determinism/DeterministicBaseline.cs");
		string packet = Read(root, "Networking/Packets/Core/DeterministicBaselinePacket.cs");
		string simulation = Read(root, "Networking/Determinism/DeterministicSimulation.cs");
		string persistence = Read(root, "Networking/Determinism/DeterministicSimulation.Persistence.cs");
		True(baseline.Contains("DeterministicEntityManifestEntry", StringComparison.Ordinal)
			&& baseline.Contains("StableRootKey", StringComparison.Ordinal)
			&& baseline.Contains("EntityManifest", StringComparison.Ordinal)
			&& packet.Contains("MaxEntityManifestEntries", StringComparison.Ordinal)
			&& packet.Contains("writer.Write(entry.StableRootKey)", StringComparison.Ordinal)
			&& packet.Contains("reader.ReadString()", StringComparison.Ordinal),
			"baseline manifest must be bounded and round-trip its persistent-key mapping on the wire");
		True(AppearsBefore(simulation, "ApplyManifest(baseline.EntityManifest)",
			"RestoreDeterministicAllocatorState")
			&& AppearsBefore(persistence, "ApplyManifest(baseline.EntityManifest)",
				"RestoreDeterministicAllocatorState"),
			"baseline apply must bind existing roots before restoring the new-spawn allocator");
	}

	private static void EnsureDeterministicGameplayHandlersDoNotRequireOriginalHost(string root)
	{
		string coordinator = Read(root, "Networking/Packets/World/ResearchSyncCoordinator.cs");
		string researchHandler = MethodBody(coordinator, "HandleRequest");
		True(researchHandler.Contains("context.IsDeterministicCommand", StringComparison.Ordinal)
			&& !researchHandler.Contains("context.SenderIsHost", StringComparison.Ordinal),
			"ResearchSyncCoordinator must admit verified deterministic commands independently of their original client sender");

		string production = Path.Combine(root, "ONI_Together");
		foreach (string path in Directory.EnumerateFiles(
			production, "*.cs", SearchOption.AllDirectories))
		{
			string source = File.ReadAllText(path);
			foreach (string body in MethodBodies(source))
				if (body.Contains("context.IsDeterministicCommand", StringComparison.Ordinal))
					True(!body.Contains("context.SenderIsHost", StringComparison.Ordinal),
						$"deterministic gameplay handler requires original SenderIsHost: {Relative(root, path)}");
		}
	}

	private static void EnsureDeterministicMarkerDeliveryAndApplicationRemainClosed(string root)
	{
		string broadcast = Read(root, "Networking/Packets/Architecture/PacketSender.Broadcast.cs");
		foreach (string method in new[] { "SendToAllOtherPeersFromHost", "SendToAllOtherPeers" })
			True(!DeterministicScheduleFallback.IsMatch(MethodBody(broadcast, method)),
				$"deterministic marker schedule failure falls back to direct broadcast: {method}");

		foreach (string relativePath in new[]
		{
			"Networking/Packets/World/Buildings/UserNameableChangePacket.cs",
			"Networking/Packets/World/MinionIdentitySetNamePacket.cs"
		})
		{
			string handler = MethodBody(Read(root, relativePath), "OnDispatched");
			True(DeterministicContextGuard.IsMatch(handler),
				$"deterministic name packet applies outside the deterministic command context: {relativePath}");
		}
	}

	private static void EnsureSpeedChangesUseTheDeterministicTimeline(string root)
	{
		string speed = Read(root, "Networking/Packets/World/SpeedChangePacket.cs");
		string submit = MethodBody(speed, "SubmitLocalChange");
		True(submit.Contains("DeterministicSimulation.ScheduleHostCommand", StringComparison.Ordinal)
			&& submit.Contains("PacketSender.SendToHost", StringComparison.Ordinal)
			&& !submit.Contains("SendToAllOtherPeers", StringComparison.Ordinal)
			&& !submit.Contains("BroadcastAuthoritative", StringComparison.Ordinal)
			&& !submit.Contains("ApplySpeed", StringComparison.Ordinal),
			"speed changes must schedule at the host and relay client intent without host-local apply or direct broadcast");

		string dispatched = MethodBody(speed, "OnDispatched");
		True(dispatched.Contains("TryExecuteDeterministicTransition", StringComparison.Ordinal)
			&& dispatched.Contains("context.IsDeterministicCommand", StringComparison.Ordinal)
			&& !dispatched.Contains("context.SenderIsHost", StringComparison.Ordinal)
			&& !dispatched.Contains("TryAcceptAuthoritativeRevision", StringComparison.Ordinal)
			&& !dispatched.Contains("HandleClientRequest", StringComparison.Ordinal),
			"speed dispatch must pass the verified deterministic context into its transition executor");
		string transition = MethodBody(speed, "TryExecuteDeterministicTransition");
		True(transition.Contains("if (!isDeterministicCommand)", StringComparison.Ordinal)
			&& transition.Contains("Transition == BarrierTransition.None", StringComparison.Ordinal)
			&& transition.Contains("_deterministicBarrierLocked", StringComparison.Ordinal)
			&& transition.Contains("return false", StringComparison.Ordinal),
			"the speed transition executor must reject non-deterministic and locked ordinary commands before apply");
		True(!speed.Contains("_hostRevision", StringComparison.Ordinal)
			&& !speed.Contains("_lastAppliedRevision", StringComparison.Ordinal)
			&& !speed.Contains("BroadcastAuthoritative", StringComparison.Ordinal)
			&& !speed.Contains("SendToAllClients", StringComparison.Ordinal),
			"speed changes must not retain revisioned authoritative direct-broadcast transport");

		string clientAdmission = MethodBody(
			Read(root, "Networking/Determinism/DeterministicSimulation.cs"),
			"ScheduleClientCommand");
		True(AppearsBefore(clientAdmission, "packet is SpeedChangePacket", "return false")
			&& AppearsBefore(clientAdmission, "ReadyManager.HasActiveSyncBarrier", "return false")
			&& clientAdmission.Contains("SpeedChangePacket.CanApplyDuringSyncBarrier", StringComparison.Ordinal),
			"a client-origin normal speed command must be rejected before host timeline scheduling while the sync barrier is active");
	}

	private static void EnsureSyncBarrierPauseAuthorityRemainsClosed(string root)
	{
		string ready = Read(root, "Networking/ReadyManager.cs");
		string barrier = Read(root, "Networking/ReadyManager.SyncBarrier.cs");
		string begin = MethodBody(ready, "BeginSyncBarrier");
		True(begin.Contains("TryBeginSyncBarrier", StringComparison.Ordinal)
			&& begin.Contains("DeterministicSimulation.ScheduleHostCommand", StringComparison.Ordinal)
			&& !begin.Contains("SetPauseWithoutLocalPatch", StringComparison.Ordinal)
			&& !begin.Contains(".Pause(", StringComparison.Ordinal)
			&& !begin.Contains(".Unpause(", StringComparison.Ordinal),
			"the production barrier wrapper must inject deterministic scheduling without direct local pause or unpause");

		string domain = MethodBody(ready, "TryBeginSyncBarrier");
		True(domain.Contains("_syncBarrier.Add", StringComparison.Ordinal)
			&& domain.Contains("ScheduleBarrierPause", StringComparison.Ordinal)
			&& domain.Contains("schedulePause", StringComparison.Ordinal),
			"the barrier domain transition must add the client and queue a deterministic Paused command");
		True(FailedBarrierPauseScheduleRollsBack.IsMatch(domain),
			"a failed deterministic pause schedule must fail and remove the newly opened barrier");

		string snapshot = MethodBody(ready, "BeginSnapshotEpoch");
		True(snapshot.Contains("HasObservedBarrierPause", StringComparison.Ordinal)
			&& AppearsBefore(snapshot, "HasObservedBarrierPause", "MarkTransferStarted"),
			"snapshot transfer must wait until the host observes the deterministic barrier pause applied");
		True(AppearsBefore(domain, "_preBarrierSpeed", "ScheduleBarrierPause"),
			"a captured pre-barrier speed must precede the queued Paused command and snapshot start");

		string finish = MethodBody(barrier, "FinishSyncBarrierIfNeeded");
		True(finish.Contains("ScheduleHostCommand", StringComparison.Ordinal)
			&& finish.Contains("_preBarrierSpeed", StringComparison.Ordinal)
			&& !finish.Contains("SetPauseWithoutLocalPatch", StringComparison.Ordinal)
			&& !finish.Contains(".Pause(", StringComparison.Ordinal)
			&& !finish.Contains(".Unpause(", StringComparison.Ordinal),
			"barrier completion must schedule the captured pre-barrier speed without direct local unpause");
	}

	private static void EnsureLocalSpeedControlsRemainDeterministic(string root)
	{
		string patch = Read(root, "Patches/World/SpeedControlPatch.cs");
		foreach (string prefix in new[] { "SetSpeed_Prefix", "TogglePause_Prefix", "Unpause_Prefix" })
			True(patch.Contains($"{prefix}(", StringComparison.Ordinal)
				&& patch.Contains("CaptureOrPassThrough", StringComparison.Ordinal),
				$"{prefix} must route through the shared Prefix capture boundary");
		string capture = MethodBody(patch, "CaptureOrPassThrough");
		True(capture.Contains("SpeedChangePacket.SubmitLocalChange", StringComparison.Ordinal)
			&& capture.Contains("return false", StringComparison.Ordinal),
			"the shared Prefix capture boundary must schedule intent and block local execution");
		True(!patch.Contains("HarmonyPostfix", StringComparison.Ordinal),
			"SpeedControlScreen mutation capture must not retain Postfix local-apply paths");

		string utils = MethodBody(Read(root, "Misc/Utils.cs"), "PauseSimOnPlayerLeft");
		True(utils.Contains("ScheduleHostCommand", StringComparison.Ordinal)
			&& utils.Contains("SpeedChangePacket.SpeedState.Paused", StringComparison.Ordinal)
			&& !utils.Contains("TogglePause", StringComparison.Ordinal),
			"player-left pause must schedule deterministic Paused instead of toggling local speed");

		string dialog = MethodBody(Read(root, "UI/lib/FUI/FDialog.cs"), "OnShow");
		True(dialog.Contains("MultiplayerSession.InSession", StringComparison.Ordinal),
			"FDialog must reject multiplayer local pause and unpause");
	}

	private static void EnsureNativeSimulationAndPrintingPodRemainPeerDeterministic(string root)
	{
		string patches = Path.Combine(root, "ONI_Together", "Patches");
		foreach (string path in Directory.EnumerateFiles(patches, "*.cs", SearchOption.AllDirectories))
		{
			string source = File.ReadAllText(path);
			foreach (string body in MethodBodies(source))
			{
				bool hostSkip = body.Contains("!MultiplayerSession.IsTransportHost", StringComparison.Ordinal)
					|| body.Contains("MultiplayerSession.IsTransportHost) return false", StringComparison.Ordinal)
					|| body.Contains("MultiplayerSession.IsHost) return false", StringComparison.Ordinal);
				if (hostSkip && (body.Contains("Battery", StringComparison.Ordinal)
					|| body.Contains("Gas", StringComparison.Ordinal)
					|| body.Contains("Flatulence", StringComparison.Ordinal)
					|| body.Contains("Chore", StringComparison.Ordinal)))
					True(false, $"native deterministic simulation is skipped by transport role: {Relative(root, path)}");
			}
		}

		string immigrant = Read(root, "Patches/GamePatches/ImmigrantScreenPatch.cs");
		string optionsPacket = Path.Combine(root, "ONI_Together", "Networking", "Packets", "Social", "ImmigrantOptionsPacket.cs");
		True(!File.Exists(optionsPacket)
			&& !immigrant.Contains("ImmigrantOptionsRequestPacket", StringComparison.Ordinal)
			&& !immigrant.Contains("ImmigrantOptionsPacket", StringComparison.Ordinal)
			&& immigrant.Contains("DeterministicSimulation", StringComparison.Ordinal),
			"printing-pod options must be generated by native deterministic simulation on every peer, not host-relayed state");
		string selection = Read(root, "Networking/Packets/Social/ImmigrantSelectionPacket.cs");
		True(selection.Contains("IDeterministicGameCommand", StringComparison.Ordinal),
			"printing-pod selection must remain a deterministic command");
	}

	private static void EnsureDesyncReportsRequireMatchingVerifiedQuorum(string root)
	{
		string desync = Read(root, "Networking/Determinism/DeterministicSimulation.Desync.cs");
		string simulation = Read(root, "Networking/Determinism/DeterministicSimulation.cs");
		int acceptStart = desync.IndexOf("internal static void AcceptRemoteDesync", StringComparison.Ordinal);
		int validationStart = desync.IndexOf("private static bool TryValidateRemoteDesync", StringComparison.Ordinal);
		True(acceptStart >= 0 && validationStart > acceptStart,
			"remote desync acceptance boundary is missing");
		string acceptance = desync.Substring(acceptStart, validationStart - acceptStart);
		True(desync.Contains("RemoteDesyncQuorum = 2", StringComparison.Ordinal)
			&& desync.Contains("group.Reporters.Count < RemoteDesyncQuorum", StringComparison.Ordinal)
			&& desync.Contains("candidate.Expected.Matches(expected)", StringComparison.Ordinal)
			&& desync.Contains("candidate.Actual.Matches(actual)", StringComparison.Ordinal)
			&& desync.Contains("player.ConnectionGeneration != connectionGeneration", StringComparison.Ordinal)
			&& AppearsBefore(acceptance, "IsolateDesyncReporter(reporterId)", "EscalateSessionDesync("),
			"one report, duplicates, stale generations, or a different actual opinion must isolate only its reporter");
		True(desync.Contains("if (MultiplayerSession.IsTransportHost)", StringComparison.Ordinal)
			&& desync.Contains("EscalateSessionDesync(", StringComparison.Ordinal)
			&& simulation.Contains("DeterministicDesyncReportKind.CommandAdmission", StringComparison.Ordinal)
			&& simulation.Contains("DeterministicDesyncReportKind.InvalidHostOpinion", StringComparison.Ordinal)
			&& simulation.Contains("DeterministicDesyncReportKind.MissingHostOpinion", StringComparison.Ordinal)
			&& simulation.Contains("DeterministicDesyncReportKind.StateMismatch", StringComparison.Ordinal)
			&& simulation.Contains("DeterministicDesyncReportKind.SimulationException", StringComparison.Ordinal),
			"host local faults must halt immediately and every client fault category must report to the host");
	}

	private static void EnsureWorldLoadReconnectLifecycleRemainsTerminal(string root)
	{
		string ready = Read(root, "Networking/ReadyManager.cs");
		string reconnect = Read(root, "Networking/GameClient.Reconnect.cs");
		string phases = Read(root, "Networking/GameClient.WorldLoadPhases.cs");
		True(ready.Contains("SendReadyStatusPacket(ClientReadyState.Loading)", StringComparison.Ordinal)
			&& ready.Contains("BeginLoadingApprovalWait", StringComparison.Ordinal)
			&& ready.Contains("TryRunApprovedWorldLoad", StringComparison.Ordinal)
			&& ready.Contains("EndLoadingApprovalWait", StringComparison.Ordinal),
			"world load must retain loading approval through approved local load completion");
		True(reconnect.Contains("BeginWorldBaselineWait", StringComparison.Ordinal)
			&& reconnect.Contains("ClientReadyState.Ready", StringComparison.Ordinal)
			&& reconnect.Contains("OnReadyAccepted", StringComparison.Ordinal)
			&& reconnect.Contains("SetState(ClientState.InGame)", StringComparison.Ordinal),
			"reconnect must return to ready acknowledgement before entering the game");
		True(phases.Contains("CancelWorldLoadPhase", StringComparison.Ordinal)
			&& phases.Contains("CancelPendingClientWorldLoad", StringComparison.Ordinal)
			&& phases.Contains("SetState(ClientState.Error)", StringComparison.Ordinal)
			&& phases.Contains("Disconnect();", StringComparison.Ordinal),
			"world-load failures must clear pending work and end in terminal disconnect/error state");
	}

	private static void EnsureAllCoroutineOverloadsUseGameplayRootOwnership(string root)
	{
		string patches = Read(root, "Patches/GamePatches/DeterministicGameplayCoroutinePatch.cs");
		string runner = Read(root, "Networking/Determinism/DeterministicGameplayCoroutineRunner.cs");
		True(CountOccurrences(patches, "nameof(MonoBehaviour.StartCoroutine)") == 3
			&& patches.Contains("typeof(IEnumerator)", StringComparison.Ordinal)
			&& patches.Contains("typeof(string)", StringComparison.Ordinal)
			&& patches.Contains("typeof(string), typeof(object)", StringComparison.Ordinal),
			"all three MonoBehaviour.StartCoroutine overloads must route through the deterministic boundary");
		True(CountOccurrences(runner,
			"DeterministicGameplayObjectFilter.IsGameplayCoroutineOwner(owner)") == 2
			&& !runner.Contains("Allow", StringComparison.Ordinal)
			&& !runner.Contains("allow", StringComparison.Ordinal),
			"coroutine admission must use the common SaveLoadRoot gameplay-owner rule without an allowlist");
	}

	private static bool AppearsBefore(string source, string first, string second)
	{
		int firstIndex = source.IndexOf(first, StringComparison.Ordinal);
		int secondIndex = source.IndexOf(second, StringComparison.Ordinal);
		return firstIndex >= 0 && secondIndex > firstIndex;
	}

	private static string MethodBody(string source, string methodName)
	{
		int method = source.IndexOf(methodName + "(", StringComparison.Ordinal);
		True(method >= 0, $"required method is missing: {methodName}");
		int openBrace = source.IndexOf('{', method);
		True(openBrace >= 0, $"required method body is missing: {methodName}");
		return BraceDelimited(source, openBrace);
	}

	private static IEnumerable<string> MethodBodies(string source)
	{
		foreach (Match declaration in MethodDeclaration.Matches(source))
			yield return BraceDelimited(source, declaration.Index + declaration.Length - 1);
	}

	private static string BraceDelimited(string source, int openBrace)
	{
		int depth = 0;
		for (int index = openBrace; index < source.Length; index++)
		{
			if (source[index] == '{')
				depth++;
			else if (source[index] == '}' && --depth == 0)
				return source.Substring(openBrace, index - openBrace + 1);
		}
		throw new InvalidOperationException("unterminated source method body");
	}

	private static int CountOccurrences(string source, string value)
	{
		int count = 0;
		for (int index = 0; (index = source.IndexOf(value, index, StringComparison.Ordinal)) >= 0;
		     index += value.Length)
			count++;
		return count;
	}

	private static string Read(string root, string relativePath)
	{
		string path = Path.Combine(root, "ONI_Together", relativePath);
		True(File.Exists(path), $"contract source is missing: {relativePath}");
		return File.ReadAllText(path);
	}

	private static bool TryRead(string root, string relativePath, out string source)
	{
		string path = Path.Combine(root, "ONI_Together", relativePath);
		if (!File.Exists(path))
		{
			source = string.Empty;
			return false;
		}
		source = File.ReadAllText(path);
		return true;
	}

	private static string Relative(string root, string path) => Path.GetRelativePath(root, path);

	private static string FindRepositoryRoot()
	{
		DirectoryInfo? current = new(Directory.GetCurrentDirectory());
		while (current is not null)
		{
			if (File.Exists(Path.Combine(current.FullName, "ONI_Together.sln")))
				return current.FullName;
			DirectoryInfo nestedRepository = new(Path.Combine(
				current.FullName, "ONI_Together"));
			if (File.Exists(Path.Combine(nestedRepository.FullName, "ONI_Together.sln")))
				return nestedRepository.FullName;
			current = current.Parent;
		}
		throw new DirectoryNotFoundException("ONI_Together repository root not found");
	}

	private static void True(bool condition, string message) =>
		_ = condition ? 0 : throw new InvalidOperationException(message);
}
