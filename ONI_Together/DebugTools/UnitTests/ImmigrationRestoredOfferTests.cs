using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Social;

namespace ONI_Together.DebugTools.UnitTests;

public static class ImmigrationRestoredOfferTests
{
	[UnitTest(
		name: "Immigration: baseline restore preserves active offer selection admission",
		category: "Networking")]
	public static UnitTestResult RestoredOfferAdmitsOnlyItsCommittedSelection()
	{
		var identity = new ImmigrantOfferIdentity(59, 83);
		ImmigrantOptionEntry offered = ImmigrationTestFixtures.ValidCarePackage("RestoredOffer");
		DeterministicImmigrantOfferState state =
			ImmigrantOfferState.CreateSnapshot(identity, new[] { offered });
		ImmigrantSelectionPacket admitted = Selection(identity, state.Commitment, offered);
		ImmigrantSelectionPacket rejected = Selection(identity, state.Commitment,
			ImmigrationTestFixtures.ValidCarePackage("NotInRestoredOffer"));
		try
		{
			if (!ImmigrantOfferState.Restore(state))
				return UnitTestResult.Fail("Could not restore an active immigrant offer snapshot");
			bool valid = ImmigrantOfferState.IsCurrentAdmissionValid(admitted);
			bool invalid = !ImmigrantOfferState.IsCurrentAdmissionValid(rejected);
			bool retained = !ImmigrantOfferState.TryConsume(admitted, out _)
				&& ImmigrantOfferState.Capture().Commitment == state.Commitment;
			return valid && invalid && retained
				? UnitTestResult.Pass("Restored offer admits only committed selections and waits for its telepad")
				: UnitTestResult.Fail("Restored offer admitted an unoffered option or consumed without its telepad");
		}
		finally { ImmigrantOfferState.ResetSessionState(); }
	}

	[UnitTest(
		name: "Immigration: persisted host startup restores active offer before selection admission",
		category: "Networking")]
	public static UnitTestResult PersistedHostStartupRestoresOfferAdmission()
	{
		var identity = new ImmigrantOfferIdentity(67, 97);
		ImmigrantOptionEntry offered = ImmigrationTestFixtures.ValidCarePackage("PersistedHostOffer");
		DeterministicImmigrantOfferState state =
			ImmigrantOfferState.CreateSnapshot(identity, new[] { offered });
		MethodInfo startHost = AccessTools.Method(typeof(DeterministicSimulation),
			"StartHost", new[] { typeof(DeterministicBaseline) });
		MethodInfo restore = AccessTools.Method(typeof(ImmigrantOfferState), "Restore");
		try
		{
			bool startupRestores = ReflectionExecutionGraph.Reaches(startHost, restore);
			bool admitted = ImmigrantOfferState.Restore(state)
				&& ImmigrantOfferState.IsCurrentAdmissionValid(
					Selection(identity, state.Commitment, offered));
			return startupRestores && admitted
				? UnitTestResult.Pass("Persisted host restores its active offer before selection admission")
				: UnitTestResult.Fail($"Persisted host offer restore drifted: startup={startupRestores}, admission={admitted}");
		}
		finally { ImmigrantOfferState.ResetSessionState(); }
	}

	[UnitTest(
		name: "Immigration: restored client offer rehydrates screen without regenerating randomness",
		category: "Networking")]
	public static UnitTestResult RestoredOfferRehydratesScreenWithoutRegeneration()
	{
		MethodInfo generate = AccessTools.Method(typeof(ImmigrantOfferState), "Generate");
		MethodInfo rehydrate = AccessTools.Method(typeof(ImmigrantOfferState), "TryRehydrateRestoredOffer");
		MethodInfo materialize = AccessTools.Method(typeof(ImmigrantOfferState), "TryCreateRestoredContainers");
		MethodInfo fresh = AccessTools.Method(typeof(ImmigrantOfferState), "TryGenerateInactiveContainers");
		MethodInfo initialize = AccessTools.Method(typeof(ImmigrantScreen), "Initialize", new[] { typeof(Telepad) });
		MethodInfo setMinion = AccessTools.Method(typeof(CharacterContainer), "SetMinion", new[] { typeof(MinionStartingStats) });
		bool restores = ReflectionExecutionGraph.Reaches(generate, rehydrate);
		bool direct = ReflectionExecutionGraph.Reaches(rehydrate, materialize);
		bool noFresh = !ReflectionExecutionGraph.Reaches(rehydrate, fresh);
		bool noOriginal = !ReflectionExecutionGraph.Reaches(rehydrate, initialize)
			&& !ReflectionExecutionGraph.Reaches(rehydrate, setMinion);
		return restores && direct && noFresh && noOriginal
			? UnitTestResult.Pass("Restored offers create persisted containers without original RNG paths")
			: UnitTestResult.Fail($"Rehydration drifted: restores={restores}, direct={direct}, fresh={noFresh}, original={noOriginal}");
	}

	[UnitTest(
		name: "Immigration: renamed duplicant survives wire and restored baseline",
		category: "Networking")]
	public static UnitTestResult RenamedDuplicantOutfitSurvivesWireAndRestoredBaseline()
	{
		ImmigrantOptionEntry committed = ImmigrationTestFixtures.ValidDuplicant("CommittedName");
		ImmigrantOptionEntry expected = committed;
		expected.Name = "RenamedByPlayer";
		ImmigrantOptionEntry copied = RoundTrip(expected);
		var identity = new ImmigrantOfferIdentity(71, 101);
		DeterministicImmigrantOfferState baseline =
			ImmigrantOfferState.CreateSnapshot(identity, new[] { copied });
		try
		{
			if (!ImmigrantOfferState.Restore(baseline))
				return UnitTestResult.Fail("Customized duplicant baseline could not be restored");
			DeterministicImmigrantOfferState restored = ImmigrantOfferState.Capture();
			bool admitted = ImmigrantOfferState.IsCurrentAdmissionValid(
				Selection(identity, baseline.Commitment, copied));
			bool preserved = copied.ContentEquals(expected) && restored.HasActiveOffer
				&& restored.Offers.Count == 1 && restored.Offers[0].ContentEquals(expected)
				&& !committed.ContentEquals(copied) && admitted;
			return preserved
				? UnitTestResult.Pass("Duplicant name survives wire and restored baseline")
				: UnitTestResult.Fail("Duplicant name drifted across wire or baseline restore");
		}
		finally { ImmigrantOfferState.ResetSessionState(); }
	}

	[UnitTest(
		name: "Immigration: simulation reset clears offer and preinitialized session gates",
		category: "Networking")]
	public static UnitTestResult SimulationResetClearsOfferSessionState()
	{
		DeterministicImmigrantOfferState state = ImmigrantOfferState.CreateSnapshot(
			new ImmigrantOfferIdentity(61, 89),
			new[] { ImmigrationTestFixtures.ValidCarePackage("ResetOffer") });
		FieldInfo preinitialized = AccessTools.Field(typeof(ImmigrantOfferState), "Preinitialized");
		object gate = preinitialized?.GetValue(null);
		MethodInfo add = gate?.GetType().GetMethod("Add");
		if (gate == null || add == null || !ImmigrantOfferState.Restore(state))
			return UnitTestResult.Fail("Could not prepare immigrant session state for reset");
		add.Invoke(gate, new object[] { null });
		DeterministicSimulation.Reset();
		bool teardown = ReflectionExecutionGraph.Reaches(
			AccessTools.Method(typeof(DeterministicSimulation), "Reset"),
			AccessTools.Method(typeof(ImmigrantOfferState), "ResetSessionState"));
		bool noGameplayEnd = !ReflectionExecutionGraph.Reaches(
			AccessTools.Method(typeof(DeterministicSimulation), "Reset"),
			AccessTools.Method(typeof(ImmigrantOfferState), "OnImmigrationEnded"));
		DeterministicImmigrantOfferState output = ImmigrantOfferState.Capture();
		return !output.HasActiveOffer && ImmigrantOfferState.PreinitializedCount == 0
			&& teardown && noGameplayEnd
			? UnitTestResult.Pass("Session reset clears immigrant offer gates without gameplay EndImmigration")
			: UnitTestResult.Fail("Session reset leaked immigrant offer state or required gameplay EndImmigration");
	}

	private static ImmigrantSelectionPacket Selection(
		ImmigrantOfferIdentity identity, string commitment, ImmigrantOptionEntry option) => new()
	{
		PrintingPodNetId = identity.PrintingPodNetId,
		OfferGeneration = identity.Generation,
		OfferCommitment = commitment,
		SelectedOption = option
	};

	private static ImmigrantOptionEntry RoundTrip(ImmigrantOptionEntry option)
	{
		using var stream = new MemoryStream();
		using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
			option.Serialize(writer);
		stream.Position = 0;
		using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
		return ImmigrantOptionEntry.Deserialize(reader);
	}

}
