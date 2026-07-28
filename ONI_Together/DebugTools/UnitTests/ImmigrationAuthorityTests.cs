using System.IO;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Social;

namespace ONI_Together.DebugTools.UnitTests;

public static class ImmigrationAuthorityTests
{
	[UnitTest(name: "Immigration: selection wire carries deterministic selected option payload", category: "Networking")]
	public static UnitTestResult SelectionWireCarriesAuthoritativePayload()
	{
		ImmigrantOptionEntry option = ValidCarePackage();
		var packet = new ImmigrantSelectionPacket
		{
			PrintingPodNetId = 3,
			RejectAll = false,
			SelectedOption = option
		};

		using var stream = new MemoryStream();
		using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
			packet.Serialize(writer);
		stream.Position = 0;
		var copy = new ImmigrantSelectionPacket();
		using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true))
			copy.Deserialize(reader);

		return copy.PrintingPodNetId == 3 && !copy.RejectAll
			&& copy.SelectedOption.ContentEquals(option)
			? UnitTestResult.Pass("Selection request roundtrips world and full authoritative option payload")
			: UnitTestResult.Fail("Selection payload did not roundtrip");
	}

	[UnitTest(name: "Immigration: reject-all wire omits option payload", category: "Networking")]
	public static UnitTestResult RejectAllWireOmitsOptionPayload()
	{
		var packet = ImmigrantSelectionPacket.CreateRejectAll();
		using var stream = new MemoryStream();
		using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
			packet.Serialize(writer);
		stream.Position = 0;
		var copy = new ImmigrantSelectionPacket();
		using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true))
			copy.Deserialize(reader);

		return copy.PrintingPodNetId == 0 && copy.RejectAll && !copy.SelectedOption.IsValid
			? UnitTestResult.Pass("Reject-all serializes its sentinel world and no selected option")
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
			bool ordinaryAccepted = ImmigrantSelectionPacket.IsSelectionRequestValid(
				timeline, protocolVerified: true, printingPodNetId: 1, rejectAll: false, selectedOption: option);
			bool rejectAllAccepted = ImmigrantSelectionPacket.IsSelectionRequestValid(
				timeline, true, printingPodNetId: 0, rejectAll: true,
				selectedOption: ImmigrantOptionEntry.INVALID);
			bool directRejected = !ImmigrantSelectionPacket.IsSelectionRequestValid(
				direct, true, 0, false, option);
			bool unverifiedRejected = !ImmigrantSelectionPacket.IsSelectionRequestValid(
				timeline, false, 0, false, option);
			bool malformedRejected = !ImmigrantSelectionPacket.IsSelectionRequestValid(
				timeline, true, -1, false, option)
				&& !ImmigrantSelectionPacket.IsSelectionRequestValid(
					timeline, true, 0, true, option);

			return ordinaryAccepted && rejectAllAccepted && directRejected && unverifiedRejected && malformedRejected
				? UnitTestResult.Pass("Only verified deterministic selection payloads with valid wire shape are accepted")
				: UnitTestResult.Fail(
					$"Selection admission drifted: ordinary={ordinaryAccepted}, rejectAll={rejectAllAccepted}, " +
					$"directRejected={directRejected}, unverifiedRejected={unverifiedRejected}, malformedRejected={malformedRejected}");
		}
		finally
		{
			simulating.SetValue(null, originalSimulating);
		}
	}

	private static ImmigrantOptionEntry ValidCarePackage() => new()
	{
		EntryType = 1,
		CarePackageId = "TestCarePackage",
		Quantity = 1.5f,
		CarePackageFacadeId = "TestFacade"
	};
}
