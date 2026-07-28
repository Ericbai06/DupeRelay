using System.IO;
using System.Reflection;
using System.Collections.Generic;
using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Social;

namespace ONI_Together.DebugTools.UnitTests;

public static class ImmigrationAuthorityTests
{
	private const string CanonicalOfferCommitment =
		"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

	[UnitTest(name: "Immigration: selection wire carries deterministic selected option payload", category: "Networking")]
	public static UnitTestResult SelectionWireCarriesAuthoritativePayload()
	{
		ImmigrantOptionEntry option = ValidCarePackage();
		const int offerGeneration = 47;
		var packet = new ImmigrantSelectionPacket
		{
			PrintingPodNetId = 3,
			RejectAll = false,
			SelectedOption = option
		};
		if (!TrySetOfferGeneration(packet, offerGeneration, out string failure)
			|| !TrySetOfferCommitment(packet, CanonicalOfferCommitment, out failure))
			return UnitTestResult.Fail(failure);

		using var stream = new MemoryStream();
		using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
			packet.Serialize(writer);
		stream.Position = 0;
		var copy = new ImmigrantSelectionPacket();
		using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true))
			copy.Deserialize(reader);

		return copy.PrintingPodNetId == 3 && !copy.RejectAll
			&& TryGetOfferGeneration(copy, out int copiedGeneration, out failure)
			&& copiedGeneration == offerGeneration
			&& TryGetOfferCommitment(copy, out string copiedCommitment, out failure)
			&& copiedCommitment == CanonicalOfferCommitment
			&& copy.SelectedOption.ContentEquals(option)
			? UnitTestResult.Pass("Selection request roundtrips telepad, offer generation, commitment, and full authoritative option payload")
			: UnitTestResult.Fail("Selection payload did not roundtrip");
	}

	[UnitTest(name: "Immigration: reject-all wire omits option payload", category: "Networking")]
	public static UnitTestResult RejectAllWireOmitsOptionPayload()
	{
		const int telepadNetId = 3;
		const int offerGeneration = 47;
		if (!TryCreateBoundRejectAll(telepadNetId, offerGeneration,
			    CanonicalOfferCommitment,
			    out ImmigrantSelectionPacket packet, out string failure))
			return UnitTestResult.Fail(failure);
		using var stream = new MemoryStream();
		using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
			packet.Serialize(writer);
		stream.Position = 0;
		var copy = new ImmigrantSelectionPacket();
		using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true))
			copy.Deserialize(reader);

		return copy.PrintingPodNetId == telepadNetId && copy.RejectAll
			&& TryGetOfferGeneration(copy, out int copiedGeneration, out failure)
			&& copiedGeneration == offerGeneration
			&& TryGetOfferCommitment(copy, out string copiedCommitment, out failure)
			&& copiedCommitment == CanonicalOfferCommitment && !copy.SelectedOption.IsValid
			? UnitTestResult.Pass("Reject-all serializes its bound telepad, offer generation, and commitment without an option payload")
			: UnitTestResult.Fail("Reject-all payload did not preserve its sentinel semantics");
	}

	[UnitTest(name: "Immigration: selection requires verified deterministic admission", category: "Networking")]
	public static UnitTestResult SelectionRequiresVerifiedDeterministicAdmission()
	{
		FieldInfo simulating = AccessTools.Field(typeof(DeterministicSimulation), "_simulating");
		bool originalSimulating = (bool)simulating.GetValue(null);
		try
		{
			simulating.SetValue(null, true);
			ImmigrantOptionEntry option = ValidCarePackage();
			var direct = new DispatchContext(42, senderIsHost: false);
			var timeline = direct.AsVerifiedHostBroadcast();
			var ordinary = new ImmigrantSelectionAdmission(
				new ImmigrantOfferIdentity(1, 0), false, option);
			var invalidPod = new ImmigrantSelectionAdmission(
				new ImmigrantOfferIdentity(-1, 0), false, option);
			var malformedRejectAll = new ImmigrantSelectionAdmission(
				new ImmigrantOfferIdentity(1, 0), true, option);
			bool ordinaryAccepted = ImmigrantSelectionPacket.IsSelectionRequestValid(
				timeline, protocolVerified: true, ordinary);
			bool directRejected = !ImmigrantSelectionPacket.IsSelectionRequestValid(
				direct, true, ordinary);
			bool unverifiedRejected = !ImmigrantSelectionPacket.IsSelectionRequestValid(
				timeline, false, ordinary);
			bool malformedRejected = !ImmigrantSelectionPacket.IsSelectionRequestValid(
				timeline, true, invalidPod)
				&& !ImmigrantSelectionPacket.IsSelectionRequestValid(
					timeline, true, malformedRejectAll);

			return ordinaryAccepted && directRejected && unverifiedRejected && malformedRejected
				? UnitTestResult.Pass("Only verified deterministic selection payloads with valid wire shape reach offer admission")
				: UnitTestResult.Fail(
					$"Selection transport admission drifted: ordinary={ordinaryAccepted}, " +
					$"directRejected={directRejected}, unverifiedRejected={unverifiedRejected}, malformedRejected={malformedRejected}");
		}
		finally
		{
			simulating.SetValue(null, originalSimulating);
		}
	}

	[UnitTest(name: "Immigration: delivery and reject-all bind current telepad offer generation", category: "Networking")]
	public static UnitTestResult CurrentOfferAdmissionRejectsForgedAndStaleSelections()
	{
		const int currentTelepadNetId = 41;
		const int otherTelepadNetId = 42;
		const int currentOfferGeneration = 73;
		ImmigrantOptionEntry offeredDuplicant = ValidDuplicant("CurrentOfferDuplicant");
		ImmigrantOptionEntry offeredCarePackage = ValidCarePackage("CurrentOfferCarePackage");
		IReadOnlyList<ImmigrantOptionEntry> currentOffers =
			new[] { offeredDuplicant, offeredCarePackage };
		ImmigrantOptionEntry globallyConfiguredDuplicant =
			ValidDuplicant("GloballyConfiguredButNotOfferedDuplicant");
		globallyConfiguredDuplicant.PersonalityId =
			"GloballyConfiguredButNotOfferedPersonality";
		ImmigrantOptionEntry globallyConfiguredCarePackage =
			ValidCarePackage("GloballyConfiguredButNotOfferedCarePackage");

		bool acceptsCurrentDuplicant = TryValidateCurrentOfferAdmission(
			currentTelepadNetId, currentOfferGeneration, currentOffers,
			currentTelepadNetId, currentOfferGeneration, rejectAll: false,
			offeredDuplicant, out string failure);
		bool acceptsCurrentCarePackage = TryValidateCurrentOfferAdmission(
			currentTelepadNetId, currentOfferGeneration, currentOffers,
			currentTelepadNetId, currentOfferGeneration, rejectAll: false,
			offeredCarePackage, out failure);
		bool rejectsGloballyConfiguredDuplicant = !TryValidateCurrentOfferAdmission(
			currentTelepadNetId, currentOfferGeneration, currentOffers,
			currentTelepadNetId, currentOfferGeneration, rejectAll: false,
			globallyConfiguredDuplicant, out failure);
		bool rejectsGloballyConfiguredCarePackage = !TryValidateCurrentOfferAdmission(
			currentTelepadNetId, currentOfferGeneration, currentOffers,
			currentTelepadNetId, currentOfferGeneration, rejectAll: false,
			globallyConfiguredCarePackage, out failure);
		bool rejectsOtherTelepad = !TryValidateCurrentOfferAdmission(
			currentTelepadNetId, currentOfferGeneration, currentOffers,
			otherTelepadNetId, currentOfferGeneration, rejectAll: false,
			offeredCarePackage, out failure);
		bool rejectsStaleGeneration = !TryValidateCurrentOfferAdmission(
			currentTelepadNetId, currentOfferGeneration, currentOffers,
			currentTelepadNetId, currentOfferGeneration - 1, rejectAll: false,
			offeredCarePackage, out failure);
		bool rejectsUnboundRejectAll = !TryValidateCurrentOfferAdmission(
			currentTelepadNetId, currentOfferGeneration, currentOffers,
			printingPodNetId: 0, currentOfferGeneration, rejectAll: true,
			ImmigrantOptionEntry.INVALID, out failure);
		bool rejectsStaleRejectAll = !TryValidateCurrentOfferAdmission(
			currentTelepadNetId, currentOfferGeneration, currentOffers,
			currentTelepadNetId, currentOfferGeneration - 1, rejectAll: true,
			ImmigrantOptionEntry.INVALID, out failure);
		bool acceptsBoundRejectAll = TryValidateCurrentOfferAdmission(
			currentTelepadNetId, currentOfferGeneration, currentOffers,
			currentTelepadNetId, currentOfferGeneration, rejectAll: true,
			ImmigrantOptionEntry.INVALID, out failure);

		return acceptsCurrentDuplicant && acceptsCurrentCarePackage
			&& rejectsGloballyConfiguredDuplicant && rejectsGloballyConfiguredCarePackage
			&& rejectsOtherTelepad && rejectsStaleGeneration
			&& rejectsUnboundRejectAll && rejectsStaleRejectAll && acceptsBoundRejectAll
			? UnitTestResult.Pass("Only exact current telepad offers, including bound reject-all, pass before delivery")
			: UnitTestResult.Fail(
				$"Current-offer admission drifted: currentDuplicant={acceptsCurrentDuplicant}, " +
				$"currentCarePackage={acceptsCurrentCarePackage}, " +
				$"globalDuplicantRejected={rejectsGloballyConfiguredDuplicant}, " +
				$"globalCarePackageRejected={rejectsGloballyConfiguredCarePackage}, " +
				$"otherTelepadRejected={rejectsOtherTelepad}, staleGenerationRejected={rejectsStaleGeneration}, " +
				$"unboundRejectAllRejected={rejectsUnboundRejectAll}, staleRejectAllRejected={rejectsStaleRejectAll}, " +
				$"boundRejectAllAccepted={acceptsBoundRejectAll}, failure={failure}");
	}

	[UnitTest(
		name: "Immigration: baseline restore preserves active offer selection admission",
		category: "Networking")]
	public static UnitTestResult RestoredOfferAdmitsOnlyItsCommittedSelection()
	{
		// Given
		var identity = new ImmigrantOfferIdentity(59, 83);
		ImmigrantOptionEntry offered = ValidCarePackage("RestoredOffer");
		DeterministicImmigrantOfferState state =
			ImmigrantOfferState.CreateSnapshot(identity, new[] { offered });
		var admitted = new ImmigrantSelectionPacket
		{
			PrintingPodNetId = identity.PrintingPodNetId,
			OfferGeneration = identity.Generation,
			OfferCommitment = state.Commitment,
			SelectedOption = offered
		};
		var rejected = new ImmigrantSelectionPacket
		{
			PrintingPodNetId = identity.PrintingPodNetId,
			OfferGeneration = identity.Generation,
			OfferCommitment = state.Commitment,
			SelectedOption = ValidCarePackage("NotInRestoredOffer")
		};

		try
		{
			if (!ImmigrantOfferState.Restore(state))
				return UnitTestResult.Fail("Could not restore an active immigrant offer snapshot");

			// When
			bool acceptsRestored = ImmigrantOfferState.IsCurrentAdmissionValid(admitted);
			bool rejectsUnoffered = !ImmigrantOfferState.IsCurrentAdmissionValid(rejected);
			bool unresolvedConsumeRetainsOffer =
				!ImmigrantOfferState.TryConsume(admitted, out _)
				&& ImmigrantOfferState.Capture().Commitment == state.Commitment;

			// Then
			return acceptsRestored && rejectsUnoffered && unresolvedConsumeRetainsOffer
				? UnitTestResult.Pass(
					"Restored join/reconnect offer admits only committed selections and waits for its telepad")
				: UnitTestResult.Fail(
					"Restored offer admitted an unoffered option or consumed without its telepad");
		}
		finally
		{
			ImmigrantOfferState.ResetSessionState();
		}
	}

	[UnitTest(
		name: "Immigration: persisted host startup restores active offer before selection admission",
		category: "Networking")]
	public static UnitTestResult PersistedHostStartupRestoresOfferAdmission()
	{
		var identity = new ImmigrantOfferIdentity(67, 97);
		ImmigrantOptionEntry offered = ValidCarePackage("PersistedHostOffer");
		DeterministicImmigrantOfferState state =
			ImmigrantOfferState.CreateSnapshot(identity, new[] { offered });
		var selection = new ImmigrantSelectionPacket
		{
			PrintingPodNetId = identity.PrintingPodNetId,
			OfferGeneration = identity.Generation,
			OfferCommitment = state.Commitment,
			SelectedOption = offered,
		};
		MethodInfo startHost = AccessTools.Method(
			typeof(DeterministicSimulation), "StartHost",
			new[] { typeof(DeterministicBaseline) });
		MethodInfo restore = AccessTools.Method(
			typeof(ImmigrantOfferState), "Restore");

		try
		{
			bool startupRestoresOffer = ReflectionExecutionGraph.Reaches(startHost, restore);
			bool selectionAdmitted = ImmigrantOfferState.Restore(state)
				&& ImmigrantOfferState.IsCurrentAdmissionValid(selection);
			return startupRestoresOffer && selectionAdmitted
				? UnitTestResult.Pass(
					"Persisted host startup restores its active offer before committed selection admission")
				: UnitTestResult.Fail(
					$"Persisted host offer restore drifted: startup={startupRestoresOffer}, admission={selectionAdmitted}");
		}
		finally
		{
			ImmigrantOfferState.ResetSessionState();
		}
	}

	[UnitTest(
		name: "Immigration: restored client offer rehydrates screen without regenerating randomness",
		category: "Networking")]
	public static UnitTestResult RestoredOfferRehydratesScreenWithoutRegeneration()
	{
		MethodInfo generate = AccessTools.Method(typeof(ImmigrantOfferState), "Generate");
		MethodInfo rehydrate = AccessTools.Method(
			typeof(ImmigrantOfferState), "TryRehydrateRestoredOffer");
		MethodInfo materialize = AccessTools.Method(
			typeof(ImmigrantOfferState), "TryCreateRestoredContainers");
		MethodInfo generateFresh = AccessTools.Method(
			typeof(ImmigrantOfferState), "TryGenerateInactiveContainers");
		MethodInfo initialize = AccessTools.Method(
			typeof(ImmigrantScreen), "Initialize", new[] { typeof(Telepad) });
		MethodInfo setMinion = AccessTools.Method(
			typeof(CharacterContainer), "SetMinion", new[] { typeof(MinionStartingStats) });
		MethodInfo selection = AccessTools.Method(
			typeof(ImmigrantOfferState), "TryCreateSelection");
		MethodInfo rejectAll = AccessTools.Method(
			typeof(ImmigrantOfferState), "TryCreateRejectAll");
		MethodInfo resolve = AccessTools.Method(
			typeof(ImmigrantOfferState), "TryResolveCurrentTelepad");

		bool generatedPathRehydrates = ReflectionExecutionGraph.Reaches(generate, rehydrate);
		bool avoidsOriginalScreenInitialization = !ReflectionExecutionGraph.Reaches(
			rehydrate, initialize);
		bool avoidsMinionPresentationRandomness = !ReflectionExecutionGraph.Reaches(
			rehydrate, setMinion);
		bool materializesPersistedOffers = ReflectionExecutionGraph.Reaches(rehydrate, materialize);
		bool avoidsFreshRandomGeneration = !ReflectionExecutionGraph.Reaches(
			rehydrate, generateFresh);
		bool selectionAndRejectBindRehydratedTelepad =
			ReflectionExecutionGraph.Reaches(selection, resolve)
			&& ReflectionExecutionGraph.Reaches(rejectAll, resolve);
		return generatedPathRehydrates && avoidsOriginalScreenInitialization
		       && avoidsMinionPresentationRandomness && materializesPersistedOffers
		       && avoidsFreshRandomGeneration
		       && selectionAndRejectBindRehydratedTelepad
			? UnitTestResult.Pass(
				"Restored offers create persisted containers without original screen or minion RNG paths")
			: UnitTestResult.Fail(
				$"Rehydration drifted: generate={generatedPathRehydrates}, screen={avoidsOriginalScreenInitialization}, " +
				$"minion={avoidsMinionPresentationRandomness}, materialize={materializesPersistedOffers}, " +
				$"fresh={avoidsFreshRandomGeneration}, " +
				$"selectionReject={selectionAndRejectBindRehydratedTelepad}");
	}

	[UnitTest(
		name: "Immigration: renamed duplicant outfit survives wire and restored baseline",
		category: "Networking")]
	public static UnitTestResult RenamedDuplicantOutfitSurvivesWireAndRestoredBaseline()
	{
		ImmigrantOptionEntry committed = ValidDuplicant("CommittedName");
		ImmigrantOptionEntry expected = committed;
		expected.Name = "RenamedByPlayer";
		if (!TrySetOutfitOverride(ref expected, "CustomOutfit", out string failure))
			return UnitTestResult.Fail(failure);
		ImmigrantOptionEntry copied;
		using (var stream = new MemoryStream())
		{
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				expected.Serialize(writer);
			stream.Position = 0;
			using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
			copied = ImmigrantOptionEntry.Deserialize(reader);
		}
		var identity = new ImmigrantOfferIdentity(71, 101);
		DeterministicImmigrantOfferState baseline =
			ImmigrantOfferState.CreateSnapshot(identity, new[] { copied });
		try
		{
			if (!ImmigrantOfferState.Restore(baseline))
				return UnitTestResult.Fail("Customized duplicant baseline could not be restored");
			DeterministicImmigrantOfferState restored = ImmigrantOfferState.Capture();
			bool renamedSelectionAdmitted = TryValidateCurrentOfferAdmission(
				71, 101, new[] { committed }, 71, 101, false, copied,
				out failure);
			bool preserved = copied.ContentEquals(expected)
			                 && restored.HasActiveOffer
			                 && restored.Offers.Count == 1
			                 && restored.Offers[0].ContentEquals(expected)
			                 && !committed.ContentEquals(copied)
			                 && renamedSelectionAdmitted;
			return preserved
				? UnitTestResult.Pass(
					"Duplicant name and outfit override survive option wire and restored deterministic baseline")
				: UnitTestResult.Fail(
					"Duplicant name or outfit override drifted across option wire or baseline restore");
		}
		finally
		{
			ImmigrantOfferState.ResetSessionState();
		}
	}

	[UnitTest(
		name: "Immigration: simulation reset clears offer and preinitialized session gates",
		category: "Networking")]
	public static UnitTestResult SimulationResetClearsOfferSessionState()
	{
		// Given
		DeterministicImmigrantOfferState state = ImmigrantOfferState.CreateSnapshot(
			new ImmigrantOfferIdentity(61, 89),
			new[] { ValidCarePackage("ResetOffer") });
		FieldInfo preinitialized = AccessTools.Field(
			typeof(ImmigrantOfferState), "Preinitialized");
		object gate = preinitialized?.GetValue(null);
		MethodInfo add = gate?.GetType().GetMethod("Add");
		if (gate == null || add == null || !ImmigrantOfferState.Restore(state))
			return UnitTestResult.Fail("Could not prepare immigrant session state for reset");
		add.Invoke(gate, new object[] { null });

		// When
		DeterministicSimulation.Reset();

		// Then
		bool resetUsesSessionTeardown = ReflectionExecutionGraph.Reaches(
			AccessTools.Method(typeof(DeterministicSimulation), "Reset"),
			AccessTools.Method(typeof(ImmigrantOfferState), "ResetSessionState"));
		bool doesNotRequireGameplayEnd = !ReflectionExecutionGraph.Reaches(
			AccessTools.Method(typeof(DeterministicSimulation), "Reset"),
			AccessTools.Method(typeof(ImmigrantOfferState), "OnImmigrationEnded"));
		DeterministicImmigrantOfferState output = ImmigrantOfferState.Capture();
		return !output.HasActiveOffer
		       && ImmigrantOfferState.PreinitializedCount == 0
		       && resetUsesSessionTeardown && doesNotRequireGameplayEnd
			? UnitTestResult.Pass(
				"Session reset clears immigrant offer gates without invoking gameplay EndImmigration")
			: UnitTestResult.Fail(
				"Session reset leaked immigrant offer state or required gameplay EndImmigration");
	}

	private static bool TrySetOfferGeneration(
		ImmigrantSelectionPacket packet, int offerGeneration, out string failure)
	{
		FieldInfo field = AccessTools.Field(typeof(ImmigrantSelectionPacket), "OfferGeneration");
		if (field?.FieldType != typeof(int))
		{
			failure = "Immigrant selection packet must carry an integer OfferGeneration";
			return false;
		}
		field.SetValue(packet, offerGeneration);
		failure = string.Empty;
		return true;
	}

	private static bool TrySetOutfitOverride(
		ref ImmigrantOptionEntry option, string outfitId, out string failure)
	{
		FieldInfo field = AccessTools.Field(
			typeof(ImmigrantOptionEntry), "OutfitOverrideId");
		if (field?.FieldType != typeof(string))
		{
			failure = "Immigrant option must carry a string OutfitOverrideId";
			return false;
		}
		object boxed = option;
		field.SetValue(boxed, outfitId);
		option = (ImmigrantOptionEntry)boxed;
		failure = string.Empty;
		return true;
	}

	private static bool TryGetOfferGeneration(
		ImmigrantSelectionPacket packet, out int offerGeneration, out string failure)
	{
		FieldInfo field = AccessTools.Field(typeof(ImmigrantSelectionPacket), "OfferGeneration");
		if (field?.FieldType != typeof(int))
		{
			offerGeneration = 0;
			failure = "Immigrant selection packet must deserialize an integer OfferGeneration";
			return false;
		}
		offerGeneration = (int)field.GetValue(packet);
		failure = string.Empty;
		return true;
	}

	private static bool TrySetOfferCommitment(
		ImmigrantSelectionPacket packet, string offerCommitment, out string failure)
	{
		FieldInfo field = AccessTools.Field(typeof(ImmigrantSelectionPacket), "OfferCommitment");
		if (field?.FieldType != typeof(string))
		{
			failure = "Immigrant selection packet must carry an OfferCommitment";
			return false;
		}
		field.SetValue(packet, offerCommitment);
		failure = string.Empty;
		return true;
	}

	private static bool TryGetOfferCommitment(
		ImmigrantSelectionPacket packet, out string offerCommitment, out string failure)
	{
		FieldInfo field = AccessTools.Field(typeof(ImmigrantSelectionPacket), "OfferCommitment");
		if (field?.FieldType != typeof(string))
		{
			offerCommitment = string.Empty;
			failure = "Immigrant selection packet must deserialize an OfferCommitment";
			return false;
		}
		offerCommitment = (string)field.GetValue(packet);
		failure = string.Empty;
		return true;
	}

	private static bool TryCreateBoundRejectAll(
		int telepadNetId, int offerGeneration, string offerCommitment,
		out ImmigrantSelectionPacket packet,
		out string failure)
	{
		MethodInfo factory = AccessTools.Method(typeof(ImmigrantSelectionPacket), "CreateRejectAll",
			new[] { typeof(int), typeof(int) });
		if (factory?.ReturnType != typeof(ImmigrantSelectionPacket))
		{
			packet = null;
			failure = "Reject-all must be created with its telepad NetId and OfferGeneration";
			return false;
		}
		packet = (ImmigrantSelectionPacket)factory.Invoke(null, new object[] { telepadNetId, offerGeneration });
		return TrySetOfferCommitment(packet, offerCommitment, out failure);
	}

	private static bool TryValidateCurrentOfferAdmission(
		int currentTelepadNetId, int currentOfferGeneration,
		IReadOnlyList<ImmigrantOptionEntry> currentOffers, int printingPodNetId,
		int offerGeneration, bool rejectAll, ImmigrantOptionEntry selectedOption,
		out string failure)
	{
		MethodInfo validator = AccessTools.Method(typeof(ImmigrantSelectionPacket),
			"IsCurrentOfferAdmissionValid", new[]
			{
				typeof(CurrentImmigrantOfferAdmission),
				typeof(ImmigrantSelectionAdmission)
			});
		if (validator?.ReturnType != typeof(bool))
		{
			failure = "Immigrant selection must validate current telepad, offer generation, and exact offered entries before delivery";
			return false;
		}
		try
		{
			failure = string.Empty;
			return (bool)validator.Invoke(null, new object[]
			{
				new CurrentImmigrantOfferAdmission(
					new ImmigrantOfferIdentity(currentTelepadNetId, currentOfferGeneration),
					currentOffers),
				new ImmigrantSelectionAdmission(
					new ImmigrantOfferIdentity(printingPodNetId, offerGeneration),
					rejectAll,
					selectedOption)
			});
		}
		catch (TargetInvocationException exception)
		{
			failure = exception.InnerException?.Message ?? exception.Message;
			return false;
		}
	}

	private static ImmigrantOptionEntry ValidCarePackage(string packageId = "TestCarePackage") => new()
	{
		EntryType = 1,
		CarePackageId = packageId,
		Quantity = 1.5f,
		CarePackageFacadeId = "TestFacade"
	};

	private static ImmigrantOptionEntry ValidDuplicant(string name) => new()
	{
		EntryType = 0,
		Name = name,
		PersonalityId = "TestPersonality",
		TraitIds = new List<string> { "TestTrait" },
		StressTraitId = "TestStressTrait",
		JoyTraitId = "TestJoyTrait",
		VoiceIdx = 4,
		StickerType = "TestSticker",
		OutfitOverrideId = string.Empty,
		SkillAptitudes = new Dictionary<string, float> { ["TestSkill"] = 1.5f },
		StartingLevels = new Dictionary<string, int> { ["TestAttribute"] = 2 }
	};
}
