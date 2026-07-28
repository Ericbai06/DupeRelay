using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ONI_Together.Networking.Determinism
{
	internal readonly struct PodTraitConfigurationState
	{
		internal int First { get; }
		internal int Second { get; }

		internal PodTraitConfigurationState(int first, int second)
		{
			First = first;
			Second = second;
		}
	}

	internal readonly struct DeterministicImmigrantDeckState
	{
		internal const int MaxRarityEntries = 64;
		internal const int MaxPodTraitConfigurations = 64;
		internal IReadOnlyList<int> RarityDeck { get; }
		internal IReadOnlyList<PodTraitConfigurationState>
			PodTraitConfigurations { get; }

		internal DeterministicImmigrantDeckState(
			IReadOnlyList<int> rarityDeck,
			IReadOnlyList<PodTraitConfigurationState> podTraitConfigurations)
		{
			RarityDeck = rarityDeck?.ToArray() ?? Array.Empty<int>();
			PodTraitConfigurations = podTraitConfigurations?.ToArray()
			                         ?? Array.Empty<PodTraitConfigurationState>();
		}

		internal bool IsValid => DeterministicImmigrantDecks.IsValid(this);
	}

	internal static class DeterministicImmigrantDecks
	{
		internal static DeterministicImmigrantDeckState Capture()
		{
			List<int> rarity = TUNING.DUPLICANTSTATS.rarityDeckActive;
			List<Tuple<int, int>> configurations =
				TUNING.DUPLICANTSTATS.podTraitConfigurationsActive;
			return new DeterministicImmigrantDeckState(
				rarity?.ToArray(),
				configurations?.Select(item =>
					new PodTraitConfigurationState(item.first, item.second)).ToArray());
		}

		internal static void Restore(DeterministicImmigrantDeckState state)
		{
			if (!state.IsValid)
				throw new InvalidOperationException(
					"Invalid deterministic immigrant deck state");
			TUNING.DUPLICANTSTATS.rarityDeckActive =
				new List<int>(state.RarityDeck);
			TUNING.DUPLICANTSTATS.podTraitConfigurationsActive =
				state.PodTraitConfigurations.Select(item =>
					new Tuple<int, int>(item.First, item.Second)).ToList();
		}

		internal static bool IsValid(DeterministicImmigrantDeckState state)
		{
			if (state.RarityDeck == null
			    || state.PodTraitConfigurations == null
			    || state.RarityDeck.Count
			    > DeterministicImmigrantDeckState.MaxRarityEntries
			    || state.PodTraitConfigurations.Count
			    > DeterministicImmigrantDeckState.MaxPodTraitConfigurations)
				return false;
			return IsMultisetSubset(
				       state.RarityDeck,
				       TUNING.DUPLICANTSTATS.RARITY_DECK)
			       && IsConfigurationSubset(
				       state.PodTraitConfigurations,
				       TUNING.DUPLICANTSTATS.POD_TRAIT_CONFIGURATIONS_DECK);
		}

		internal static void WriteHash(BinaryWriter writer)
		{
			DeterministicImmigrantDeckState state = Capture();
			if (!state.IsValid)
				throw new InvalidOperationException(
					"Invalid immigrant deck state during state hashing");
			writer.Write(state.RarityDeck.Count);
			foreach (int rarity in state.RarityDeck)
				writer.Write(rarity);
			writer.Write(state.PodTraitConfigurations.Count);
			foreach (PodTraitConfigurationState item in state.PodTraitConfigurations)
			{
				writer.Write(item.First);
				writer.Write(item.Second);
			}
		}

		private static bool IsMultisetSubset(
			IReadOnlyList<int> active,
			IReadOnlyList<int> source)
			=> IsSubset(
				active,
				source,
				static value => value);

		private static bool IsConfigurationSubset(
			IReadOnlyList<PodTraitConfigurationState> active,
			IReadOnlyList<Tuple<int, int>> source)
			=> IsSubset(
				active.Select(item => (item.First, item.Second)).ToArray(),
				source.Select(item => (item.first, item.second)).ToArray(),
				static value => value);

		private static bool IsSubset<TValue, TKey>(
			IReadOnlyList<TValue> active,
			IReadOnlyList<TValue> source,
			Func<TValue, TKey> keySelector)
		{
			if (active == null || source == null || active.Count > source.Count)
				return false;
			Dictionary<TKey, int> remaining = source
				.GroupBy(keySelector)
				.ToDictionary(group => group.Key, group => group.Count());
			foreach (TValue value in active)
			{
				TKey key = keySelector(value);
				if (!remaining.TryGetValue(key, out int count) || count == 0)
					return false;
				remaining[key] = count - 1;
			}
			return true;
		}
	}
}
