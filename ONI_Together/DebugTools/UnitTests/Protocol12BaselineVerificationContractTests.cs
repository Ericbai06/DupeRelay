#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ONI_Together.Misc.World;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12BaselineVerificationContractTests
	{
		private const BindingFlags StaticMethods =
			BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

		[UnitTest(
			name: "Baseline capture call graph is observation-only",
			category: "Protocol")]
		public static UnitTestResult BaselineCaptureCallGraphIsObservationOnly()
		{
			MethodInfo capture = typeof(DeterministicSimulation).GetMethod(
				"CaptureBaseline", StaticMethods);
			MethodBase[] forbidden =
			{
				typeof(DeterministicSimulation).GetMethod(
					"FlushHostGeneratedCommandInbox", StaticMethods),
				typeof(DeterministicConversationState).GetMethod(
					"ResetForBaseline", StaticMethods),
				typeof(DeterministicEntityRegistry).GetMethod(
					"ReconcileAll", StaticMethods),
				typeof(NetworkIdentityRegistry).GetMethod(
					"ReconcileOrphanedLifecycleRevisions", StaticMethods),
				typeof(NetworkIdentityRegistry).GetMethod(
					"RetireDepletedElementLifecycles", StaticMethods),
			};
			if (capture == null || forbidden.Any(method => method == null))
				return UnitTestResult.Fail(
					"Could not resolve the baseline capture observation contract");
			MethodBase reached = forbidden.FirstOrDefault(method =>
				ReflectionExecutionGraph.Reaches(capture, method));
			return reached == null
				? UnitTestResult.Pass(
					"CaptureBaseline validates and observes without flushing, clearing, reconciling, or retiring")
				: UnitTestResult.Fail(
					$"CaptureBaseline reaches mutator {reached.DeclaringType?.Name}.{reached.Name}");
		}

		[UnitTest(
			name: "Entity manifest capture never reconciles live entities",
			category: "Protocol")]
		public static UnitTestResult ManifestCaptureIsObservationOnly()
		{
			MethodInfo capture = typeof(DeterministicEntityRegistry).GetMethod(
				"CaptureManifest", StaticMethods);
			MethodInfo reconcile = typeof(DeterministicEntityRegistry).GetMethod(
				"ReconcileAll", StaticMethods);
			return capture != null && reconcile != null
			       && !ReflectionExecutionGraph.Reaches(capture, reconcile)
				? UnitTestResult.Pass(
					"CaptureManifest fails closed unless the entity registry is already reconciled")
				: UnitTestResult.Fail(
					"CaptureManifest still owns entity reconciliation");
		}

		[UnitTest(
			name: "WorldData provider consumes published artifact without recapture",
			category: "Protocol")]
		public static UnitTestResult WorldDataProviderNeverRecapturesBaseline()
		{
			MethodInfo start = typeof(WorldDataRequestPacket).GetMethod(
				"TryStartWorldData", StaticMethods);
			MethodInfo provider = typeof(WorldDataRequestPacket).GetMethod(
				"TryGetCanonicalWorldSeal", StaticMethods);
			MethodInfo capture = typeof(DeterministicSimulation).GetMethod(
				"CaptureBaseline", StaticMethods);
			bool exact = start != null && provider != null && capture != null
				&& ReflectionExecutionGraph.Reaches(start, provider)
				&& !ReflectionExecutionGraph.Reaches(start, capture);
			return exact
				? UnitTestResult.Pass(
					"Per-request WorldData uses the coordinator-published artifact and never CaptureBaseline")
				: UnitTestResult.Fail(
					"WorldData request path bypasses its artifact provider or recaptures a baseline");
		}

		[UnitTest(
			name: "Canonical artifact deeply freezes baseline collections",
			category: "Protocol")]
		public static UnitTestResult CanonicalArtifactDeeplyFreezesBaseline()
		{
			DeterministicBaseline original =
				Protocol12DeterministicFixture.CreateBaseline();
			var manifest = new List<DeterministicEntityManifestEntry>
			{
				new(
					new DeterministicEntityManifestIdentity(
						"fixture/root", netId: 7, prefabHash: 19),
					new DeterministicEntityManifestLocation(
						worldId: -1, cell: Grid.InvalidCell)),
			};
			original = original.WithAllocatorState(
				nextNetId: 8,
				nextLifecycleRevision: 3,
				manifest,
				original.RegistrationCommitment);
			if (!WorldDataRequestPacket.CanonicalWorldSealArtifact
				    .TryFreezeBaselineForTests(
					    original,
					    out DeterministicBaseline frozen,
					    out string failure))
				return UnitTestResult.Fail(
					$"Could not freeze a valid baseline: {failure}");
			manifest.Clear();
			int frozenSeed =
				frozen.KRandomState.SeedArray[0];
			original.KRandomState.SeedArray[0] ^= int.MaxValue;
			if (original.EntityManifest.Count != 1)
				return UnitTestResult.Fail(
					"Baseline did not own its source manifest collection");
			return frozen.IsValid
			       && frozen.EntityManifest.Count == 0
			       && frozen.KRandomState.SeedArray[0] == frozenSeed
				? UnitTestResult.Pass(
					"Published artifact strips entity descriptors and owns a serialized deep copy")
				: UnitTestResult.Fail(
					"The frozen baseline retained a mutable source collection");
		}

		[UnitTest(
			name: "WorldData has no full-grid or lifecycle descriptor payload",
			category: "Protocol")]
		public static UnitTestResult WorldDataSurfaceContainsOnlySeals()
		{
			string[] forbiddenNames =
			{
				"Chunks",
				"GridChunkCount",
				"LifecycleBaseline",
				"LifecycleBaselineTotalEntries",
				"LifecycleDescriptors",
			};
			FieldInfo[] fields = typeof(WorldDataPacket).GetFields(
				BindingFlags.Instance | BindingFlags.Public
				| BindingFlags.NonPublic);
			FieldInfo offender = fields.FirstOrDefault(field =>
				forbiddenNames.Any(name =>
					field.Name.IndexOf(name, StringComparison.Ordinal) >= 0)
				|| field.FieldType == typeof(ChunkData[])
				|| field.FieldType.Name.Contains(
					"NetworkIdentityBaseline", StringComparison.Ordinal));
			MethodInfo oldRepair =
				typeof(ChunkData).GetMethod(
					"TryPrepareLoadedSaveReconciliation",
					BindingFlags.Instance | BindingFlags.Public
					| BindingFlags.NonPublic);
			return offender == null && oldRepair == null
				? UnitTestResult.Pass(
					"WorldData carries fixed seals only and exposes no repair payload")
				: UnitTestResult.Fail(
					$"Legacy world sidecar remains: field={offender?.Name ?? "none"},"
					+ $"repairMethod={oldRepair != null}");
		}

		[UnitTest(
			name: "Lifecycle seal is fixed-size immutable metadata",
			category: "Protocol")]
		public static UnitTestResult LifecycleSealIsFixedSizeImmutableMetadata()
		{
			byte[] source = Digest(9);
			if (!NetworkIdentityRegistry.LifecycleSeal.TryCreate(
				    NetworkIdentityRegistry.LifecycleSeal.CurrentSchemaVersion,
				    entryCount: 4,
				    liveCount: 3,
				    tombstoneCount: 1,
				    revisionCursor: 12,
				    source,
				    out NetworkIdentityRegistry.LifecycleSeal seal))
				return UnitTestResult.Fail(
					"Could not create a valid synthetic lifecycle seal");
			string originalHex = seal.DigestHex;
			source[0] ^= 0xff;
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(
				       stream, System.Text.Encoding.UTF8, leaveOpen: true))
				seal.Serialize(writer);
			const int expectedWireBytes =
				sizeof(byte) + sizeof(int) * 3 + sizeof(ulong)
				+ SnapshotGridSeal.DigestLength;
			stream.Position = 0;
			NetworkIdentityRegistry.LifecycleSeal decoded;
			using (var reader = new BinaryReader(
				       stream, System.Text.Encoding.UTF8, leaveOpen: true))
				decoded =
					NetworkIdentityRegistry.LifecycleSeal.Deserialize(reader);
			return stream.Length == expectedWireBytes
			       && seal.DigestHex == originalHex
			       && seal.Matches(decoded)
				? UnitTestResult.Pass(
					"Lifecycle registry is represented by immutable fixed-size metadata")
				: UnitTestResult.Fail(
					$"Lifecycle seal round-trip drifted: bytes={stream.Length},"
					+ $"expected={expectedWireBytes}");
		}

		[UnitTest(
			name: "Deterministic baseline wire always omits entity descriptors",
			category: "Protocol")]
		public static UnitTestResult BaselineWireEntityManifestIsAlwaysEmpty()
		{
			DeterministicBaseline source =
				Protocol12DeterministicFixture.CreateBaseline()
					.WithAllocatorState(
						nextNetId: 8,
						nextLifecycleRevision: 9,
						new[]
						{
							new DeterministicEntityManifestEntry(
								new DeterministicEntityManifestIdentity(
									"forbidden/entity",
									7,
									19),
								new DeterministicEntityManifestLocation(
									0,
									1)),
						},
						Protocol12DeterministicFixture
							.CreateRegistrationCommitment());
			DeterministicBaselinePacket packet =
				DeterministicBaselinePacket.Create(5, source);
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(
				       stream,
				       System.Text.Encoding.UTF8,
				       leaveOpen: true))
				packet.Serialize(writer);
			stream.Position = 0;
			var decoded = new DeterministicBaselinePacket();
			using (var reader = new BinaryReader(
				       stream,
				       System.Text.Encoding.UTF8,
				       leaveOpen: true))
				decoded.Deserialize(reader);
			bool empty =
				packet.EntityManifest.Count == 0
				&& decoded.EntityManifest.Count == 0
				&& decoded.ToBaseline().EntityManifest.Count == 0;
			decoded.EntityManifest.Add(
				new DeterministicEntityManifestEntry(
					new DeterministicEntityManifestIdentity(
						"malicious/entity",
						11,
						23),
					new DeterministicEntityManifestLocation(0, 1)));
			bool maliciousRejected;
			try
			{
				using var rejected = new MemoryStream();
				using var writer = new BinaryWriter(rejected);
				decoded.Serialize(writer);
				maliciousRejected = false;
			}
			catch (InvalidDataException)
			{
				maliciousRejected = true;
			}
			return empty && maliciousRejected
				? UnitTestResult.Pass(
					"Baseline wire round-trips an empty manifest and rejects injected descriptors")
				: UnitTestResult.Fail(
					$"Entity descriptor wire boundary drifted: empty="
					+ $"{empty},rejected={maliciousRejected}");
		}

		private static byte[] Digest(byte marker)
		{
			var digest = new byte[SnapshotGridSeal.DigestLength];
			for (int index = 0; index < digest.Length; index++)
				digest[index] = unchecked((byte)(marker + index));
			return digest;
		}
	}
}
#endif
