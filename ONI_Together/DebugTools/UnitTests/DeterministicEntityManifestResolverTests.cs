using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Networking.Determinism;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DeterministicEntityManifestResolverTests
	{
		[UnitTest(
			name: "Deterministic entity registry excludes structural save roots without persistent InstanceIDs",
			category: "Determinism")]
		public static UnitTestResult StructuralRootsAreNotPersistentEntities()
		{
			bool zeroExcluded = !DeterministicEntityRegistry.IsValidInstanceId(0);
			bool sentinelExcluded = !DeterministicEntityRegistry.IsValidInstanceId(
				KPrefabID.InvalidInstanceID);
			bool persistentAccepted = DeterministicEntityRegistry.IsValidInstanceId(1010);
			bool reconstructedInventoryExcluded =
				DeterministicEntityRegistry.IsStructuralPrefabHash(
					Hash.SDBMLower("StarmapHexCellInventory"));
			bool gameplayPrefabAccepted =
				!DeterministicEntityRegistry.IsStructuralPrefabHash(
					Hash.SDBMLower("Minion"));
			return zeroExcluded && sentinelExcluded && persistentAccepted
			       && reconstructedInventoryExcluded && gameplayPrefabAccepted
				? UnitTestResult.Pass(
					"World-structure and reconstructed starmap roots are excluded while serialized gameplay entities remain tracked")
				: UnitTestResult.Fail(
					$"Persistent entity classification drifted: zero={zeroExcluded}, " +
					$"sentinel={sentinelExcluded}, persistent={persistentAccepted}, "
					+ $"starmap={reconstructedInventoryExcluded}, gameplay={gameplayPrefabAccepted}");
		}

		[UnitTest(
			name: "Persisted entity manifest remaps only reconstructed element identities",
			category: "Determinism")]
		public static UnitTestResult PersistedManifestRemapsOnlyReconstructedElements()
		{
			const int elementHash = 9001;
			DeterministicEntityRegistry.LocalEntityDescriptor[] locals =
			{
				Local(1010, 101, prefabHash: 1001, worldId: 0, cell: 10),
				Local(3030, 103, prefabHash: elementHash, worldId: 0, cell: 30),
			};
			DeterministicEntityManifestEntry[] manifest =
			{
				Entry(1010, 11, prefabHash: 1001, worldId: 0, cell: 10),
				Entry(2020, 12, prefabHash: elementHash, worldId: 0, cell: 20),
			};
			bool planned = DeterministicEntityRegistry.TryCreatePersistedBindingPlan(
				locals,
				manifest,
				hash => hash == elementHash,
				firstFreshNetId: 20,
				_ => true,
				out int[] targets,
				out int nextNetId);
			if (!planned || targets == null || targets.Length != 2
			    || targets[0] != 11 || targets[1] != 20 || nextNetId != 21)
				return UnitTestResult.Fail(
					$"Element migration plan drifted: planned={planned}, "
					+ $"targets={string.Join(",", targets ?? Array.Empty<int>())}, next={nextNetId}");

			DeterministicEntityRegistry.LocalEntityDescriptor[] missingGameplay =
			{
				locals[1],
			};
			bool missingAccepted =
				DeterministicEntityRegistry.TryCreatePersistedBindingPlan(
					missingGameplay,
					manifest,
					hash => hash == elementHash,
					20,
					_ => true,
					out _,
					out _);
			DeterministicEntityRegistry.LocalEntityDescriptor[] addedGameplay =
			{
				locals[0],
				locals[1],
				Local(4040, 104, prefabHash: 1002, worldId: 0, cell: 40),
			};
			bool additionAccepted =
				DeterministicEntityRegistry.TryCreatePersistedBindingPlan(
					addedGameplay,
					manifest,
					hash => hash == elementHash,
					20,
					_ => true,
					out _,
					out _);
			return !missingAccepted && !additionAccepted
				? UnitTestResult.Pass(
					"Cold-load migration preserves exact gameplay entities while replacing mergeable element identities")
				: UnitTestResult.Fail(
					$"Cold-load migration accepted gameplay drift: missing={missingAccepted}, added={additionAccepted}");
		}

		[UnitTest(
			name: "Runtime entity manifest ignores independently reconstructed elements only",
			category: "Determinism")]
		public static UnitTestResult RuntimeManifestIgnoresOnlyReconstructedElements()
		{
			const int elementHash = 9001;
			DeterministicEntityRegistry.LocalEntityDescriptor[] locals =
			{
				Local(1010, 101, prefabHash: 1001, worldId: 0, cell: 10),
				Local(3030, 103, prefabHash: elementHash, worldId: 0, cell: 30),
			};
			DeterministicEntityManifestEntry[] manifest =
			{
				Entry(1010, 11, prefabHash: 1001, worldId: 0, cell: 10),
				Entry(2020, 12, prefabHash: elementHash, worldId: 0, cell: 20),
			};
			bool resolved = DeterministicEntityRegistry.TryResolveRuntimeManifestDescriptors(
				locals,
				manifest,
				hash => hash == elementHash,
				out int[] localIndices,
				out int[] manifestIndices);
			if (!resolved
			    || !localIndices.SequenceEqual(new[] { 0 })
			    || !manifestIndices.SequenceEqual(new[] { 0 }))
			{
				return UnitTestResult.Fail(
					$"Runtime element filtering drifted: resolved={resolved}, "
					+ $"locals={string.Join(",", localIndices ?? Array.Empty<int>())}, "
					+ $"manifest={string.Join(",", manifestIndices ?? Array.Empty<int>())}");
			}

			bool gameplayMismatchAccepted =
				DeterministicEntityRegistry.TryResolveRuntimeManifestDescriptors(
					new[] { locals[1] },
					manifest,
					hash => hash == elementHash,
					out _,
					out _,
					out string failure);
			bool addedGameplayAccepted =
				DeterministicEntityRegistry.TryResolveRuntimeManifestDescriptors(
					new[]
					{
						locals[0],
						Local(4040, 104, prefabHash: 1002, worldId: 4, cell: 40),
					},
					new[] { manifest[0] },
					static _ => false,
					out _,
					out _,
					out string addedFailure);
			bool addedDiagnostic =
				addedFailure?.Contains("unexpected local key=kpid:4040") == true
				&& addedFailure.Contains(
					"local[netId=104,prefabHash=1002,world=4,cell=40]");
			return !gameplayMismatchAccepted
			       && failure?.Contains("tracked descriptor mismatch") == true
			       && !addedGameplayAccepted
			       && addedDiagnostic
				? UnitTestResult.Pass(
					"Runtime binding tolerates host/client element reconstruction drift, preserves exact gameplay roots, and diagnoses unexpected roots with complete descriptors")
				: UnitTestResult.Fail(
					$"Runtime binding hid or misdiagnosed a missing gameplay root: "
					+ $"missingAccepted={gameplayMismatchAccepted}, "
					+ $"missingFailure={failure ?? "<none>"}, "
					+ $"addedAccepted={addedGameplayAccepted}, "
					+ $"addedFailure={addedFailure ?? "<none>"}");
		}

		[UnitTest(
			name: "Runtime and persisted manifests classify Water by stable prefab hash",
			category: "Determinism",
			headlessUnsupportedReason:
				"Requires the loaded ElementLoader game database")]
		public static UnitTestResult WaterStablePrefabHashIsReconstructed()
		{
			if (ElementLoader.GetElement(new Tag("Water")) == null)
				return UnitTestResult.Skip(
					"Water is unavailable in the current game database");
			int waterPrefabHash = Hash.SDBMLower("Water");
			int minionPrefabHash = Hash.SDBMLower("Minion");
			return DeterministicEntityRegistry.IsReconstructedPrefabHash(
				       waterPrefabHash)
			       && !DeterministicEntityRegistry.IsReconstructedPrefabHash(
				       minionPrefabHash)
				? UnitTestResult.Pass(
					"Element classification uses the same stable string hash serialized in deterministic manifests")
				: UnitTestResult.Fail(
					$"Stable prefab classification drifted: water={waterPrefabHash}, "
					+ $"minion={minionPrefabHash}");
		}

		[UnitTest(
			name: "Runtime manifest retains element classification while ElementLoader is transiently unavailable",
			category: "Determinism",
			headlessUnsupportedReason:
				"Requires the loaded ElementLoader game database")]
		public static UnitTestResult RuntimeManifestRetainsElementClassification()
		{
			Element water = ElementLoader.GetElement(new Tag("Water"));
			if (water == null)
				return UnitTestResult.Skip(
					"Water is unavailable in the current game database");
			int waterPrefabHash = Hash.SDBMLower("Water");
			int minionPrefabHash = Hash.SDBMLower("Minion");
			DeterministicEntityRegistry.RefreshReconstructedPrefabHashes(
				new[] { water });
			DeterministicEntityRegistry.RefreshReconstructedPrefabHashes(
				elements: null);

			return DeterministicEntityRegistry.IsReconstructedPrefabHash(
				       waterPrefabHash)
			       && !DeterministicEntityRegistry.IsReconstructedPrefabHash(
				       minionPrefabHash)
				? UnitTestResult.Pass(
					"Cached element identities survive the save-load interval without hiding ordinary gameplay roots")
				: UnitTestResult.Fail(
					"Transient ElementLoader state erased element reconstruction classification or broadened it to gameplay roots");
		}

		[UnitTest(
			name: "Runtime manifest defers reconstructed elements and mergeable stacks but not eggs",
			category: "Determinism",
			headlessUnsupportedReason:
				"Requires loaded gameplay prefabs and EntitySplitter state")]
		public static UnitTestResult RuntimeManifestDefersOnlyLifecycleReconstructiblePrefabs()
		{
			GameObject basicFabric = Assets.GetPrefab(new Tag("BasicFabric"));
			GameObject wormFruit = Assets.GetPrefab(new Tag("WormBasicFruit"));
			GameObject hatchEgg = Assets.GetPrefab(new Tag("HatchEgg"));
			GameObject artifact = Assets.GetPrefab(
				new Tag("artifact_moonmoonmoon"));
			if (basicFabric == null || wormFruit == null || hatchEgg == null)
				return UnitTestResult.Skip(
					"BasicFabric, WormBasicFruit, or HatchEgg is unavailable in the current game database");

			bool waterDeferred =
				DeterministicEntityRegistry.IsRuntimeDeferredPrefabHash(
					Hash.SDBMLower("Water"));
			bool fabricDeferred =
				DeterministicEntityRegistry.IsRuntimeDeferredPrefabHash(
					Hash.SDBMLower("BasicFabric"));
			bool fruitDeferred =
				DeterministicEntityRegistry.IsRuntimeDeferredPrefabHash(
					Hash.SDBMLower("WormBasicFruit"));
			bool eggDeferred =
				DeterministicEntityRegistry.IsRuntimeDeferredPrefabHash(
					Hash.SDBMLower("HatchEgg"));
			bool artifactDeferred = artifact != null
			                        && DeterministicEntityRegistry
				                        .IsRuntimeDeferredPrefabHash(
					                        Hash.SDBMLower(
						                        "artifact_moonmoonmoon"));
			bool minionDeferred =
				DeterministicEntityRegistry.IsRuntimeDeferredPrefabHash(
					Hash.SDBMLower("Minion"));

			return waterDeferred && fabricDeferred && fruitDeferred
			       && !eggDeferred && !artifactDeferred && !minionDeferred
				? UnitTestResult.Pass(
					"Runtime manifest defers only elements and EntitySplitter pickupables to the authoritative lifecycle baseline; eggs, artifacts, and gameplay roots remain exact")
				: UnitTestResult.Fail(
					$"Runtime deferred classification drifted: water={waterDeferred}, "
					+ $"fabric={fabricDeferred}, fruit={fruitDeferred}, "
					+ $"egg={eggDeferred}, artifact={artifactDeferred}, "
					+ $"minion={minionDeferred}, artifactAvailable={artifact != null}");
		}

		[UnitTest(
			name: "Runtime manifest transaction vacates deferred NetId collisions",
			category: "Determinism")]
		public static UnitTestResult RuntimeManifestTransactionVacatesDeferredCollisions()
		{
			const int deferredHash = 9001;
			DeterministicEntityRegistry.LocalEntityDescriptor[] locals =
			{
				Local(1010, 12, prefabHash: 1001),
				Local(3030, 11, prefabHash: deferredHash),
			};
			DeterministicEntityManifestEntry[] manifest =
			{
				Entry(1010, 11, prefabHash: 1001),
				Entry(2020, 12, prefabHash: deferredHash),
			};

			bool planned = DeterministicEntityRegistry.TryCreatePersistedBindingPlan(
				locals,
				manifest,
				hash => hash == deferredHash,
				static _ => false,
				firstFreshNetId: 20,
				allowRetiredPersistedNetIds: true,
				static _ => true,
				out int[] targets,
				out int nextNetId,
				out int[] retired,
				out string failure);
			return planned
			       && targets.SequenceEqual(new[] { 11, 20 })
			       && nextNetId == 21
			       && retired.SequenceEqual(new[] { 12 })
				? UnitTestResult.Pass(
					"The complete transaction moves deferred roots to fresh NetIds before tracked host identities claim colliding NetIds")
				: UnitTestResult.Fail(
					$"Runtime collision plan drifted: planned={planned}, "
					+ $"targets={string.Join(",", targets ?? Array.Empty<int>())}, "
					+ $"next={nextNetId}, retired="
					+ $"{string.Join(",", retired ?? Array.Empty<int>())}, "
					+ $"failure={failure ?? "<none>"}");
		}

		[UnitTest(
			name: "Runtime manifest fresh allocation starts at the authority floor",
			category: "Determinism")]
		public static UnitTestResult RuntimeManifestFreshAllocationIgnoresLocalDrift()
		{
			const int reconstructedHash = 9001;
			DeterministicEntityRegistry.LocalEntityDescriptor[] locals =
			{
				Local(
					1010,
					localNetId: 5_000,
					prefabHash: reconstructedHash),
			};
			bool planned = DeterministicEntityRegistry.TryCreatePersistedBindingPlan(
				locals,
				Array.Empty<DeterministicEntityManifestEntry>(),
				hash => hash == reconstructedHash,
				firstFreshNetId: 71,
				static _ => true,
				out int[] targets,
				out int nextNetId);
			return planned
			       && targets.SequenceEqual(new[] { 71 })
			       && nextNetId == 72
				? UnitTestResult.Pass(
					"Reconstructed runtime identities start at the authoritative baseline floor even when their local provisional IDs are far ahead")
				: UnitTestResult.Fail(
					$"Local allocator drift raised the runtime authority floor: "
					+ $"planned={planned}, targets="
					+ $"{string.Join(",", targets ?? Array.Empty<int>())}, "
					+ $"next={nextNetId}");
		}

		[UnitTest(
			name: "Runtime manifest preserves surviving stack identities and defers only replacements",
			category: "Determinism")]
		public static UnitTestResult RuntimeManifestPreservesSurvivingStackIdentities()
		{
			const int stackHash = 9002;
			DeterministicEntityRegistry.LocalEntityDescriptor[] locals =
			{
				Local(1010, 101, prefabHash: 1001),
				Local(3030, 103, prefabHash: stackHash),
				Local(4040, 104, prefabHash: stackHash),
			};
			DeterministicEntityManifestEntry[] manifest =
			{
				Entry(1010, 11, prefabHash: 1001),
				Entry(2020, 12, prefabHash: stackHash),
				Entry(3030, 13, prefabHash: stackHash),
			};
			bool planned = DeterministicEntityRegistry.TryCreatePersistedBindingPlan(
				locals,
				manifest,
				static _ => false,
				hash => hash == stackHash,
				firstFreshNetId: 20,
				allowRetiredPersistedNetIds: true,
				static _ => true,
				out int[] targets,
				out int nextNetId,
				out int[] retired,
				out string failure);
			var authoritativeIds = new HashSet<int>(
				manifest.Select(entry => entry.NetId));
			int[] candidates = targets == null
				? Array.Empty<int>()
				: Enumerable.Range(0, targets.Length)
					.Where(index =>
						DeterministicEntityRegistry.RequiresAuthoritativeLifecycleClaim(
							targets[index], authoritativeIds))
					.ToArray();
			return planned
			       && targets.SequenceEqual(new[] { 11, 13, 20 })
			       && candidates.SequenceEqual(new[] { 2 })
			       && retired.SequenceEqual(new[] { 12 })
			       && nextNetId == 21
				? UnitTestResult.Pass(
					"Stable mergeable roots keep authoritative NetIds while only unmatched native replacements enter lifecycle claiming")
				: UnitTestResult.Fail(
					$"Runtime stack preservation drifted: planned={planned}, "
					+ $"targets={string.Join(",", targets ?? Array.Empty<int>())}, "
					+ $"candidates={string.Join(",", candidates)}, "
					+ $"retired={string.Join(",", retired ?? Array.Empty<int>())}, "
					+ $"next={nextNetId}, failure={failure ?? "<none>"}");
		}

		[UnitTest(
			name: "Persisted manifest preserves surviving stack identities and retires only merged stacks",
			category: "Determinism")]
		public static UnitTestResult PersistedManifestMigratesMergedStackIdentities()
		{
			const int stackHash = 9002;
			DeterministicEntityRegistry.LocalEntityDescriptor[] locals =
			{
				Local(1010, 101, prefabHash: 1001),
				Local(3030, 103, prefabHash: stackHash),
				Local(4040, 104, prefabHash: stackHash),
			};
			DeterministicEntityManifestEntry[] manifest =
			{
				Entry(1010, 11, prefabHash: 1001),
				Entry(2020, 12, prefabHash: stackHash),
				Entry(3030, 13, prefabHash: stackHash),
			};
			bool planned = DeterministicEntityRegistry.TryCreatePersistedBindingPlan(
				locals,
				manifest,
				static _ => false,
				hash => hash == stackHash,
				firstFreshNetId: 20,
				allowRetiredPersistedNetIds: true,
				static _ => true,
				out int[] targets,
				out int nextNetId,
				out int[] retired,
				out string failure);
			if (!planned
			    || !targets.SequenceEqual(new[] { 11, 13, 20 })
			    || nextNetId != 21
			    || !retired.SequenceEqual(new[] { 12 }))
				return UnitTestResult.Fail(
					$"Mergeable migration drifted: planned={planned}, "
					+ $"targets={string.Join(",", targets ?? Array.Empty<int>())}, "
					+ $"next={nextNetId}, retired="
					+ $"{string.Join(",", retired ?? Array.Empty<int>())}, "
					+ $"failure={failure ?? "<none>"}");

			bool pendingAccepted =
				DeterministicEntityRegistry.TryCreatePersistedBindingPlan(
					locals,
					manifest,
					static _ => false,
					hash => hash == stackHash,
					firstFreshNetId: 20,
					allowRetiredPersistedNetIds: false,
					static _ => true,
					out _,
					out _,
					out _,
					out _);
			bool ordinaryEntityAccepted =
				DeterministicEntityRegistry.TryCreatePersistedBindingPlan(
					locals,
					manifest,
					static _ => false,
					static _ => false,
					firstFreshNetId: 20,
					allowRetiredPersistedNetIds: true,
					static _ => true,
					out _,
					out _,
					out _,
					out _);
			return !pendingAccepted && !ordinaryEntityAccepted
				? UnitTestResult.Pass(
					"Surviving stack NetIds remain stable; merged NetIds retire only at a command-quiescent save boundary")
				: UnitTestResult.Fail(
					$"Merged identity safety weakened: pending={pendingAccepted}, "
					+ $"ordinary={ordinaryEntityAccepted}");
		}

		[UnitTest(
			name: "Persisted merge classification includes BasicFabric but excludes eggs and artifacts",
			category: "Determinism",
			headlessUnsupportedReason:
				"Requires loaded gameplay prefabs and EntitySplitter state")]
		public static UnitTestResult PersistedMergeClassificationUsesEntitySplitter()
		{
			GameObject basicFabric = Assets.GetPrefab(new Tag("BasicFabric"));
			GameObject hatchEgg = Assets.GetPrefab(new Tag("HatchEgg"));
			GameObject artifact = Assets.GetPrefab(new Tag("artifact_moonmoonmoon"));
			if (basicFabric == null || hatchEgg == null)
				return UnitTestResult.Skip(
					"BasicFabric or HatchEgg prefab is unavailable in the current game database");
			bool fabricMergeable =
				DeterministicEntityRegistry.IsPersistedMergeableEntity(basicFabric);
			bool eggMergeable =
				DeterministicEntityRegistry.IsPersistedMergeableEntity(hatchEgg);
			bool artifactMergeable = artifact != null
			                         && DeterministicEntityRegistry
				                         .IsPersistedMergeableEntity(artifact);
			return fabricMergeable && !eggMergeable && !artifactMergeable
				? UnitTestResult.Pass(
					"EntitySplitter identifies native stack reconstruction without treating eggs or unique artifacts as mergeable")
				: UnitTestResult.Fail(
					$"Mergeable prefab classification drifted: fabric={fabricMergeable}, "
					+ $"egg={eggMergeable}, artifact={artifactMergeable}, "
					+ $"artifactAvailable={artifact != null}");
		}

		[UnitTest(
			name: "Deterministic entity manifest resolves persistent identities independently of local enumeration order",
			category: "Determinism")]
		public static UnitTestResult ManifestResolutionIgnoresLocalEnumerationOrder()
		{
			DeterministicEntityRegistry.LocalEntityDescriptor[] locals =
			{
				Local(1030, 30),
				Local(1010, 10),
				Local(1020, 20)
			};
			DeterministicEntityManifestEntry[] manifest =
			{
				Entry(1020, 720),
				Entry(1030, 730),
				Entry(1010, 710)
			};
			bool resolved = DeterministicEntityRegistry.TryResolveManifestDescriptors(
				locals, manifest, out int[] localIndices);
			bool targetIdsDifferLocally = resolved && localIndices
				.Select((localIndex, manifestIndex) =>
					locals[localIndex].NetId != manifest[manifestIndex].NetId)
				.All(different => different);
			return resolved && targetIdsDifferLocally && localIndices.SequenceEqual(new[] { 2, 0, 1 })
				? UnitTestResult.Pass(
					"Serialized KPrefabID InstanceID keys map host NetIds to the same local roots after enumeration reorder")
				: UnitTestResult.Fail(
					$"Manifest resolution depended on local enumeration order: resolved={resolved}, " +
					$"targetIdsDifferLocally={targetIdsDifferLocally}, " +
					$"indices={string.Join(",", localIndices ?? Array.Empty<int>())}");
		}

		[UnitTest(
			name: "Deterministic entity manifest rejects duplicate missing invalid and mismatched identities",
			category: "Determinism")]
		public static UnitTestResult ManifestResolutionRejectsAmbiguousOrMismatchedIdentity()
		{
			DeterministicEntityRegistry.LocalEntityDescriptor[] locals =
			{
				Local(1010, 10),
				Local(1020, 20)
			};
			bool duplicate = !DeterministicEntityRegistry.TryResolveManifestDescriptors(
				locals, new[] { Entry(1010, 710), Entry(1010, 720) }, out _);
			bool missing = !DeterministicEntityRegistry.TryResolveManifestDescriptors(
				locals, new[] { Entry(1010, 710) }, out _);
			bool instanceIdMismatch = !DeterministicEntityRegistry.TryResolveManifestDescriptors(
				locals, new[] { Entry(1010, 710), Entry(1030, 730) }, out _);
			bool invalidZeroInstanceId = !DeterministicEntityRegistry.TryResolveManifestDescriptors(
				locals, new[]
				{
					Entry(1010, 710),
					new DeterministicEntityManifestEntry(
						new DeterministicEntityManifestIdentity(
							DeterministicEntityRegistry.StableKeyForInstanceId(0),
							720, PrefabHash(1020)),
						new DeterministicEntityManifestLocation(
							WorldId(1020), Cell(1020)))
				}, out _);
			bool invalidSentinelInstanceId = !DeterministicEntityRegistry.TryResolveManifestDescriptors(
				new[]
				{
					Local(KPrefabID.InvalidInstanceID, 10),
					Local(1020, 20)
				},
				new[] { Entry(KPrefabID.InvalidInstanceID, 710), Entry(1020, 720) }, out _);
			bool prefabMismatch = !Resolve(locals, Entry(1010, 710, prefabHash: 99));
			return duplicate && missing && instanceIdMismatch && invalidZeroInstanceId
			       && invalidSentinelInstanceId && prefabMismatch
				? UnitTestResult.Pass(
					"Duplicate, missing, invalid, and mismatched stable identity entries fail closed")
				: UnitTestResult.Fail(
					$"Manifest rejection drifted: duplicate={duplicate}, missing={missing}, " +
					$"instance={instanceIdMismatch}, zero={invalidZeroInstanceId}, " +
					$"sentinel={invalidSentinelInstanceId}, prefab={prefabMismatch}");
		}

		[UnitTest(
			name: "Deterministic entity manifest permits mutable world and cell drift",
			category: "Determinism")]
		public static UnitTestResult ManifestResolutionPermitsMutableLocationDrift()
		{
			DeterministicEntityRegistry.LocalEntityDescriptor[] locals =
			{
				Local(1010, 10, worldId: 0, cell: 100),
				Local(1020, 20, worldId: 1, cell: 200),
			};
			DeterministicEntityManifestEntry[] manifest =
			{
				Entry(1010, 710, worldId: 9, cell: 900),
				Entry(1020, 720, worldId: 8, cell: 800),
			};
			return DeterministicEntityRegistry.TryResolveManifestDescriptors(
				locals, manifest, out int[] indices)
			       && indices.SequenceEqual(new[] { 0, 1 })
				? UnitTestResult.Pass(
					"Stable InstanceID and prefab bindings survive movement while lifecycle baseline owns mutable location")
				: UnitTestResult.Fail(
					"Manifest identity incorrectly depended on mutable world or cell state");
		}

		private static bool Resolve(
			IReadOnlyList<DeterministicEntityRegistry.LocalEntityDescriptor> locals,
			DeterministicEntityManifestEntry entry)
			=> DeterministicEntityRegistry.TryResolveManifestDescriptors(
				locals, new[] { entry, Entry(1020, 720) }, out _);

		private static DeterministicEntityRegistry.LocalEntityDescriptor Local(
			int instanceId, int localNetId, int? prefabHash = null,
			int? worldId = null, int? cell = null)
			=> new(instanceId, localNetId,
				prefabHash ?? PrefabHash(instanceId),
				worldId ?? WorldId(instanceId),
				cell ?? Cell(instanceId));

		private static DeterministicEntityManifestEntry Entry(
			int instanceId, int hostNetId, int? prefabHash = null,
			int? worldId = null, int? cell = null)
			=> new(
				new DeterministicEntityManifestIdentity(
					DeterministicEntityRegistry.StableKeyForInstanceId(instanceId),
					hostNetId, prefabHash ?? PrefabHash(instanceId)),
				new DeterministicEntityManifestLocation(
					worldId ?? WorldId(instanceId), cell ?? Cell(instanceId)));

		private static int PrefabHash(int instanceId) => 10_000 + instanceId;
		private static int WorldId(int instanceId) => instanceId % 3;
		private static int Cell(int instanceId) => instanceId * 10;
	}
}
