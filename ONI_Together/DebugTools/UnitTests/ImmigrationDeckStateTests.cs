using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.DebugTools.UnitTests;

public static class ImmigrationDeckStateTests
{
	[UnitTest(
		name: "Immigration: baseline deck restore preserves exact active-deck order",
		category: "Determinism",
		headlessUnsupportedReason:
			"Requires populated duplicant rarity and pod-trait decks")]
	public static UnitTestResult RestorePreservesDeckOrder()
	{
		DeterministicImmigrantDeckState original = DeterministicImmigrantDecks.Capture();
		if (original.RarityDeck.Count < 2 || original.PodTraitConfigurations.Count < 2)
			return UnitTestResult.Skip("Requires populated duplicant rarity and pod-trait decks");
		DeterministicImmigrantDeckState reordered = Reverse(original);
		try
		{
			byte[] originalHash = Hash();
			DeterministicImmigrantDecks.Restore(reordered);
			DeterministicImmigrantDeckState restored = DeterministicImmigrantDecks.Capture();
			byte[] reorderedHash = Hash();
			return Same(restored, reordered) && !originalHash.SequenceEqual(reorderedHash)
				? UnitTestResult.Pass("Deck restore and state hash retain active rarity/configuration order")
				: UnitTestResult.Fail("Deck restore or state hash lost active-deck order");
		}
		finally { DeterministicImmigrantDecks.Restore(original); }
	}

	[UnitTest(
		name: "Immigration: deck state rejects over-bound active rarity and pod-trait payloads",
		category: "Determinism",
		headlessUnsupportedReason:
			"Requires populated duplicant rarity and pod-trait decks")]
	public static UnitTestResult OversizedDecksAreRejected()
	{
		DeterministicImmigrantDeckState original = DeterministicImmigrantDecks.Capture();
		if (original.RarityDeck.Count == 0 || original.PodTraitConfigurations.Count == 0)
			return UnitTestResult.Skip("Requires populated duplicant rarity and pod-trait decks");
		var rarity = Enumerable.Repeat(original.RarityDeck[0],
			DeterministicImmigrantDeckState.MaxRarityEntries + 1).ToArray();
		var configurations = Enumerable.Repeat(original.PodTraitConfigurations[0],
			DeterministicImmigrantDeckState.MaxPodTraitConfigurations + 1).ToArray();
		bool rejectedRarity = !new DeterministicImmigrantDeckState(
			rarity, Array.Empty<PodTraitConfigurationState>()).IsValid;
		bool rejectedConfigurations = !new DeterministicImmigrantDeckState(
			Array.Empty<int>(), configurations).IsValid;
		return rejectedRarity && rejectedConfigurations
			? UnitTestResult.Pass("Deck bounds reject oversized active rarity and pod-trait states")
			: UnitTestResult.Fail("Oversized active immigrant deck crossed the deterministic boundary");
	}

	private static DeterministicImmigrantDeckState Reverse(
		DeterministicImmigrantDeckState state)
		=> new(state.RarityDeck.Reverse().ToArray(),
			state.PodTraitConfigurations.Reverse().ToArray());

	private static bool Same(
		DeterministicImmigrantDeckState left, DeterministicImmigrantDeckState right)
		=> left.RarityDeck.SequenceEqual(right.RarityDeck)
			&& left.PodTraitConfigurations.Select(item => (item.First, item.Second))
				.SequenceEqual(right.PodTraitConfigurations.Select(item =>
					(item.First, item.Second)));

	private static byte[] Hash()
	{
		using var stream = new MemoryStream();
		using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
		DeterministicImmigrantDecks.WriteHash(writer);
		return stream.ToArray();
	}
}
