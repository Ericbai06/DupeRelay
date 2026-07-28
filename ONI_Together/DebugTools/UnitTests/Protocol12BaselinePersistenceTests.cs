using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Social;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12BaselinePersistenceTests
	{
		[UnitTest(name: "Protocol 12 persisted baseline round-trips complete deterministic state", category: "Determinism")]
		public static UnitTestResult PersistedBaselineRoundTrips()
		{
			// Given
			int[] seedArray = Enumerable.Range(0, 56).ToArray();
			int packetId = PacketRegistry.GetPacketId(new ChatMessagePacket());
			var command = new DeterministicCommand(
				13, 6, 77, packetId, new byte[] { 4, 5 });
			var earlierDamage = new DeterministicWorldDamageTask(
				8.5d, 10, 101, 102, -3, (SimHashes)123456, 7, 294.25f);
			var laterDamage = new DeterministicWorldDamageTask(
				8.5d, 20, 201, 202, 4, (SimHashes)654321, 9, 311.75f);
			DeterministicWorldDamageTask[] damageTasks;
			try
			{
				DeterministicWorldDamageScheduler.Restore(
					new[] { laterDamage, earlierDamage });
				damageTasks = DeterministicWorldDamageScheduler.Capture().ToArray();
			}
			finally
			{
				DeterministicWorldDamageScheduler.Reset();
			}
			var suppression = new[]
			{
				new DeterministicWorldDamageSuppression(301, 1.25f),
				new DeterministicWorldDamageSuppression(302, 2.5f)
			};
			var baseline = new DeterministicBaseline(
				new DeterministicBaseline.ClockState(12, 3.25d, 5),
				new DeterministicBaseline.RandomStates(
					new DeterministicRandomState(1, 2, 3, 4),
					new DeterministicKRandomState(4, 9, seedArray)),
				new DeterministicBaseline.WorldState(
					new DeterministicBaseline.AllocatorState(123, 456, null),
					new DeterministicBaseline.PendingState(
						new[] { command },
						new DeterministicGamePhase(0.125f, 7, true),
						DeterministicImmigrantOfferState.Inactive),
					new DeterministicBaseline.WorldDamageState(
						damageTasks, suppression)));
			byte[] payload = Serialize(DeterministicBaselinePacket.Create(8, baseline));
			var state = (DeterministicSaveState)FormatterServices.GetUninitializedObject(
				typeof(DeterministicSaveState));
			AccessTools.Field(typeof(DeterministicSaveState), "_baselinePayload")
				.SetValue(state, payload);

			// When
			bool restored = state.TryRestore(out DeterministicBaseline output);

			// Then
			DeterministicCommand pending = output.PendingCommands.Single();
			DeterministicWorldDamageTask[] restoredDamage =
				output.WorldDamageTasks.ToArray();
			DeterministicWorldDamageSuppression[] restoredSuppression =
				output.WorldDamageSuppression.ToArray();
			if (!restored || output.Tick != 12 || output.ElapsedSimulationTime != 3.25d
			    || output.CommandSequence != 5
			    || output.RandomState.S0 != 1 || output.RandomState.S3 != 4
			    || output.KRandomState.Inext != 4 || output.KRandomState.Inextp != 9
			    || !output.KRandomState.SeedArray.SequenceEqual(seedArray)
			    || output.NextNetId != 123 || output.NextLifecycleRevision != 456
			    || output.GamePhase.Accumulator != 0.125f
			    || output.GamePhase.SubTick != 7 || !output.GamePhase.HasFirstTickRun
			    || pending.Tick != 13 || pending.Sequence != 6
			    || !pending.Payload.SequenceEqual(new byte[] { 4, 5 })
			    || restoredDamage.Length != 2
			    || restoredDamage[0].DueTime != 8.5d
			    || restoredDamage[0].Sequence != 10
			    || restoredDamage[0].SourceCell != 101
			    || restoredDamage[0].DestinationCell != 102
			    || restoredDamage[0].Offset != -3
			    || restoredDamage[0].ElementHash != (SimHashes)123456
			    || restoredDamage[0].ElementIndex != 7
			    || restoredDamage[0].Temperature != 294.25f
			    || restoredDamage[1].DueTime != 8.5d
			    || restoredDamage[1].Sequence != 20
			    || restoredDamage[1].SourceCell != 201
			    || restoredDamage[1].DestinationCell != 202
			    || restoredDamage[1].Offset != 4
			    || restoredDamage[1].ElementHash != (SimHashes)654321
			    || restoredDamage[1].ElementIndex != 9
			    || restoredDamage[1].Temperature != 311.75f
			    || restoredSuppression.Length != 2
			    || restoredSuppression[0].Cell != 301
			    || restoredSuppression[0].SpawnTime != 1.25f
			    || restoredSuppression[1].Cell != 302
			    || restoredSuppression[1].SpawnTime != 2.5f)
				return UnitTestResult.Fail("Persisted baseline lost deterministic or pending command state");
			return UnitTestResult.Pass(
				"Persisted baseline retains RNG, phase, damage tasks, allocator, cursor, and commands");
		}

		[UnitTest(
			name: "Protocol 12 baseline wire rejects duplicate damage suppression cells",
			category: "Determinism")]
		public static UnitTestResult DuplicateSuppressionCellIsRejected()
		{
			// Given
			DeterministicBaselinePacket packet = DeterministicBaselinePacket.Create(
				1, Protocol12DeterministicFixture.CreateBaseline());
			packet.WorldDamageSuppression.Add(
				new DeterministicWorldDamageSuppression(44, 1f));
			packet.WorldDamageSuppression.Add(
				new DeterministicWorldDamageSuppression(44, 2f));

			// When
			bool rejected;
			try
			{
				Serialize(packet);
				rejected = false;
			}
			catch (InvalidDataException)
			{
				rejected = true;
			}

			// Then
			return rejected
				? UnitTestResult.Pass("Duplicate suppression cells are rejected at the wire boundary")
				: UnitTestResult.Fail("Duplicate suppression cells crossed the baseline wire");
		}

		[UnitTest(
			name: "Protocol 12 baseline round-trips an active immigrant offer",
			category: "Determinism")]
		public static UnitTestResult ActiveImmigrantOfferRoundTrips()
		{
			// Given
			var identity = new ImmigrantOfferIdentity(71, 29);
			var offers = new[]
			{
				CarePackage("BrambleBerry", 3f),
				CarePackage("Muckroot", 1f)
			};
			DeterministicImmigrantOfferState offer =
				ImmigrantOfferState.CreateSnapshot(identity, offers);
			DeterministicBaselinePacket packet = DeterministicBaselinePacket.Create(
				9, Protocol12DeterministicFixture.CreateBaseline(
					immigrantOffer: offer));

			// When
			DeterministicBaseline restored = Deserialize(Serialize(packet)).ToBaseline();

			// Then
			DeterministicImmigrantOfferState output = restored.ImmigrantOffer;
			return output.HasActiveOffer
			       && output.Identity.PrintingPodNetId == identity.PrintingPodNetId
			       && output.Identity.Generation == identity.Generation
			       && output.Commitment == offer.Commitment
			       && output.Offers.Count == offers.Length
			       && output.Offers[0].ContentEquals(offers[0])
			       && output.Offers[1].ContentEquals(offers[1])
				? UnitTestResult.Pass(
					"Baseline preserves active printing-pod identity, commitment, and offer order")
				: UnitTestResult.Fail(
					"Baseline lost active printing-pod offer identity, commitment, or order");
		}

		[UnitTest(
			name: "Protocol 12 baseline explicitly round-trips no active immigrant offer",
			category: "Determinism")]
		public static UnitTestResult InactiveImmigrantOfferRoundTrips()
		{
			// Given
			DeterministicBaselinePacket packet = DeterministicBaselinePacket.Create(
				10, Protocol12DeterministicFixture.CreateBaseline(
					immigrantOffer: DeterministicImmigrantOfferState.Inactive));

			// When
			DeterministicImmigrantOfferState output =
				Deserialize(Serialize(packet)).ToBaseline().ImmigrantOffer;

			// Then
		return !output.HasActiveOffer && output.IsValid
		       && output.Identity.PrintingPodNetId == 0
		       && output.Identity.Generation == 0
		       && (output.Offers == null || output.Offers.Count == 0)
				? UnitTestResult.Pass("Baseline explicitly restores the empty immigrant offer state")
				: UnitTestResult.Fail("Baseline changed an empty immigrant offer into active state");
		}

		[UnitTest(
			name: "Protocol 12 baseline rejects immigrant commitment mismatch without mutating offer state",
			category: "Determinism")]
		public static UnitTestResult InvalidImmigrantOfferDoesNotPolluteExistingState()
		{
			// Given
			var identity = new ImmigrantOfferIdentity(73, 31);
			ImmigrantOptionEntry[] offers = { CarePackage("PinchaPepper", 2f) };
			DeterministicImmigrantOfferState original =
				ImmigrantOfferState.CreateSnapshot(identity, offers);
			var mismatch = new DeterministicImmigrantOfferState(
				identity, new string('a', 64), offers);
			ImmigrantOfferState.Restore(original);
			var packet = DeterministicBaselinePacket.Create(
				11, Protocol12DeterministicFixture.CreateBaseline(
					immigrantOffer: mismatch));

			// When
			bool restoreRejected = !ImmigrantOfferState.Restore(mismatch);
			bool wireRejected = RejectsSerialization(packet);
			DeterministicImmigrantOfferState output = ImmigrantOfferState.Capture();

			// Then
			ImmigrantOfferState.ResetSessionState();
			return restoreRejected && wireRejected && output.HasActiveOffer
			       && output.Commitment == original.Commitment
			       && output.Identity.PrintingPodNetId == identity.PrintingPodNetId
			       && output.Identity.Generation == identity.Generation
				? UnitTestResult.Pass(
					"Malformed immigrant baseline is rejected before it can replace an active offer")
				: UnitTestResult.Fail(
					"Malformed immigrant baseline crossed the wire or polluted active offer state");
		}

		private static byte[] Serialize(DeterministicBaselinePacket packet)
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				packet.Serialize(writer);
			return stream.ToArray();
		}

		private static DeterministicBaselinePacket Deserialize(byte[] payload)
		{
			using var stream = new MemoryStream(payload);
			using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
			var packet = new DeterministicBaselinePacket();
			packet.Deserialize(reader);
			return packet;
		}

		private static bool RejectsSerialization(DeterministicBaselinePacket packet)
		{
			try
			{
				Serialize(packet);
				return false;
			}
			catch (InvalidDataException)
			{
				return true;
			}
		}

		private static ImmigrantOptionEntry CarePackage(string id, float quantity) => new()
		{
			EntryType = 1,
			CarePackageId = id,
			Quantity = quantity,
			CarePackageFacadeId = $"{id}Facade"
		};
	}
}
