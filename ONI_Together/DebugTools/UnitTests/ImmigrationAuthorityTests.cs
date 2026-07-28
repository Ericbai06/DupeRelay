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
		ImmigrantOptionEntry option = ImmigrationTestFixtures.ValidCarePackage();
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
			ImmigrantOptionEntry option = ImmigrationTestFixtures.ValidCarePackage();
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
		ImmigrantOptionEntry offeredDuplicant = ImmigrationTestFixtures.ValidDuplicant("CurrentOfferDuplicant");
		ImmigrantOptionEntry offeredCarePackage = ImmigrationTestFixtures.ValidCarePackage("CurrentOfferCarePackage");
		IReadOnlyList<ImmigrantOptionEntry> currentOffers =
			new[] { offeredDuplicant, offeredCarePackage };
		var currentAdmission = new CurrentImmigrantOfferAdmission(
			new ImmigrantOfferIdentity(currentTelepadNetId, currentOfferGeneration),
			currentOffers);
		ImmigrantOptionEntry globallyConfiguredDuplicant =
			ImmigrationTestFixtures.ValidDuplicant("GloballyConfiguredButNotOfferedDuplicant");
		globallyConfiguredDuplicant.PersonalityId =
			"GloballyConfiguredButNotOfferedPersonality";
		ImmigrantOptionEntry globallyConfiguredCarePackage =
			ImmigrationTestFixtures.ValidCarePackage("GloballyConfiguredButNotOfferedCarePackage");

		bool acceptsCurrentDuplicant = TryValidateCurrentOfferAdmission(
			currentAdmission, new ImmigrantSelectionAdmission(
				new ImmigrantOfferIdentity(currentTelepadNetId, currentOfferGeneration),
				false, offeredDuplicant), out string failure);
		bool acceptsCurrentCarePackage = TryValidateCurrentOfferAdmission(
			currentAdmission, new ImmigrantSelectionAdmission(
				new ImmigrantOfferIdentity(currentTelepadNetId, currentOfferGeneration),
				false, offeredCarePackage), out failure);
		bool rejectsGloballyConfiguredDuplicant = !TryValidateCurrentOfferAdmission(
			currentAdmission, new ImmigrantSelectionAdmission(
				new ImmigrantOfferIdentity(currentTelepadNetId, currentOfferGeneration),
				false, globallyConfiguredDuplicant), out failure);
		bool rejectsGloballyConfiguredCarePackage = !TryValidateCurrentOfferAdmission(
			currentAdmission, new ImmigrantSelectionAdmission(
				new ImmigrantOfferIdentity(currentTelepadNetId, currentOfferGeneration),
				false, globallyConfiguredCarePackage), out failure);
		bool rejectsOtherTelepad = !TryValidateCurrentOfferAdmission(
			currentAdmission, new ImmigrantSelectionAdmission(
				new ImmigrantOfferIdentity(otherTelepadNetId, currentOfferGeneration),
				false, offeredCarePackage), out failure);
		bool rejectsStaleGeneration = !TryValidateCurrentOfferAdmission(
			currentAdmission, new ImmigrantSelectionAdmission(
				new ImmigrantOfferIdentity(currentTelepadNetId, currentOfferGeneration - 1),
				false, offeredCarePackage), out failure);
		bool rejectsUnboundRejectAll = !TryValidateCurrentOfferAdmission(
			currentAdmission, new ImmigrantSelectionAdmission(
				new ImmigrantOfferIdentity(0, currentOfferGeneration),
				true, ImmigrantOptionEntry.INVALID), out failure);
		bool rejectsStaleRejectAll = !TryValidateCurrentOfferAdmission(
			currentAdmission, new ImmigrantSelectionAdmission(
				new ImmigrantOfferIdentity(currentTelepadNetId, currentOfferGeneration - 1),
				true, ImmigrantOptionEntry.INVALID), out failure);
		bool acceptsBoundRejectAll = TryValidateCurrentOfferAdmission(
			currentAdmission, new ImmigrantSelectionAdmission(
				new ImmigrantOfferIdentity(currentTelepadNetId, currentOfferGeneration),
				true, ImmigrantOptionEntry.INVALID), out failure);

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
		CurrentImmigrantOfferAdmission current,
		ImmigrantSelectionAdmission selection,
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
				current,
				selection
			});
		}
		catch (TargetInvocationException exception)
		{
			failure = exception.InnerException?.Message ?? exception.Message;
			return false;
		}
	}

}
