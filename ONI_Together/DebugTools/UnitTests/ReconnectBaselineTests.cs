using HarmonyLib;
using ONI_Together.Misc.World;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.JoinPoints;
using ONI_Together.Networking.Packets.World;

using LifecycleSeal = ONI_Together.Networking.NetworkIdentityRegistry.LifecycleSeal;
using WorldSealArtifact = ONI_Together.Networking.Packets.World.WorldDataRequestPacket.CanonicalWorldSealArtifact;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class ReconnectBaselineTests
	{
		[UnitTest(
			name: "Reconnect baseline uses canonical world-seal provider without recapture",
			category: "Sync")]
		public static UnitTestResult ReconnectBaselineUsesCanonicalWorldSealProvider()
		{
			var dispatch = AccessTools.Method(
				typeof(WorldDataRequestPacket), "OnDispatched");
			var deferred = AccessTools.Method(
				typeof(WorldDataRequestPacket), "SendDeferredReady");
			var start = AccessTools.Method(
				typeof(WorldDataRequestPacket), "TryStartWorldData");
			var provider = AccessTools.Method(
				typeof(WorldDataRequestPacket), "TryGetCanonicalWorldSeal");
			var capture = AccessTools.Method(
				typeof(DeterministicSimulation), "CaptureBaseline");
			bool exact = dispatch != null && deferred != null && start != null
				&& provider != null
				&& capture != null
				&& ReflectionExecutionGraph.Reaches(dispatch, start)
				&& ReflectionExecutionGraph.Reaches(deferred, start)
				&& ReflectionExecutionGraph.Reaches(start, provider)
				&& !ReflectionExecutionGraph.Reaches(start, capture);
			return exact
				? UnitTestResult.Pass(
					"Reconnect baseline requests use the canonical world-seal provider without direct per-request capture")
				: UnitTestResult.Fail(
					"Reconnect baseline lost its provider route or direct per-request capture exclusion");
		}

		[UnitTest(
			name: "Canonical world-seal artifact is exact, immutable, and fail closed",
			category: "Sync")]
		public static UnitTestResult CanonicalWorldSealArtifactBindsFixedEvidence()
		{
			CanonicalJoinPointPlan plan = Plan();
			DeterministicBaseline baseline = Baseline(plan);
			if (!WorldDataSeal.TryComputeStableBaselineCommitment(
					baseline, out byte[] stable, out string failure))
				return UnitTestResult.Fail(failure);
			byte[] save = Digest(0x11);
			byte[] gridDigest = Digest(0x22);
			byte[] lifecycleDigest = Digest(0x33);
			CanonicalJoinPointIdentity mismatchIdentity;
			if (!CanonicalJoinPointIdentity.TryCreate(
					plan, save, stable, out CanonicalJoinPointIdentity identity)
				|| !CanonicalJoinPointIdentity.TryCreate(
					plan, Digest(0x12), stable, out mismatchIdentity)
				|| !SnapshotGridSeal.TryCreate(
					SnapshotGridSeal.CurrentSchemaVersion, 2, 2, 4, 4,
					gridDigest, out SnapshotGridSeal grid)
				|| !LifecycleSeal.TryCreate(
					LifecycleSeal.CurrentSchemaVersion, 1, 1, 0, 1,
					lifecycleDigest, out LifecycleSeal lifecycle)
				|| !WorldSealArtifact.TryCreatePublished(
					identity, 0, baseline, grid, lifecycle,
					out WorldSealArtifact artifact, out failure))
				return UnitTestResult.Fail(failure);

			bool exact = artifact.IsValidFor(plan.Generation)
				&& !artifact.IsValidFor(plan.Generation + 1)
				&& artifact.MatchesPublishedIdentity(identity)
				&& !artifact.MatchesPublishedIdentity(mismatchIdentity)
				&& artifact.Seal.CopySaveSha256()[0] == save[0];
			save[0] ^= 0xff;
			stable[0] ^= 0xff;
			gridDigest[0] ^= 0xff;
			lifecycleDigest[0] ^= 0xff;
			bool defensive = artifact.MatchesPublishedIdentity(identity)
				&& artifact.Seal.CopySaveSha256()[0] != save[0]
				&& artifact.Seal.Grid.CopyDigest()[0] != gridDigest[0]
				&& artifact.Seal.Lifecycle.CopyDigest()[0]
					!= lifecycleDigest[0];
			bool changedBaselineRejected = RejectsChangedBaseline(
				plan, identity, grid, lifecycle);
			return exact && defensive && changedBaselineRejected
				? UnitTestResult.Pass(
					"Canonical artifact binds the exact generation and rejects changed baseline evidence")
				: UnitTestResult.Fail(
					"Canonical artifact accepted changed evidence or lost its fixed identity");
		}

		[UnitTest(
			name: "Fixed world seals reject invalid metadata",
			category: "Sync")]
		public static UnitTestResult FixedWorldSealsRejectInvalidMetadata()
		{
			bool invalidGrid = !SnapshotGridSeal.TryCreate(
				SnapshotGridSeal.CurrentSchemaVersion, 2, 2, 3, 3,
				Digest(0x21), out _);
			bool invalidLifecycle = !LifecycleSeal.TryCreate(
				LifecycleSeal.CurrentSchemaVersion, 1, 0, 0, 1,
				Digest(0x22), out _);
			return invalidGrid && invalidLifecycle
				? UnitTestResult.Pass(
					"Fixed grid and lifecycle seals reject inconsistent metadata")
				: UnitTestResult.Fail(
					"An invalid fixed seal was accepted");
		}

		private static bool RejectsChangedBaseline(
			CanonicalJoinPointPlan plan,
			CanonicalJoinPointIdentity identity,
			SnapshotGridSeal grid,
			LifecycleSeal lifecycle)
		{
			DeterministicBaseline changed = Baseline(plan, elapsed: 99d);
			bool rejected = !WorldSealArtifact.TryCreatePublished(
				identity, 0, changed, grid, lifecycle,
				out WorldSealArtifact artifact, out _);
			return rejected && artifact == null;
		}

		private static CanonicalJoinPointPlan Plan()
			=> new(
				41, 10, 20, 21,
				ProtocolCompatibility.CurrentProtocolVersion,
				ProtocolCompatibility.GameBuild);

		private static DeterministicBaseline Baseline(
			CanonicalJoinPointPlan plan, double elapsed = 0d)
			=> Protocol12DeterministicFixture.CreateBaseline(
				tick: plan.CutTick,
				elapsedSimulationTime: elapsed,
				commandSequence: plan.CutSequence);

		private static byte[] Digest(byte value)
		{
			var digest = new byte[SnapshotGridSeal.DigestLength];
			for (int index = 0; index < digest.Length; index++)
				digest[index] = value;
			return digest;
		}
	}
}
