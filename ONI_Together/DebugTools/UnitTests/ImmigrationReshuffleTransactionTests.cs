using System.Collections.Generic;
using ONI_Together.Networking.Packets.Social;

namespace ONI_Together.DebugTools.UnitTests;

public static class ImmigrationReshuffleTransactionTests
{
	[UnitTest(
		name: "Immigration: single reshuffle transaction replaces exactly one slot",
		category: "Networking")]
	public static UnitTestResult SingleReplacementChangesOnlyItsSlot()
	{
		var identity = new ImmigrantOfferIdentity(301, 27);
		var current = new List<ImmigrantOptionEntry>
		{
			ImmigrationTestFixtures.ValidDuplicant("single-before-0"),
			ImmigrationTestFixtures.ValidCarePackage("single-before-1"),
			ImmigrationTestFixtures.ValidDuplicant("single-before-2"),
		};
		ImmigrantOptionEntry replacement =
			ImmigrationTestFixtures.ValidDuplicant("single-after-2");
		DeterministicImmigrantOfferState before =
			ImmigrantOfferState.CreateSnapshot(identity, current);
		var input = new ImmigrantOfferTransactionInput(identity, current,
			new[] { new ImmigrantOfferReplacement(2, replacement) });
		bool applied = ImmigrantOfferState.TryApplyReshuffleTransaction(
			input, out ImmigrantOfferTransactionResult result);
		bool unchanged = current[0].ContentEquals(before.Offers[0])
			&& current[1].ContentEquals(before.Offers[1])
			&& current[2].ContentEquals(before.Offers[2]);
		bool exact = applied && result.Offers.Count == 3
			&& result.Offers[0].ContentEquals(before.Offers[0])
			&& result.Offers[1].ContentEquals(before.Offers[1])
			&& result.Offers[2].ContentEquals(replacement)
			&& result.Commitment != before.Commitment;
		return exact && unchanged
			? UnitTestResult.Pass("Single reshuffle clones current offers and replaces only its committed slot")
			: UnitTestResult.Fail("Single reshuffle changed an unrelated slot, input state, or commitment");
	}

	[UnitTest(
		name: "Immigration: reshuffle-all transaction applies ascending slots into one capture",
		category: "Determinism")]
	public static UnitTestResult BatchReplacementAppliesAscendingSlotsAndCaptures()
	{
		var identity = new ImmigrantOfferIdentity(302, 28);
		var current = new List<ImmigrantOptionEntry>
		{
			ImmigrationTestFixtures.ValidDuplicant("batch-before-0"),
			ImmigrationTestFixtures.ValidCarePackage("batch-before-1"),
			ImmigrationTestFixtures.ValidDuplicant("batch-before-2"),
		};
		ImmigrantOptionEntry first = ImmigrationTestFixtures.ValidDuplicant("batch-after-0");
		ImmigrantOptionEntry second = ImmigrationTestFixtures.ValidDuplicant("batch-after-2");
		var input = new ImmigrantOfferTransactionInput(identity, current,
			new[]
			{
				new ImmigrantOfferReplacement(0, first),
				new ImmigrantOfferReplacement(2, second),
			});
		try
		{
			if (!ImmigrantOfferState.TryApplyReshuffleTransaction(input, out var result))
				return UnitTestResult.Fail("Ascending reshuffle-all transaction was rejected");
			var baseline = new DeterministicImmigrantOfferState(
				identity, result.Commitment, result.Offers);
			if (!baseline.IsValid || !ImmigrantOfferState.Restore(baseline))
				return UnitTestResult.Fail("Reshuffle-all result could not become a committed baseline");
			DeterministicImmigrantOfferState captured = ImmigrantOfferState.Capture();
			bool exact = result.Offers[0].ContentEquals(first)
				&& result.Offers[1].ContentEquals(current[1])
				&& result.Offers[2].ContentEquals(second)
				&& captured.Commitment == result.Commitment
				&& captured.Offers[0].ContentEquals(first)
				&& captured.Offers[2].ContentEquals(second);
			return exact
				? UnitTestResult.Pass("Reshuffle-all applies stable ascending slots before one baseline capture")
				: UnitTestResult.Fail("Reshuffle-all slot order or captured commitment drifted");
		}
		finally { ImmigrantOfferState.ResetSessionState(); }
	}

	[UnitTest(
		name: "Immigration: invalid later reshuffle target leaves current offer unchanged",
		category: "Determinism")]
	public static UnitTestResult InvalidLaterReplacementCausesZeroStateChange()
	{
		var identity = new ImmigrantOfferIdentity(303, 29);
		var current = new List<ImmigrantOptionEntry>
		{
			ImmigrationTestFixtures.ValidDuplicant("invalid-before-0"),
			ImmigrationTestFixtures.ValidCarePackage("invalid-before-1"),
		};
		DeterministicImmigrantOfferState before =
			ImmigrantOfferState.CreateSnapshot(identity, current);
		var input = new ImmigrantOfferTransactionInput(identity, current,
			new[]
			{
				new ImmigrantOfferReplacement(0,
					ImmigrationTestFixtures.ValidDuplicant("would-apply-first")),
				new ImmigrantOfferReplacement(7,
					ImmigrationTestFixtures.ValidCarePackage("invalid-later")),
			});
		bool applied = ImmigrantOfferState.TryApplyReshuffleTransaction(
			input, out ImmigrantOfferTransactionResult result);
		DeterministicImmigrantOfferState after =
			ImmigrantOfferState.CreateSnapshot(identity, current);
		bool unchanged = current[0].ContentEquals(before.Offers[0])
			&& current[1].ContentEquals(before.Offers[1])
			&& after.Commitment == before.Commitment;
		return !applied && result.Offers == null && result.Commitment == null && unchanged
			? UnitTestResult.Pass("A later invalid target rejects before any reshuffle offer mutation")
			: UnitTestResult.Fail("A later invalid reshuffle target mutated current offer state");
	}
}
