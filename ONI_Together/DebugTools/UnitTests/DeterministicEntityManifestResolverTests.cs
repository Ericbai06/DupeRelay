using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DeterministicEntityManifestResolverTests
	{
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
			name: "Deterministic entity manifest rejects duplicate missing invalid and mismatched InstanceIDs",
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
			bool worldMismatch = !Resolve(locals, Entry(1010, 710, worldId: 99));
			bool cellMismatch = !Resolve(locals, Entry(1010, 710, cell: 99));
			return duplicate && missing && instanceIdMismatch && invalidZeroInstanceId
			       && invalidSentinelInstanceId && prefabMismatch && worldMismatch
			       && cellMismatch
				? UnitTestResult.Pass(
					"Duplicate, missing, invalid, and mismatched InstanceID manifest entries fail closed")
				: UnitTestResult.Fail(
					$"Manifest rejection drifted: duplicate={duplicate}, missing={missing}, " +
					$"instance={instanceIdMismatch}, zero={invalidZeroInstanceId}, " +
					$"sentinel={invalidSentinelInstanceId}, prefab={prefabMismatch}, " +
					$"world={worldMismatch}, cell={cellMismatch}");
		}

		private static bool Resolve(
			IReadOnlyList<DeterministicEntityRegistry.LocalEntityDescriptor> locals,
			DeterministicEntityManifestEntry entry)
			=> DeterministicEntityRegistry.TryResolveManifestDescriptors(
				locals, new[] { entry, Entry(1020, 720) }, out _);

		private static DeterministicEntityRegistry.LocalEntityDescriptor Local(
			int instanceId, int localNetId)
			=> new(instanceId, localNetId,
				PrefabHash(instanceId), WorldId(instanceId), Cell(instanceId));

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
