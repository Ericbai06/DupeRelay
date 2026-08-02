using System.Text.RegularExpressions;

namespace ONI_Together.HeadlessTests;

internal static partial class LegacyGameplayAuthorityContractTests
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
		EnsureImmigrationAdmissionBindsCurrentOffer(root);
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
		string serialize = MethodBody(packet, "public void Serialize");
		string deserializeManifest = MethodBody(
			packet, "private void DeserializeEntityManifest");
		string validate = MethodBody(packet, "private void Validate");
		string applyBaseline = MethodBody(
			simulation, "internal static bool ApplyBaseline");
		string startHost = MethodBody(
			persistence, "internal static void StartHost");
		True(baseline.Contains("DeterministicEntityManifestEntry", StringComparison.Ordinal)
			&& baseline.Contains("StableRootKey", StringComparison.Ordinal)
			&& baseline.Contains("EntityManifest", StringComparison.Ordinal)
			&& packet.Contains("MaxEntityManifestEntries", StringComparison.Ordinal)
			&& AppearsBefore(serialize, "writer.Write(entry.StableRootKey)",
				"writer.Write(entry.NetId)")
			&& deserializeManifest.Contains("BoundedUtf8StringReader.Read", StringComparison.Ordinal)
			&& deserializeManifest.Contains("MaxStableRootKeyChars * 4", StringComparison.Ordinal)
			&& deserializeManifest.Contains("stableRootKey.Length > MaxStableRootKeyChars", StringComparison.Ordinal)
			&& deserializeManifest.Contains("new DeterministicEntityManifestIdentity(", StringComparison.Ordinal)
			&& deserializeManifest.Contains("stableRootKey,", StringComparison.Ordinal)
			&& validate.Contains("entry.StableRootKey.Length > MaxStableRootKeyChars", StringComparison.Ordinal),
			"baseline manifest must bound UTF-8 allocation and round-trip each stable key into the immutable manifest identity");
		True(AppearsBefore(applyBaseline, "ReconcileAndApplyManifest",
			"RestoreDeterministicAllocatorState")
			&& applyBaseline.Contains(
				"out int runtimeNextNetId", StringComparison.Ordinal)
			&& applyBaseline.Contains(
				"_pendingBaselineNextNetId = runtimeNextNetId",
				StringComparison.Ordinal)
			&& AppearsBefore(startHost, "ReconcileAndApplyPersistedManifest",
				"RestoreDeterministicAllocatorState"),
			"baseline apply must bind existing roots before restoring and publishing the resolved new-spawn allocator high-water");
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
			production, "*.cs", SearchOption.AllDirectories)
			.Where(path => !path.Contains(
				$"{Path.DirectorySeparatorChar}DebugTools{Path.DirectorySeparatorChar}",
				StringComparison.Ordinal)))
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
		string client = Read(root, "Networking/GameClient.cs");
		string reconnect = Read(root, "Networking/GameClient.Reconnect.cs");
		string phases = Read(root, "Networking/GameClient.WorldLoadPhases.cs");
		True(ready.Contains("SendReadyStatusPacket(ClientReadyState.Loading)", StringComparison.Ordinal)
			&& ready.Contains("BeginLoadingApprovalWait", StringComparison.Ordinal)
			&& ready.Contains("TryRunApprovedWorldLoad", StringComparison.Ordinal)
			&& ready.Contains("EndLoadingApprovalWait", StringComparison.Ordinal)
			&& AppearsBefore(
				ready, "GameClient.EndLoadingApprovalWait(", "TryRunApprovedWorldLoad(")
			&& client.Contains("DisconnectForWorldLoad", StringComparison.Ordinal)
			&& client.Contains(
				"ShouldCancelPendingWorldLoadOnDisconnect", StringComparison.Ordinal),
			"approved world loading must close its phase before the explicit non-terminal transport handoff");
		True(reconnect.Contains("BeginWorldBaselineWait", StringComparison.Ordinal)
			&& reconnect.Contains("ClientReadyState.Ready", StringComparison.Ordinal)
			&& reconnect.Contains("OnReadyAccepted", StringComparison.Ordinal)
			&& reconnect.Contains("SetState(ClientState.InGame)", StringComparison.Ordinal),
			"reconnect must return to ready acknowledgement before entering the game");
		True(phases.Contains("CancelWorldLoadPhase", StringComparison.Ordinal)
			&& phases.Contains("CancelPendingClientWorldLoad", StringComparison.Ordinal)
			&& phases.Contains("SetError(message)", StringComparison.Ordinal)
			&& client.Contains("_lastError = string.IsNullOrWhiteSpace(message)", StringComparison.Ordinal)
			&& client.Contains("SetState(ClientState.Error)", StringComparison.Ordinal)
			&& phases.Contains("Disconnect();", StringComparison.Ordinal),
			"world-load failures must clear pending work, retain the exact reason, and end in terminal disconnect/error state");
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
