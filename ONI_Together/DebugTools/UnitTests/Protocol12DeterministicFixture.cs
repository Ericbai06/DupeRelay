using System.Linq;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Social;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class Protocol12DeterministicFixture
	{
		internal static DeterministicBaseline CreateBaseline(
			long tick = 0,
			double elapsedSimulationTime = 0d,
			ulong commandSequence = 0,
			DeterministicImmigrantOfferState immigrantOffer = default)
		{
			return new DeterministicBaseline(
				new DeterministicBaseline.ClockState(
					tick, elapsedSimulationTime, commandSequence),
				new DeterministicBaseline.RandomStates(
					new DeterministicRandomState(1, 2, 3, 4),
					new DeterministicKRandomState(
						4, 9, Enumerable.Range(0, 56).ToArray()),
					DeterministicImmigrantDecks.Capture()),
				new DeterministicBaseline.WorldState(
					new DeterministicBaseline.AllocatorState(1, 1, null),
					new DeterministicBaseline.PendingState(
						null,
						new DeterministicGamePhase(0f, 0, false),
						immigrantOffer),
					new DeterministicBaseline.WorldDamageState(null, null)));
		}
	}
}
