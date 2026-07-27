#if DEBUG
using System;
using System.Linq;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class SoakGridReconcileTests
	{
		[UnitTest(name: "Soak grid hash is canonical across cell enumeration order", category: "Networking")]
		public static UnitTestResult GridHashIsCanonicalAcrossEnumerationOrder()
		{
			SoakStateHashes ordered = Hash(
				new SoakCellState { Cell = 3, ElementIdx = 2, Mass = 11, Temperature = 280 },
				new SoakCellState { Cell = 1, ElementIdx = 4, Mass = 13, Temperature = 290 });
			SoakStateHashes reversed = Hash(
				new SoakCellState { Cell = 1, ElementIdx = 4, Mass = 13, Temperature = 290 },
				new SoakCellState { Cell = 3, ElementIdx = 2, Mass = 11, Temperature = 280 });
			return ordered.Grid.SequenceEqual(reversed.Grid)
				? UnitTestResult.Pass("Cell enumeration order does not change the deterministic grid hash")
				: UnitTestResult.Fail("Equivalent grids produced different deterministic hashes");
		}

		[UnitTest(name: "Soak grid hash detects exact cell-state mutation", category: "Networking")]
		public static UnitTestResult GridHashDetectsExactCellMutation()
		{
			SoakStateHashes baseline = Hash(
				new SoakCellState { Cell = 7, ElementIdx = 1, Mass = 20, Temperature = 300, DiseaseCount = 2 });
			SoakStateHashes changed = Hash(
				new SoakCellState { Cell = 7, ElementIdx = 1, Mass = 21, Temperature = 300, DiseaseCount = 2 });
			return !baseline.Grid.SequenceEqual(changed.Grid)
				? UnitTestResult.Pass("A changed authoritative cell state changes the deterministic grid hash")
				: UnitTestResult.Fail("A changed authoritative cell state was omitted from the grid hash");
		}

		[UnitTest(name: "Soak tick barrier rejects stale and skipped deterministic segments", category: "Networking")]
		public static UnitTestResult TickBarrierRejectsStaleAndSkippedSegments()
		{
			return SoakTickBarrier.IsNextSegment((0, 0), 12, 1)
			       && SoakTickBarrier.IsNextSegment((12, 1), 12, 2)
			       && !SoakTickBarrier.IsNextSegment((12, 1), 12, 1)
			       && !SoakTickBarrier.IsNextSegment((12, 1), 11, 2)
			       && !SoakTickBarrier.IsNextSegment((0, 0), 12, 2)
				? UnitTestResult.Pass("Deterministic segment barriers admit only the next marker")
				: UnitTestResult.Fail("A stale or skipped deterministic segment crossed the barrier");
		}

		private static SoakStateHashes Hash(params SoakCellState[] cells)
		{
			return SoakStateHash.Compute(cells, Array.Empty<SoakEntityState>());
		}
	}
}
#endif
