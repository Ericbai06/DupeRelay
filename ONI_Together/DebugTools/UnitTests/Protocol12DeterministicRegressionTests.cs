using System;
using System.Linq;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Tools.Build;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12DeterministicRegressionTests
	{
		[UnitTest(name: "Protocol 12 baseline bypasses sync backlog as barrier control", category: "Determinism")]
		public static UnitTestResult BaselineIsSyncBarrierControl()
		{
			// Given
			var baseline = new DeterministicBaselinePacket();

			// When
			bool isControl = PacketSender.IsSyncBarrierControlForTests(baseline);

			// Then
			return isControl
				? UnitTestResult.Pass("Deterministic baseline is delivered inside the sync barrier")
				: UnitTestResult.Fail("Deterministic baseline was buffered behind the sync barrier");
		}

		[UnitTest(name: "Protocol 12 client keeps an applied baseline pending until commit", category: "Determinism")]
		public static UnitTestResult ClientFixtureKeepsAppliedBaselinePending()
		{
			// Given
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			try
			{
				MultiplayerSession.InSession = true;
				DeterministicSimulation.Reset();
				MultiplayerSession.SetTransportHost(false);
				DeterministicBaseline baseline =
					Protocol12DeterministicFixture.CreateBaseline(tick: 4);

					// When
					bool applied = DeterministicSimulation.ApplyBaseline(7, baseline);
					bool pending = DeterministicSimulation.HasBaseline(7);
					bool inactive = !DeterministicSimulation.Active;

					// Then
					return applied && pending && inactive
						? UnitTestResult.Pass("Applied client baseline remains pending and inactive")
						: UnitTestResult.Fail("Applied client baseline bypassed the commit boundary");
			}
			finally
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
			}
		}

		[UnitTest(name: "Protocol 12 desync keeps deterministic frame managers frozen", category: "Determinism")]
		public static UnitTestResult DesyncKeepsFrameManagersFrozen()
		{
			// Given
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			try
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.InSession = true;
				MultiplayerSession.SetTransportHost(true);
				DeterministicSimulation.ApplyBaseline(
					1, Protocol12DeterministicFixture.CreateBaseline());

				// When
				int packetId = PacketRegistry.GetPacketId(new BuildRequestPacket());
				CommandAdmissionResult admission = DeterministicSimulation.AcceptCommand(
					new DeterministicCommand(
						1, 2, 17, packetId, System.Array.Empty<byte>()));
				bool frameManagerRuns = DeterministicFrameManagerGate.ShouldRun();

				// Then
				if (CommandAdmissionResult.SequenceGap != admission
				    || !DeterministicSimulation.IsDesynced || frameManagerRuns)
					return UnitTestResult.Fail(
						"Desync released a deterministic frame manager");
				return UnitTestResult.Pass(
					"Desync leaves deterministic frame managers frozen");
			}
			finally
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
			}
		}

		[UnitTest(
			name: "Protocol 12 desynced client rejects baselines until deterministic reset",
			category: "Determinism")]
		public static UnitTestResult DesyncedClientCannotApplyRecoveryBaseline()
		{
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			try
			{
				DeterministicSimulation.Reset();
				GameClient.ResetTerminalWorldFault();
				MultiplayerSession.InSession = true;
				MultiplayerSession.SetTransportHost(false);
				DeterministicBaseline baseline =
					Protocol12DeterministicFixture.CreateBaseline(tick: 9);

				DeterministicSimulation.AcceptSessionDesync(
					reporterId: 41,
					tick: 9,
					reason: "synthetic first deterministic cause");
				bool rejected = !DeterministicSimulation.ApplyBaseline(7, baseline)
				                && !DeterministicSimulation.HasBaseline(7);
				bool causePreserved = DeterministicSimulation.IsDesynced
				                      && DeterministicSimulation.DesyncReason.Contains(
					                      "synthetic first deterministic cause",
					                      StringComparison.Ordinal)
				                      && GameClient.TerminalWorldFault.Contains(
					                      "synthetic first deterministic cause",
					                      StringComparison.Ordinal);

				DeterministicSimulation.Reset();
				GameClient.ResetTerminalWorldFault();
				Protocol12DeterministicFixture.UseSyntheticRuntime();
				bool acceptedAfterReset =
					DeterministicSimulation.ApplyBaseline(7, baseline)
					&& DeterministicSimulation.HasBaseline(7)
					&& !DeterministicSimulation.IsDesynced;

				return rejected && causePreserved && acceptedAfterReset
					? UnitTestResult.Pass(
						"A desynced world cannot be healed by a later generation; only reset admits a new baseline")
					: UnitTestResult.Fail(
						$"Desync baseline gate drifted: rejected={rejected},"
						+ $"cause={causePreserved},reset={acceptedAfterReset}");
			}
			finally
			{
				DeterministicSimulation.Reset();
				GameClient.ResetTerminalWorldFault();
				ReadyManager.ResetSessionState();
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
			}
		}

		[UnitTest(name: "Protocol 12 client catch-up is bounded per frame", category: "Determinism")]
		public static UnitTestResult ClientCatchUpIsBounded()
		{
			// Given
			int limit = DeterministicSimulation.MaxCatchUpTicksPerFrame;

			// When
			int capped = DeterministicSimulation.CalculateClientCatchUpTicks(7, 7 + limit + 9);
			int deficit = DeterministicSimulation.CalculateClientCatchUpTicks(7, 9);
			int noLead = DeterministicSimulation.CalculateClientCatchUpTicks(7, 7);

			// Then
			return capped == limit && deficit == 2 && noLead == 0
				? UnitTestResult.Pass("Client catch-up consumes only the bounded confirmed deficit")
				: UnitTestResult.Fail("Client catch-up exceeded its frame cap or invented confirmed ticks");
		}

		[UnitTest(name: "Protocol 12 host lead applies exact backpressure boundary", category: "Determinism")]
		public static UnitTestResult HostLeadWindowIsBounded()
		{
			// Given
			int window = DeterministicSimulation.MaxHostLeadTicks;

			// When
			bool inside = DeterministicSimulation.IsHostLeadWithinWindow(window - 1, 0);
			bool boundary = DeterministicSimulation.IsHostLeadWithinWindow(window, 0);
			bool invalid = DeterministicSimulation.IsHostLeadWithinWindow(-1, 0);

			// Then
			return inside && !boundary && !invalid
				? UnitTestResult.Pass("Host stops exactly at the unacknowledged lead boundary")
				: UnitTestResult.Fail("Host lead window did not apply exact client backpressure");
		}

		[UnitTest(name: "Protocol 12 opinions compare exact deterministic delta time", category: "Determinism")]
		public static UnitTestResult OpinionIncludesExactDeltaTime()
		{
			// Given
			var expected = new DeterministicSyncOpinion(5, 3, 17, 0.05f);
			var same = new DeterministicSyncOpinion(5, 3, 17, 0.05f);
			var different = new DeterministicSyncOpinion(5, 3, 17, 0.05000001f);

			// When
			bool exactMatches = expected.Matches(same);
			bool driftMatches = expected.Matches(different);

			// Then
			return exactMatches && !driftMatches
				? UnitTestResult.Pass("Opinion matching includes exact deterministic delta-time bits")
				: UnitTestResult.Fail("Opinion matching ignored deterministic delta-time drift");
		}

		[UnitTest(name: "Protocol 12 tick acknowledgements admit only monotonic known client progress", category: "Determinism")]
		public static UnitTestResult TickAckAdmissionIsMonotonic()
		{
			// Given
			bool originalHost = MultiplayerSession.IsTransportHost;
			try
			{
				MultiplayerSession.SetTransportHost(true);
				DeterministicSimulation.ApplyBaseline(
					1, Protocol12DeterministicFixture.CreateBaseline(tick: 5));
				DeterministicSimulation.RegisterClientBaselineTick(41, 2);

				// When
				bool forward = DeterministicSimulation.AcceptClientTickAck(41, 4);
				bool duplicate = DeterministicSimulation.AcceptClientTickAck(41, 4);
				bool rollback = DeterministicSimulation.AcceptClientTickAck(41, 3);
				bool future = DeterministicSimulation.AcceptClientTickAck(41, 6);
				bool unknown = DeterministicSimulation.AcceptClientTickAck(42, 4);

				// Then
				return forward && duplicate && !rollback && !future && !unknown
					? UnitTestResult.Pass("Tick ACK admission is known, monotonic, and not ahead of host")
					: UnitTestResult.Fail("Tick ACK admitted rollback, future, or unknown client progress");
			}
			finally
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.SetTransportHost(originalHost);
			}
		}

		[UnitTest(name: "Protocol 12 scene entity records have stable collision ordering", category: "Determinism")]
		public static UnitTestResult SceneEntityRecordOrderingIsStable()
		{
			// Given
			var first = new ProductionStateHash.SceneEntityRecord(3, 9, 4, 12);
			var second = new ProductionStateHash.SceneEntityRecord(3, 7, 4, 12);
			var records = new[] { first, second };

			// When
			Array.Sort(records);
			string[] fields = typeof(ProductionStateHash.SceneEntityRecord)
				.GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
				.Select(field => field.Name).OrderBy(name => name).ToArray();

			// Then
			string[] expectedFields = { "Cell", "NetId", "PrefabHash", "WorldId" };
			return records[0].NetId == 7 && records[1].NetId == 9
			       && fields.SequenceEqual(expectedFields)
				? UnitTestResult.Pass("Scene entity key collisions sort by NetId without presentation state")
				: UnitTestResult.Fail("Scene entity record ordering is unstable or hashes presentation state");
		}

		[UnitTest(name: "Protocol 12 IssuedBySelf nested scopes restore outer command identity", category: "Determinism")]
		public static UnitTestResult IssuedBySelfNestedScopeRestores()
		{
			// Given
			bool originalHost = MultiplayerSession.IsTransportHost;
			ulong originalHostId = MultiplayerSession.HostUserID;
			try
			{
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.HostUserID = 71;

				// When
				using (DeterministicCommandContext.Enter(71))
				{
					if (!DeterministicCommandContext.IssuedBySelf)
						return UnitTestResult.Fail("Outer local command was not identified as self-issued");
					using (DeterministicCommandContext.Enter(72))
						if (DeterministicCommandContext.IssuedBySelf)
							return UnitTestResult.Fail("Nested remote command inherited self-issued identity");
					if (!DeterministicCommandContext.IssuedBySelf
					    || DeterministicCommandContext.SenderId != 71)
						return UnitTestResult.Fail("Nested scope did not restore the outer command identity");
				}
				return !DeterministicCommandContext.IsApplying
					? UnitTestResult.Pass("Nested command scopes restore outer and empty identity")
					: UnitTestResult.Fail("Disposed command scope leaked applying state");
			}
			finally
			{
				MultiplayerSession.HostUserID = originalHostId;
				MultiplayerSession.SetTransportHost(originalHost);
			}
		}

		[UnitTest(
			name: "Protocol 12 paused control dispatch retains deterministic provenance",
			category: "Determinism")]
		public static UnitTestResult PausedControlDispatchRetainsDeterministicProvenance()
		{
			DispatchContext context =
				PacketHandler.CreateDeterministicCommandContext(
					requesterId: 71,
					requesterIsHost: true,
					connectionGeneration: 1);
			if (context.IsDeterministicCommand)
				return UnitTestResult.Fail(
					"Verified host provenance alone forged a deterministic command");

			bool inside;
			using (DeterministicCommandContext.Enter(71))
				inside = context.IsDeterministicCommand;
			return inside && !context.IsDeterministicCommand
				? UnitTestResult.Pass(
					"Paused control-lane commands retain deterministic provenance only inside their authenticated command scope")
				: UnitTestResult.Fail(
					"Paused control-lane dispatch lost provenance or leaked it outside the command scope");
		}

	}
}
