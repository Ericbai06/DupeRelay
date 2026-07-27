using System;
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
				Local(30),
				Local(10),
				Local(20)
			};
			DeterministicEntityManifestEntry[] manifest =
			{
				Entry(20),
				Entry(30),
				Entry(10)
			};
			bool resolved = DeterministicEntityRegistry.TryResolveManifestDescriptors(
				locals, manifest, out int[] localIndices);
			return resolved && localIndices.SequenceEqual(new[] { 2, 0, 1 })
				? UnitTestResult.Pass(
					"Persistent NetId keys map manifest entries to the same local roots after enumeration reorder")
				: UnitTestResult.Fail(
					$"Manifest resolution depended on local enumeration order: resolved={resolved}, " +
					$"indices={string.Join(",", localIndices ?? Array.Empty<int>())}");
		}

		[UnitTest(
			name: "Deterministic entity manifest rejects duplicate missing and persistent NetId mismatch entries",
			category: "Determinism")]
		public static UnitTestResult ManifestResolutionRejectsAmbiguousOrMismatchedIdentity()
		{
			DeterministicEntityRegistry.LocalEntityDescriptor[] locals =
			{
				Local(10),
				Local(20)
			};
			bool duplicate = !DeterministicEntityRegistry.TryResolveManifestDescriptors(
				locals, new[] { Entry(10), Entry(10) }, out _);
			bool missing = !DeterministicEntityRegistry.TryResolveManifestDescriptors(
				locals, new[] { Entry(10), Entry(30) }, out _);
			bool persistedNetIdMismatch = !DeterministicEntityRegistry.TryResolveManifestDescriptors(
				locals, new[]
				{
					Entry(10),
					new DeterministicEntityManifestEntry(
						DeterministicEntityRegistry.StableKeyForNetId(20),
						21, PrefabHash(20), WorldId(20), Cell(20))
				}, out _);
			return duplicate && missing && persistedNetIdMismatch
				? UnitTestResult.Pass(
					"Duplicate, missing, and persistent NetId-mismatched manifest entries fail closed")
				: UnitTestResult.Fail(
					$"Manifest rejection drifted: duplicate={duplicate}, missing={missing}, " +
					$"persistentNetIdMismatch={persistedNetIdMismatch}");
		}

		private static DeterministicEntityRegistry.LocalEntityDescriptor Local(int netId)
			=> new(DeterministicEntityRegistry.StableKeyForNetId(netId), netId,
				PrefabHash(netId), WorldId(netId), Cell(netId));

		private static DeterministicEntityManifestEntry Entry(int netId)
			=> new(DeterministicEntityRegistry.StableKeyForNetId(netId), netId,
				PrefabHash(netId), WorldId(netId), Cell(netId));

		private static int PrefabHash(int netId) => 10_000 + netId;
		private static int WorldId(int netId) => netId % 3;
		private static int Cell(int netId) => netId * 10;
	}
}
