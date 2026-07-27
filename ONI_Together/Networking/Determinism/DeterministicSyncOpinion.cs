using System;

namespace ONI_Together.Networking.Determinism
{
	internal readonly struct DeterministicSyncOpinion
	{
		internal long Tick { get; }
		internal ulong CommandSequence { get; }
		internal ulong RandomStateHash { get; }
		internal float DeltaTime { get; }
		internal ProductionStateHashes StateHashes { get; }

		internal DeterministicSyncOpinion(
			long tick,
			ulong commandSequence,
			ulong randomStateHash,
			float deltaTime,
			ProductionStateHashes stateHashes = null)
		{
			Tick = tick;
			CommandSequence = commandSequence;
			RandomStateHash = randomStateHash;
			DeltaTime = deltaTime;
			StateHashes = stateHashes;
		}

		internal bool Matches(DeterministicSyncOpinion other)
			=> Tick == other.Tick
			   && CommandSequence == other.CommandSequence
			   && RandomStateHash == other.RandomStateHash
			   && BitConverter.ToInt32(BitConverter.GetBytes(DeltaTime), 0)
			   == BitConverter.ToInt32(BitConverter.GetBytes(other.DeltaTime), 0)
			   && (StateHashes == null && other.StateHashes == null
			       || StateHashes != null && other.StateHashes != null
			       && StateHashes.DifferentDomains(other.StateHashes)
			       == ProductionDesyncDomain.None);
	}
}
