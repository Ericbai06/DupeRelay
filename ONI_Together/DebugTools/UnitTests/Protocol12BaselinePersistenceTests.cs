using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Social;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12BaselinePersistenceTests
	{
		[UnitTest(
			name: "Persisted baseline is consumed only at an untouched host load boundary",
			category: "Determinism")]
		public static UnitTestResult PersistedBaselineRequiresExactLoadBoundary()
		{
			var gate = new DeterministicSaveRestoreGate();

			gate.Arm(hasValidBaseline: true, isClientWorld: false);
			bool exactBoundaryAccepted = gate.TryConsume();
			bool replayRejected = !gate.TryConsume();

			gate.Arm(hasValidBaseline: true, isClientWorld: false);
			gate.ObserveSimulationSubTick(deterministicActive: false);
			bool advancedRejected =
				gate.State == DeterministicSaveRestoreGate.RestoreState.Advanced
				&& !gate.TryConsume();

			gate.Arm(hasValidBaseline: true, isClientWorld: false);
			gate.ObserveSimulationSubTick(deterministicActive: true);
			bool deterministicTickPreservesBoundary =
				gate.State
				== DeterministicSaveRestoreGate.RestoreState.LoadedBoundary
				&& gate.TryConsume();

			gate.Arm(hasValidBaseline: true, isClientWorld: true);
			bool clientRejected = !gate.TryConsume();
			gate.Arm(hasValidBaseline: false, isClientWorld: false);
			bool missingRejected = !gate.TryConsume();

			return exactBoundaryAccepted && replayRejected && advancedRejected
			       && deterministicTickPreservesBoundary && clientRejected
			       && missingRejected
				? UnitTestResult.Pass(
					"Only the untouched host load boundary may restore persisted RNG and entity identity; advanced, replayed, client, and missing baselines start fresh")
				: UnitTestResult.Fail(
					$"Persisted restore gate drifted: exact={exactBoundaryAccepted}, "
					+ $"replay={replayRejected}, advanced={advancedRejected}, "
					+ $"deterministic={deterministicTickPreservesBoundary}, "
					+ $"client={clientRejected}, missing={missingRejected}");
		}

		[UnitTest(
			name: "Persisted baseline preserves state without entity descriptor rebound",
			category: "Determinism")]
		public static UnitTestResult PersistedEntityReboundPreservesDeterministicState()
		{
			DeterministicBaseline baseline =
				Protocol12DeterministicFixture.CreateBaseline(
					tick: 42,
					elapsedSimulationTime: 8.4d,
					commandSequence: 17);
			DeterministicBaseline rebound = baseline.WithAllocatorState(
				nextNetId: 89,
				nextLifecycleRevision: 123,
				entityManifest:
				System.Array.Empty<DeterministicEntityManifestEntry>(),
				registrationCommitment:
				Protocol12DeterministicFixture.CreateRegistrationCommitment());
			bool statePreserved =
				rebound.Tick == baseline.Tick
				&& rebound.ElapsedSimulationTime
				== baseline.ElapsedSimulationTime
				&& rebound.CommandSequence == baseline.CommandSequence
				&& rebound.RandomState.S0 == baseline.RandomState.S0
				&& rebound.RandomState.S3 == baseline.RandomState.S3
				&& rebound.KRandomState.Inext
				== baseline.KRandomState.Inext
				&& rebound.KRandomState.Inextp
				== baseline.KRandomState.Inextp
				&& rebound.KRandomState.SeedArray.SequenceEqual(
					baseline.KRandomState.SeedArray)
				&& SameDecks(rebound.ImmigrantDecks, baseline.ImmigrantDecks)
				&& rebound.GamePhase.Accumulator
				== baseline.GamePhase.Accumulator
				&& rebound.ImmigrantOffer.IsValid
				&& rebound.WorldDamageTasks.SequenceEqual(
					baseline.WorldDamageTasks)
				&& rebound.WorldDamageSuppression.SequenceEqual(
					baseline.WorldDamageSuppression);
			bool allocatorRebound =
				rebound.NextNetId == 89
				&& rebound.NextLifecycleRevision == 123
				&& rebound.EntityManifest.Count == 0;
			return statePreserved && allocatorRebound
				? UnitTestResult.Pass(
					"Persisted deterministic state keeps clocks/RNG/schedulers while the baseline remains descriptor-free")
				: UnitTestResult.Fail(
					$"Persisted rebound drifted: state={statePreserved}, "
					+ $"allocator={allocatorRebound}");
		}

		[UnitTest(
			name: "Deterministic baseline fragments fit unreliable wire and reassemble out of order",
			category: "Determinism")]
		public static UnitTestResult DeterministicBaselineFragmentsAreBoundedAndReassemble()
		{
			const long generation = 81;
			DeterministicBaselinePacket source = DeterministicBaselinePacket.Create(
				generation, Protocol12DeterministicFixture.CreateBaseline());
			int commandPacketId =
				PacketRegistry.GetPacketId(new ChatMessagePacket());
			for (int index = 0; index < 100; index++)
			{
				var payload = new byte[4096];
				for (int offset = 0; offset < payload.Length; offset++)
					payload[offset] =
						unchecked((byte)(index * 31 + offset * 17));
				source.PendingCommands.Add(
					new DeterministicCommandPacket(
						new DeterministicCommand(
							index + 1,
							(ulong)(index + 1),
							77,
							commandPacketId,
							payload)));
			}

			List<DeterministicBaselinePacket> fragments =
				DeterministicBaselinePacket.CreateTransferFragments(source);
			if (fragments.Count <= 1)
				return UnitTestResult.Fail(
					"The large deterministic baseline did not exercise fragmentation");
			int largestWire = fragments.Max(fragment =>
				PacketSender.SerializePacketForSending(fragment).Length);
			var reordered = new List<DeterministicBaselinePacket>(fragments);
			reordered.Reverse();
			reordered.Insert(1, reordered[1]);
			if (largestWire > PacketSender.MAX_PACKET_SIZE_UNRELIABLE
			    || !DeterministicBaselinePacket.TryReassembleTransferForTests(
				    reordered, out DeterministicBaselinePacket restored))
			{
				return UnitTestResult.Fail(
					$"Fragment wire/reassembly failed: fragments={fragments.Count}, "
					+ $"largestWire={largestWire}");
			}
			DeterministicBaseline output = restored.ToBaseline();
			return restored.SnapshotGeneration == generation
			       && output.EntityManifest.Count == 0
			       && output.PendingCommands.Count
			       == source.PendingCommands.Count
			       && output.PendingCommands.First().Payload.SequenceEqual(
				       source.PendingCommands.First().Payload)
			       && output.PendingCommands.Last().Payload.SequenceEqual(
				       source.PendingCommands.Last().Payload)
				? UnitTestResult.Pass(
					$"{fragments.Count} out-of-order fragments reassemble exactly; "
					+ $"largest wire packet is {largestWire} bytes")
				: UnitTestResult.Fail(
					"Reassembled deterministic baseline lost generation or command payload");
		}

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
			DeterministicImmigrantDeckState immigrantDecks =
				DeterministicImmigrantDecks.Capture();
			var baseline = new DeterministicBaseline(
				new DeterministicBaseline.ClockState(12, 3.25d, 5),
				new DeterministicBaseline.RandomStates(
					new DeterministicRandomState(1, 2, 3, 4),
					new DeterministicKRandomState(4, 9, seedArray),
					immigrantDecks),
				new DeterministicBaseline.WorldState(
					new DeterministicBaseline.AllocatorState(123, 456, null),
					new DeterministicBaseline.PendingState(
						new[] { command },
						new DeterministicGamePhase(0.125f, 7, true),
						DeterministicImmigrantOfferState.Inactive),
					new DeterministicBaseline.WorldDamageState(
						damageTasks, suppression)),
				Protocol12DeterministicFixture.CreateRegistrationCommitment());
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
			    || !SameDecks(output.ImmigrantDecks, immigrantDecks)
			    || output.NextNetId != 123 || output.NextLifecycleRevision != 456
			    || !output.RegistrationCommitment.Matches(
				    baseline.RegistrationCommitment)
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
				return UnitTestResult.Fail("Persisted baseline lost deterministic decks or pending command state");
			return UnitTestResult.Pass(
				"Persisted baseline retains RNG, immigrant decks, phase, damage tasks, allocator, registration commitment, cursor, and commands");
		}

		[UnitTest(
			name: "Protocol 12 baseline registration commitment has an exact fixed wire shape",
			category: "Determinism")]
		public static UnitTestResult
			BaselineRegistrationCommitmentHasExactWireShape()
		{
			DeterministicBaseline baseline =
				Protocol12DeterministicFixture.CreateBaseline();
			DeterministicBaseline restored =
				Deserialize(Serialize(
					DeterministicBaselinePacket.Create(3, baseline)))
					.ToBaseline();
			bool roundTrip =
				restored.RegistrationCommitment.Matches(
					baseline.RegistrationCommitment);
			DeterministicBaselinePacket invalidSchema =
				DeterministicBaselinePacket.Create(3, baseline);
			invalidSchema.RegistrationSchemaVersion++;
			DeterministicBaselinePacket invalidCounts =
				DeterministicBaselinePacket.Create(3, baseline);
			invalidCounts.RegistrationSchedulerCount++;
			DeterministicBaselinePacket invalidDigest =
				DeterministicBaselinePacket.Create(3, baseline);
			invalidDigest.RegistrationDigest = new byte[
				DeterministicRegistrationCommitment.DigestLength - 1];
			bool rejectsMutations =
				RejectsSerialization(invalidSchema)
				&& RejectsSerialization(invalidCounts)
				&& RejectsSerialization(invalidDigest);
			bool rejectsTruncation = RejectsMalformedPayload(writer =>
			{
				WriteBaselinePrefix(writer);
				writer.Write(0);
				DeterministicRegistrationCommitment commitment =
					baseline.RegistrationCommitment;
				writer.Write(commitment.SchemaVersion);
				writer.Write(commitment.Count);
				writer.Write(commitment.StateCount);
				writer.Write(commitment.SchedulerCount);
				writer.Write(commitment.CopyDigest(), 0,
					DeterministicRegistrationCommitment.DigestLength - 1);
			});
			return roundTrip && rejectsMutations && rejectsTruncation
				? UnitTestResult.Pass(
					"Baseline commits schema/counts plus exactly 32 SHA-256 bytes and rejects malformed or truncated variants")
				: UnitTestResult.Fail(
					$"Registration commitment wire drifted: roundTrip="
					+ $"{roundTrip},mutations={rejectsMutations},"
					+ $"truncation={rejectsTruncation}");
		}

		private static bool SameDecks(
			DeterministicImmigrantDeckState left,
			DeterministicImmigrantDeckState right)
			=> left.RarityDeck.SequenceEqual(right.RarityDeck)
				&& left.PodTraitConfigurations.Select(item => (item.First, item.Second))
					.SequenceEqual(right.PodTraitConfigurations.Select(item =>
						(item.First, item.Second)));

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

		[UnitTest(
			name: "Protocol 12 rejects malicious 7-bit baseline and immigrant strings before allocation",
			category: "Determinism")]
		public static UnitTestResult RejectsHugeDeclaredStringsBeforeAllocation()
		{
			bool stableRootKey = RejectsMalformedPayload(WriteStableRootKeyPayload);
			bool commitment = RejectsMalformedPayload(WriteCommitmentPayload);
			bool optionStrings = OptionStringFields.All(field =>
				RejectsMalformedPayload(writer => WriteOptionPayload(writer, field)));
			return stableRootKey && commitment && optionStrings
				? UnitTestResult.Pass(
					"All baseline and immigrant option strings reject oversized 7-bit declarations before allocation")
				: UnitTestResult.Fail(
					$"Oversized string admission drifted: stableRootKey={stableRootKey}, " +
					$"commitment={commitment}, optionStrings={optionStrings}");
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

		private static readonly OptionStringField[] OptionStringFields =
		{
			OptionStringField.Name,
			OptionStringField.PersonalityId,
			OptionStringField.TraitId,
			OptionStringField.StressTraitId,
			OptionStringField.JoyTraitId,
			OptionStringField.StickerType,
			OptionStringField.SkillAptitudeId,
			OptionStringField.StartingLevelId,
			OptionStringField.CarePackageId,
			OptionStringField.CarePackageFacadeId,
		};

		private enum OptionStringField
		{
			Name,
			PersonalityId,
			TraitId,
			StressTraitId,
			JoyTraitId,
			StickerType,
			SkillAptitudeId,
			StartingLevelId,
			CarePackageId,
			CarePackageFacadeId,
		}

		private static bool RejectsMalformedPayload(System.Action<BinaryWriter> write)
		{
			try
			{
				using var stream = new MemoryStream();
				using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
				write(writer);
				stream.Position = 0;
				using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
				var packet = new DeterministicBaselinePacket();
				packet.Deserialize(reader);
				return false;
			}
			catch (InvalidDataException)
			{
				return true;
			}
			catch (EndOfStreamException)
			{
				return true;
			}
		}

		private static void WriteStableRootKeyPayload(BinaryWriter writer)
		{
			WriteBaselinePrefix(writer);
			writer.Write(1);
			WriteHugeStringDeclaration(writer);
		}

		private static void WriteCommitmentPayload(BinaryWriter writer)
		{
			WriteBaselinePrefix(writer);
			writer.Write(0);
			WriteBaselineSuffixBeforeOffer(writer);
			writer.Write(true);
			writer.Write(1);
			writer.Write(0);
			WriteHugeStringDeclaration(writer);
		}

		private static void WriteOptionPayload(BinaryWriter writer, OptionStringField field)
		{
			WriteBaselinePrefix(writer);
			writer.Write(0);
			WriteBaselineSuffixBeforeOffer(writer);
			writer.Write(true);
			writer.Write(1);
			writer.Write(0);
			writer.Write(new string('a', 64));
			writer.Write(1);
			WriteOptionWithMalformedString(writer, field);
		}

		private static void WriteBaselinePrefix(BinaryWriter writer)
		{
			writer.Write(1L);
			writer.Write(0L);
			writer.Write(0d);
			writer.Write(0UL);
			writer.Write(1UL);
			writer.Write(2UL);
			writer.Write(3UL);
			writer.Write(4UL);
			writer.Write(4);
			writer.Write(9);
			writer.Write(56);
			for (int index = 0; index < 56; index++)
				writer.Write(index);
			writer.Write(0);
			writer.Write(0);
			writer.Write(1);
			writer.Write(1UL);
		}

		private static void WriteBaselineSuffixBeforeOffer(BinaryWriter writer)
		{
			DeterministicRegistrationCommitment commitment =
				Protocol12DeterministicFixture.CreateRegistrationCommitment();
			writer.Write(commitment.SchemaVersion);
			writer.Write(commitment.Count);
			writer.Write(commitment.StateCount);
			writer.Write(commitment.SchedulerCount);
			writer.Write(commitment.CopyDigest());
			writer.Write(0f);
			writer.Write(0);
			writer.Write(false);
			writer.Write(0);
			writer.Write(0);
			writer.Write(0);
		}

		private static void WriteOptionWithMalformedString(
			BinaryWriter writer,
			OptionStringField field)
		{
			bool carePackage = field is OptionStringField.CarePackageId
				or OptionStringField.CarePackageFacadeId;
			writer.Write(carePackage ? 1 : 0);
			if (carePackage)
			{
				WriteCandidate(writer, field, OptionStringField.CarePackageId);
				writer.Write(1f);
				WriteCandidate(writer, field, OptionStringField.CarePackageFacadeId);
				return;
			}
			WriteCandidate(writer, field, OptionStringField.Name);
			WriteCandidate(writer, field, OptionStringField.PersonalityId);
			writer.Write(field == OptionStringField.TraitId ? 1 : 0);
			if (field == OptionStringField.TraitId)
				WriteCandidate(writer, field, OptionStringField.TraitId);
			WriteCandidate(writer, field, OptionStringField.StressTraitId);
			WriteCandidate(writer, field, OptionStringField.JoyTraitId);
			writer.Write(0);
			WriteCandidate(writer, field, OptionStringField.StickerType);
			writer.Write(field == OptionStringField.SkillAptitudeId ? 1 : 0);
			if (field == OptionStringField.SkillAptitudeId)
			{
				WriteCandidate(writer, field, OptionStringField.SkillAptitudeId);
				writer.Write(1f);
			}
			writer.Write(field == OptionStringField.StartingLevelId ? 1 : 0);
			if (field == OptionStringField.StartingLevelId)
				WriteCandidate(writer, field, OptionStringField.StartingLevelId);
		}

		private static void WriteCandidate(
			BinaryWriter writer,
			OptionStringField actual,
			OptionStringField candidate)
		{
			if (actual == candidate)
				WriteHugeStringDeclaration(writer);
			else
				writer.Write("valid");
		}

		private static void WriteHugeStringDeclaration(BinaryWriter writer)
		{
			uint value = int.MaxValue;
			while (value >= 0x80)
			{
				writer.Write((byte)(value | 0x80));
				value >>= 7;
			}
			writer.Write((byte)value);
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
