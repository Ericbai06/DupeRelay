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
			current = current.Parent;
		}
		throw new DirectoryNotFoundException("ONI_Together repository root not found");
	}

	private static void True(bool condition, string message) =>
		_ = condition ? 0 : throw new InvalidOperationException(message);
}
