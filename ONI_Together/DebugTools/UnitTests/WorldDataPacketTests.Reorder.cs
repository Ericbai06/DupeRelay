#if DEBUG
using System;
using System.IO;
using ONI_Together.Misc.World;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	public static partial class WorldDataPacketTests
	{
		private const long Generation = 41;
		private static readonly DispatchContext HostContext =
			new(1, true, 7, 11);

		[UnitTest(
			name: "WorldData carries exactly one fixed metadata seal",
			category: "Networking")]
		public static UnitTestResult WorldDataFixedSealRoundTrips()
		{
			WorldDataPacket source = Packet();
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(
				       stream, System.Text.Encoding.UTF8, leaveOpen: true))
				source.Serialize(writer);
			if (stream.Length <= 0
			    || stream.Length > WorldDataPacket.MaxCompressedBytes
			    || stream.Length > WorldDataPacket.MaxDecompressedBytes)
				return UnitTestResult.Fail(
					$"Fixed WorldData metadata has an invalid wire size: {stream.Length}");

			stream.Position = 0;
			var decoded = new WorldDataPacket();
			using (var reader = new BinaryReader(
				       stream, System.Text.Encoding.UTF8, leaveOpen: true))
				decoded.Deserialize(reader);
			bool exact =
				decoded.SnapshotGeneration == source.SnapshotGeneration
				&& decoded.HostSimTick == source.HostSimTick
				&& decoded.ChunkIndex == 0
				&& decoded.ChunkCount == 1
				&& decoded.IsFinalChunk
				&& decoded.Seal.Grid.Matches(source.Seal.Grid)
				&& decoded.Seal.Lifecycle.Matches(source.Seal.Lifecycle)
				&& decoded.Seal.RegistrationCommitment.Matches(
					source.Seal.RegistrationCommitment)
				&& decoded.Seal.SaveSha256Hex == source.Seal.SaveSha256Hex
				&& decoded.Seal.StableBaselineCommitmentHex
				== source.Seal.StableBaselineCommitmentHex;
			return exact
				? UnitTestResult.Pass(
					"Existing WorldData framing round-trips one fixed-size grid/lifecycle seal")
				: UnitTestResult.Fail("Fixed WorldData seal changed during round-trip");
		}

		[UnitTest(
			name: "WorldData rejects all multipart and malformed metadata",
			category: "Networking")]
		public static UnitTestResult WorldDataRejectsMultipartMetadata()
		{
			bool rejectedCount = Rejects(packet => packet.ChunkCount = 2);
			bool rejectedIndex = Rejects(packet => packet.ChunkIndex = 1);
			bool rejectedFinal = Rejects(packet => packet.IsFinalChunk = false);
			bool rejectedGeneration =
				Rejects(packet => packet.SnapshotGeneration = 0);
			bool rejectedTick = Rejects(packet => packet.HostSimTick = -1);
			return rejectedCount && rejectedIndex && rejectedFinal
			       && rejectedGeneration && rejectedTick
				? UnitTestResult.Pass(
					"WorldData fails closed unless it is the sole final metadata packet")
				: UnitTestResult.Fail(
					$"Malformed WorldData accepted: count={!rejectedCount},"
					+ $"index={!rejectedIndex},final={!rejectedFinal},"
					+ $"generation={!rejectedGeneration},tick={!rejectedTick}");
		}

		[UnitTest(
			name: "WorldData one-part reorder fence rejects context rotation",
			category: "Networking")]
		public static UnitTestResult WorldDataOnePartFenceRejectsRotation()
		{
			WorldDataPacket.ResetReorderForTests();
			try
			{
				WorldDataPacket packet = Packet();
				WorldDataReorderDecision first =
					WorldDataPacket.EnqueueForTests(packet, HostContext);
				WorldDataReorderDecision duplicate =
					WorldDataPacket.EnqueueForTests(Packet(), HostContext);
				var rotatedConnection = new DispatchContext(1, true, 8, 11);
				WorldDataReorderDecision rotated =
					WorldDataPacket.EnqueueForTests(Packet(), rotatedConnection);
				bool exact =
					first.Result == WorldDataReorderResult.Apply
					&& first.Started
					&& first.ReadyPackets.Count == 1
					&& ReferenceEquals(packet, first.ReadyPackets[0])
					&& duplicate.Result == WorldDataReorderResult.Duplicate
					&& rotated.Result == WorldDataReorderResult.Rejected
					&& rotated.Failure?.Contains(
						"connectionGeneration", StringComparison.Ordinal) == true
					&& WorldDataPacket.ReorderFailedForTests
					&& WorldDataPacket.PendingReorderPacketsForTests == 0;
				return exact
					? UnitTestResult.Pass(
						"Duplicate seals are idempotent and connection rotation fails closed")
					: UnitTestResult.Fail(
						$"One-part fence drifted: first={first.Result},"
						+ $"duplicate={duplicate.Result},rotated={rotated.Result},"
						+ $"failure={rotated.Failure}");
			}
			finally
			{
				WorldDataPacket.ResetReorderForTests();
			}
		}

		[UnitTest(
			name: "WorldData generation switch drops prior one-part fence",
			category: "Networking")]
		public static UnitTestResult WorldDataGenerationSwitchResetsFence()
		{
			WorldDataPacket.ResetReorderForTests();
			try
			{
				WorldDataReorderDecision first =
					WorldDataPacket.EnqueueForTests(Packet(), HostContext);
				WorldDataPacket next = Packet(Generation + 1);
				WorldDataReorderDecision switched =
					WorldDataPacket.EnqueueForTests(next, HostContext);
				return first.Result == WorldDataReorderResult.Apply
				       && switched.Result == WorldDataReorderResult.Apply
				       && switched.Started
				       && switched.ReadyPackets.Count == 1
				       && ReferenceEquals(next, switched.ReadyPackets[0])
				       && !WorldDataPacket.ReorderFailedForTests
					? UnitTestResult.Pass(
						"New canonical generation starts a fresh one-part session fence")
					: UnitTestResult.Fail(
						$"Generation switch drifted: first={first.Result},"
						+ $"switched={switched.Result},started={switched.Started}");
			}
			finally
			{
				WorldDataPacket.ResetReorderForTests();
			}
		}

		private static bool Rejects(Action<WorldDataPacket> mutate)
		{
			WorldDataPacket packet = Packet();
			mutate(packet);
			try
			{
				using var stream = new MemoryStream();
				using var writer = new BinaryWriter(stream);
				packet.Serialize(writer);
				return false;
			}
			catch (InvalidDataException)
			{
				return true;
			}
		}

		private static WorldDataPacket Packet(long generation = Generation)
			=> new()
			{
				SnapshotGeneration = generation,
				HostSimTick = 1234,
				ChunkIndex = 0,
				ChunkCount = 1,
				IsFinalChunk = true,
				Seal = Seal(),
			};

		private static WorldDataSeal Seal()
		{
			if (!SnapshotGridSeal.TryCreate(
				    SnapshotGridSeal.CurrentSchemaVersion,
				    width: 4,
				    height: 3,
				    cellCount: 12,
				    validCellCount: 10,
				    Digest(1),
				    out SnapshotGridSeal grid)
			    || !NetworkIdentityRegistry.LifecycleSeal.TryCreate(
				    NetworkIdentityRegistry.LifecycleSeal.CurrentSchemaVersion,
				    entryCount: 3,
				    liveCount: 2,
				    tombstoneCount: 1,
				    revisionCursor: 11,
				    Digest(2),
				    out NetworkIdentityRegistry.LifecycleSeal lifecycle)
			    || !DeterministicRegistrationCommitment.TryCreate(
				    new[]
				    {
					    new DeterministicRegistrationDescriptor(
						    "state", "test.state", "bucket", "sim", 0),
				    },
				    out DeterministicRegistrationCommitment registration)
			    || !WorldDataSeal.TryCreate(
				    Digest(3),
				    Digest(4),
				    grid,
				    lifecycle,
				    registration,
				    out WorldDataSeal seal))
				throw new InvalidOperationException(
					"Could not construct a synthetic fixed WorldData seal");
			return seal;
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
