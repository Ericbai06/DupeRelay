using System;
using System.IO;
using System.Linq;
using System.Reflection;
using ONI_Together.Misc.World;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests;

public static class WorldLifecycleSnapshotTests
{
	[UnitTest(
		name: "Current lifecycle seal capture is observation-only",
		category: "Networking",
		liveSafe: true,
		headlessUnsupportedReason: "Requires an initialized world lifecycle registry")]
	public static UnitTestResult CurrentLifecycleSealCaptureIsObservationOnly()
	{
		if (Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0)
			return UnitTestResult.Skip("A loaded world is required");
		NetworkIdentityRegistry.LifecycleRevisionSnapshotEntry[] before =
			NetworkIdentityRegistry.GetLifecycleRevisionSnapshot().ToArray();
		(int nextNetIdBefore, ulong revisionBefore) =
			NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
		if (!NetworkIdentityRegistry.TryCaptureLifecycleSeal(
			    out NetworkIdentityRegistry.LifecycleSeal first,
			    out string failure))
			return UnitTestResult.Fail(failure);
		if (!NetworkIdentityRegistry.TryCaptureLifecycleSeal(
			    out NetworkIdentityRegistry.LifecycleSeal second,
			    out failure))
			return UnitTestResult.Fail(failure);
		NetworkIdentityRegistry.LifecycleRevisionSnapshotEntry[] after =
			NetworkIdentityRegistry.GetLifecycleRevisionSnapshot().ToArray();
		(int nextNetIdAfter, ulong revisionAfter) =
			NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
		bool journalUnchanged = before.Length == after.Length
			&& before.Zip(after, (left, right) =>
				left.NetId == right.NetId
				&& left.Revision == right.Revision
				&& left.Tombstoned == right.Tombstoned).All(value => value);
		return first.Matches(second)
		       && journalUnchanged
		       && nextNetIdBefore == nextNetIdAfter
		       && revisionBefore == revisionAfter
			? UnitTestResult.Pass(
				"Repeated lifecycle seal capture leaves registry membership and allocator cursors unchanged")
			: UnitTestResult.Fail(
				$"Lifecycle observation mutated state: seals={first.Matches(second)},"
				+ $"journal={journalUnchanged},netId={nextNetIdBefore}/{nextNetIdAfter},"
				+ $"revision={revisionBefore}/{revisionAfter}");
	}

	[UnitTest(
		name: "Lifecycle seal rejects inconsistent counts and cursor",
		category: "Networking")]
	public static UnitTestResult LifecycleSealRejectsMalformedMetadata()
	{
		bool badCounts = NetworkIdentityRegistry.LifecycleSeal.TryCreate(
			NetworkIdentityRegistry.LifecycleSeal.CurrentSchemaVersion,
			entryCount: 4,
			liveCount: 4,
			tombstoneCount: 1,
			revisionCursor: 7,
			Digest(1),
			out _);
		bool badCursor = NetworkIdentityRegistry.LifecycleSeal.TryCreate(
			NetworkIdentityRegistry.LifecycleSeal.CurrentSchemaVersion,
			entryCount: 4,
			liveCount: 3,
			tombstoneCount: 1,
			revisionCursor: 0,
			Digest(2),
			out _);
		bool badDigest = NetworkIdentityRegistry.LifecycleSeal.TryCreate(
			NetworkIdentityRegistry.LifecycleSeal.CurrentSchemaVersion,
			entryCount: 4,
			liveCount: 3,
			tombstoneCount: 1,
			revisionCursor: 7,
			new byte[SnapshotGridSeal.DigestLength - 1],
			out _);
		return !badCounts && !badCursor && !badDigest
			? UnitTestResult.Pass(
				"Lifecycle seal fails closed on count, cursor, and digest inconsistencies")
			: UnitTestResult.Fail("Malformed lifecycle seal metadata was accepted");
	}

	[UnitTest(
		name: "Lifecycle baseline repair API is absent",
		category: "Networking")]
	public static UnitTestResult LifecycleRepairApiIsAbsent()
	{
		MethodInfo removal = typeof(NetworkIdentityRegistry).GetMethod(
			"ReleaseForAuthoritativeBaselineRemoval",
			BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
		FieldInfo descriptorPayload = typeof(WorldDataPacket).GetField(
			"LifecycleBaseline",
			BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		return removal == null && descriptorPayload == null
			? UnitTestResult.Pass(
				"WorldData validation cannot create, delete, or reconcile lifecycle objects")
			: UnitTestResult.Fail(
				$"Legacy lifecycle repair surface remains: removal={removal != null},"
				+ $"payload={descriptorPayload != null}");
	}

	[UnitTest(
		name: "Lifecycle seal entry hashing ignores randomized OnSpawn insertion order",
		category: "Networking")]
	public static UnitTestResult LifecycleSealOrderIsCanonical()
	{
		var entries = new[]
		{
			new NetworkIdentityRegistry.LifecycleRevisionSnapshotEntry(
				41, 7, true),
			new NetworkIdentityRegistry.LifecycleRevisionSnapshotEntry(
				-9, 3, true),
			new NetworkIdentityRegistry.LifecycleRevisionSnapshotEntry(
				17, 5, true),
			new NetworkIdentityRegistry.LifecycleRevisionSnapshotEntry(
				103, 11, true),
		};
		byte[] expected =
			NetworkIdentityRegistry
				.ComputeTombstoneLifecycleSealDigestForTests(
					entries, revisionCursor: 11);
		var random = new Random(12345);
		for (int attempt = 0; attempt < 64; attempt++)
		{
			NetworkIdentityRegistry.LifecycleRevisionSnapshotEntry[] shuffled =
				entries.OrderBy(_ => random.Next()).ToArray();
			byte[] actual =
				NetworkIdentityRegistry
					.ComputeTombstoneLifecycleSealDigestForTests(
						shuffled, revisionCursor: 11);
			if (!expected.SequenceEqual(actual))
				return UnitTestResult.Fail(
					$"Lifecycle seal changed for insertion order {attempt}");
		}
		return UnitTestResult.Pass(
			"Lifecycle seal hashes NetIds canonically across randomized registration order");
	}

	[UnitTest(
		name: "Serialized identity collisions fail without advancing allocators",
		category: "Networking")]
	public static UnitTestResult
		SerializedIdentityCollisionDoesNotAdvanceAllocator()
	{
		(int nextNetIdBefore, ulong revisionBefore) =
			NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
		bool collisionRejected =
			!NetworkIdentityRegistry.CanRegisterPersistedLoadedIdentity(
				exactFence: true,
				netId: 17,
				revision: 5,
				revisionCursor: 11,
				tombstoned: false,
				revisionAlreadyPresent: false,
				foreignIdentityCollision: true);
		bool duplicateRejected =
			!NetworkIdentityRegistry.CanRegisterPersistedLoadedIdentity(
				exactFence: true,
				netId: 17,
				revision: 5,
				revisionCursor: 11,
				tombstoned: false,
				revisionAlreadyPresent: true,
				foreignIdentityCollision: false);
		bool staleRejected =
			!NetworkIdentityRegistry.CanRegisterPersistedLoadedIdentity(
				exactFence: true,
				netId: 17,
				revision: 12,
				revisionCursor: 11,
				tombstoned: false,
				revisionAlreadyPresent: false,
				foreignIdentityCollision: false);
		(int nextNetIdAfter, ulong revisionAfter) =
			NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
		bool exactDisposition =
			NetworkIdentity.ResolveRegistrationDisposition(
				inSession: true,
				isHost: false,
				isClient: true,
				deterministicActive: false,
				isSimulating: false,
				applyingBaseline: false,
				syncBarrierActive: true,
				exactPersistedLoadFence: true,
				hasSerializedIdentity: true)
			== NetworkIdentityRegistrationDisposition
				.RegisterPersistedExisting
			&& NetworkIdentity.ResolveRegistrationDisposition(
				inSession: true,
				isHost: false,
				isClient: true,
				deterministicActive: false,
				isSimulating: false,
				applyingBaseline: false,
				syncBarrierActive: true,
				exactPersistedLoadFence: true,
				hasSerializedIdentity: false)
			== NetworkIdentityRegistrationDisposition
				.RejectInvalidPersistedIdentity;
		return collisionRejected
		       && duplicateRejected
		       && staleRejected
		       && exactDisposition
		       && nextNetIdBefore == nextNetIdAfter
		       && revisionBefore == revisionAfter
			? UnitTestResult.Pass(
				"Collision, duplicate, stale revision, and missing serialized identity all fail closed without allocator mutation")
			: UnitTestResult.Fail(
				$"Persisted registration drifted: collision="
				+ $"{collisionRejected},duplicate={duplicateRejected},"
				+ $"stale={staleRejected},disposition={exactDisposition},"
				+ $"allocator={nextNetIdBefore}/{nextNetIdAfter},"
				+ $"revision={revisionBefore}/{revisionAfter}");
	}

	private static byte[] Digest(byte marker)
	{
		var digest = new byte[SnapshotGridSeal.DigestLength];
		for (int index = 0; index < digest.Length; index++)
			digest[index] = unchecked((byte)(marker + index));
		return digest;
	}
}
