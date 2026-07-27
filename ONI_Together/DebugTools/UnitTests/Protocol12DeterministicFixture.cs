using System.Linq;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class Protocol12DeterministicFixture
	{
		internal static DeterministicBaseline CreateBaseline(
			long tick = 0,
			double elapsedSimulationTime = 0d,
			ulong commandSequence = 0)
		{
			return new DeterministicBaseline(
				tick,
				elapsedSimulationTime,
				commandSequence,
				new DeterministicRandomState(1, 2, 3, 4),
				new DeterministicKRandomState(4, 9, Enumerable.Range(0, 56).ToArray()),
				1,
				1);
		}
	}
}
