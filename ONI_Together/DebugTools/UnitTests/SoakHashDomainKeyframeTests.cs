#if DEBUG
using System;
using System.Linq;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class SoakHashDomainKeyframeTests
	{
		[UnitTest(name: "Soak deterministic hash separates grid and lifecycle state", category: "Networking")]
		public static UnitTestResult DeterministicHashSeparatesGridAndLifecycleState()
		{
			SoakStateHashes baseline = Hash(
				new SoakCellState { Cell = 2, ElementIdx = 1, Mass = 5, Temperature = 290 },
				new SoakEntityState { NetId = 3, PrefabHash = 4, Active = true, Revision = 5 });
			SoakStateHashes changedGrid = Hash(
				new SoakCellState { Cell = 2, ElementIdx = 1, Mass = 6, Temperature = 290 },
				new SoakEntityState { NetId = 3, PrefabHash = 4, Active = true, Revision = 5 });
			SoakStateHashes changedLifecycle = Hash(
				new SoakCellState { Cell = 2, ElementIdx = 1, Mass = 5, Temperature = 290 },
				new SoakEntityState { NetId = 3, PrefabHash = 4, Active = true, Revision = 6 });
			return !baseline.Grid.SequenceEqual(changedGrid.Grid)
			       && baseline.EntityLifecycle.SequenceEqual(changedGrid.EntityLifecycle)
			       && baseline.Grid.SequenceEqual(changedLifecycle.Grid)
			       && !baseline.EntityLifecycle.SequenceEqual(changedLifecycle.EntityLifecycle)
				? UnitTestResult.Pass("Grid and lifecycle mutations are independently visible to deterministic hashing")
				: UnitTestResult.Fail("A deterministic hash domain omitted or leaked a state mutation");
		}

		[UnitTest(name: "Soak deterministic world membership hash includes authoritative position", category: "Networking")]
		public static UnitTestResult WorldMembershipHashIncludesAuthoritativePosition()
		{
			SoakStateHashes baseline = SoakStateHash.Compute(
				Array.Empty<SoakCellState>(),
				Array.Empty<SoakEntityState>(),
				new[] { new SoakWorldMembershipState { NetId = 7, WorldId = 1, Cell = 22, PositionX = 100 } },
				Array.Empty<SoakStorageMembershipState>(),
				Array.Empty<SoakClusterRocketState>());
			SoakStateHashes moved = SoakStateHash.Compute(
				Array.Empty<SoakCellState>(),
				Array.Empty<SoakEntityState>(),
				new[] { new SoakWorldMembershipState { NetId = 7, WorldId = 1, Cell = 22, PositionX = 101 } },
				Array.Empty<SoakStorageMembershipState>(),
				Array.Empty<SoakClusterRocketState>());
			return !baseline.WorldMembership.SequenceEqual(moved.WorldMembership)
				? UnitTestResult.Pass("Authoritative world position contributes to the deterministic membership hash")
				: UnitTestResult.Fail("Authoritative world position was omitted from deterministic hashing");
		}

		[UnitTest(name: "Soak deterministic barrier admits one contiguous segment", category: "Networking")]
		public static UnitTestResult DeterministicBarrierAdmitsOneContiguousSegment()
		{
			return SoakTickBarrier.IsNextSegment((0, 0), 4, 1)
			       && SoakTickBarrier.IsNextSegment((4, 1), 4, 2)
			       && !SoakTickBarrier.IsNextSegment((4, 1), 4, 3)
			       && !SoakTickBarrier.IsNextSegment((4, 1), 3, 2)
				? UnitTestResult.Pass("The deterministic barrier rejects skipped and stale segment markers")
				: UnitTestResult.Fail("A skipped or stale deterministic segment crossed the barrier");
		}

		private static SoakStateHashes Hash(SoakCellState cell, SoakEntityState entity)
		{
			return SoakStateHash.Compute(new[] { cell }, new[] { entity });
		}
	}
}
#endif
