#if DEBUG
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.JoinPoints;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class AgentSessionCanonicalProgressTests
	{
		[UnitTest(
			name: "Agent session canonical projection exposes one metadata seal and exact phases",
			category: "AgentControl")]
		internal static UnitTestResult
			CanonicalProjectionUsesExactLifecycleState()
		{
			AgentCanonicalJoinPointDiagnosticProjection scheduled =
				Canonical(
					generation: 7,
					state: "CutScheduled",
					snapshotReady: false,
					quorumReady: false);
			AgentCanonicalJoinPointDiagnosticProjection ready =
				Canonical(
					generation: 7,
					state: "Ready",
					snapshotReady: true,
					quorumReady: true);
			var readyJson = ready.ToJson();
			var loading = new WorldLoadLifecycleStatus(
				operationGeneration: 3,
				role: WorldLoadRole.ClientCanonicalReload,
				phase: WorldLoadLifecyclePhase.Loading,
				snapshotGeneration: 7,
				generatedWorld: false,
				requiresTeardown: false,
				failureReason: null);
			bool metadataSeal =
				scheduled.MetadataAppliedThrough == 0
				&& scheduled.MetadataTotalParts == 1
				&& ready.MetadataAppliedThrough == 1
				&& ready.MetadataTotalParts == 1;
			bool queryFields =
				readyJson.Value<long>("canonicalGeneration") == 7
				&& readyJson.Value<long>("cutTick") == 120
				&& readyJson.Value<ulong>("cutSequence") == 20
				&& readyJson.Value<string>("canonicalState") == "Ready"
				&& readyJson.Value<int>("journalFrameCount") == 0
				&& readyJson.Value<int>("journalBytes") == 0
				&& readyJson.Value<ulong>("lastOrdinal") == 10
				&& readyJson.Value<bool>("snapshotReady")
				&& readyJson.Value<bool>("globalPeerQuorumReady");
			bool canonicalPhase =
				scheduled.RefineSyncPhase(
					"transportConnected",
					"Connected",
					teardownComplete: false,
					sessionState: "Connected",
					WorldLoadLifecycleStatus.Idle)
				== "canonicalCutScheduled"
				&& ready.RefineSyncPhase(
					"transportConnected",
					"Connected",
					false,
					"Connected",
					WorldLoadLifecycleStatus.Idle)
				== "canonicalQuorumReady";
			bool worldLoadPhase =
				ready.RefineSyncPhase(
					"transportConnected",
					"Connected",
					false,
					"Connected",
					loading)
				== "worldLoadLoading";
			bool terminalWins =
				ready.RefineSyncPhase(
					"readyCommitted",
					"ReadyCommitted",
					false,
					"InGame",
					loading)
				== "readyCommitted";
			return metadataSeal && queryFields && canonicalPhase
			       && worldLoadPhase && terminalWins
				? UnitTestResult.Pass(
					"Canonical query progress uses a sealed 0/1 metadata unit while WorldLoad and Ready terminal phases retain ownership")
				: UnitTestResult.Fail(
					$"Canonical query projection drifted: metadata="
					+ $"{metadataSeal},fields={queryFields},"
					+ $"canonical={canonicalPhase},"
					+ $"worldLoad={worldLoadPhase},terminal={terminalWins}");
		}

		[UnitTest(
			name: "Agent session progress age advances only on monotonic canonical progress",
			category: "AgentControl")]
		internal static UnitTestResult
			ProgressClockRejectsRegressionsAndScopesGenerations()
		{
			var clock = new AgentSessionJoinProgressClock();
			AgentSessionJoinProgressSample capturing = Sample(
				Canonical(
					generation: 9,
					state: "Capturing",
					snapshotReady: false,
					quorumReady: false,
					journalFrames: 4,
					journalBytes: 400,
					lastOrdinal: 14));
			long? initial = clock.Observe(capturing, 10f);
			long? unchanged = clock.Observe(capturing, 54f);
			AgentSessionJoinProgressSample regressed = Sample(
				Canonical(
					generation: 9,
					state: "CutScheduled",
					snapshotReady: false,
					quorumReady: false,
					journalFrames: 3,
					journalBytes: 300,
					lastOrdinal: 13));
			long? regression = clock.Observe(regressed, 55f);
			AgentSessionJoinProgressSample advanced = Sample(
				Canonical(
					generation: 9,
					state: "Ready",
					snapshotReady: true,
					quorumReady: false,
					journalFrames: 5,
					journalBytes: 500,
					lastOrdinal: 15));
			long? progress = clock.Observe(advanced, 55f);
			AgentSessionJoinProgressSample nextGeneration = Sample(
				Canonical(
					generation: 10,
					state: "CutScheduled",
					snapshotReady: false,
					quorumReady: false,
					journalFrames: 0,
					journalBytes: 0,
					lastOrdinal: 20));
			long? rotated = clock.Observe(nextGeneration, 70f);
			long? reset = clock.Observe(
				new AgentSessionJoinProgressSample(
					active: false,
					connectionGeneration: 1,
					snapshotGeneration: 0,
					syncPhase: "Disconnected",
					appliedThrough: -1,
					progressRevision: -1,
					readyState: "None",
					canonical: nextGeneration.Canonical,
					worldLoad: WorldLoadLifecycleStatus.Idle),
				71f);
			bool exact =
				initial == 0
				&& unchanged == 44000
				&& regression == 45000
				&& progress == 0
				&& rotated == 0
				&& reset == null;
			return exact
				? UnitTestResult.Pass(
					"Repeated and regressed diagnostics age naturally; state, journal, snapshot, and generation advances renew the progress clock")
				: UnitTestResult.Fail(
					$"Agent progress clock drifted: initial={initial},"
					+ $"same={unchanged},regression={regression},"
					+ $"progress={progress},rotated={rotated},reset={reset}");
		}

		[UnitTest(
			name: "Agent session progress clock recognizes both canonical reload quorum phases",
			category: "AgentControl")]
		internal static UnitTestResult
			CanonicalReloadPhasesRenewProgressLease()
		{
			AgentCanonicalJoinPointDiagnosticProjection canonical =
				Canonical(
					generation: 11,
					state: "Ready",
					snapshotReady: true,
					quorumReady: false);
			var clientClock = new AgentSessionJoinProgressClock();
			long? loading = clientClock.Observe(
				WorldLoadSample(
					canonical,
					WorldLoadRole.ClientCanonicalReload,
					WorldLoadLifecyclePhase.Loading),
				1f);
			long? unchanged = clientClock.Observe(
				WorldLoadSample(
					canonical,
					WorldLoadRole.ClientCanonicalReload,
					WorldLoadLifecyclePhase.Loading),
				2f);
			long? spawned = clientClock.Observe(
				WorldLoadSample(
					canonical,
					WorldLoadRole.ClientCanonicalReload,
					WorldLoadLifecyclePhase.AwaitingWorldSpawn),
				2f);
			long? continuing = clientClock.Observe(
				WorldLoadSample(
					canonical,
					WorldLoadRole.ClientCanonicalReload,
					WorldLoadLifecyclePhase.Continuing),
				3f);
			long? tail = clientClock.Observe(
				WorldLoadSample(
					canonical,
					WorldLoadRole.ClientCanonicalReload,
					WorldLoadLifecyclePhase.AwaitingTailReplay),
				4f);
			long? completed = clientClock.Observe(
				WorldLoadSample(
					canonical,
					WorldLoadRole.ClientCanonicalReload,
					WorldLoadLifecyclePhase.Completed),
				5f);

			var hostClock = new AgentSessionJoinProgressClock();
			long? hostContinuing = hostClock.Observe(
				WorldLoadSample(
					canonical,
					WorldLoadRole.HostCanonicalReload,
					WorldLoadLifecyclePhase.Continuing),
				10f);
			long? quorum = hostClock.Observe(
				WorldLoadSample(
					canonical,
					WorldLoadRole.HostCanonicalReload,
					WorldLoadLifecyclePhase.AwaitingReloadQuorum),
				11f);
			long? hostCompleted = hostClock.Observe(
				WorldLoadSample(
					canonical,
					WorldLoadRole.HostCanonicalReload,
					WorldLoadLifecyclePhase.Completed),
				12f);

			bool exact =
				loading == 0
				&& unchanged == 1000
				&& spawned == 0
				&& continuing == 0
				&& tail == 0
				&& completed == 0
				&& hostContinuing == 0
				&& quorum == 0
				&& hostCompleted == 0;
			return exact
				? UnitTestResult.Pass(
					"Host reload quorum and client tail replay renew the structured progress lease without collapsing into a timeout")
				: UnitTestResult.Fail(
					$"Canonical reload progress phases drifted: loading="
					+ $"{loading},same={unchanged},spawned={spawned},"
					+ $"continuing={continuing},tail={tail},"
					+ $"completed={completed},hostContinuing="
					+ $"{hostContinuing},quorum={quorum},"
					+ $"hostCompleted={hostCompleted}");
		}

		[UnitTest(
			name: "Agent session query reads canonical coordinator and WorldLoad diagnostics",
			category: "AgentControl")]
		internal static UnitTestResult QueryUsesOwningLifecycleSurfaces()
		{
			MethodInfo query = AccessTools.Method(
				typeof(AgentControlQueries), "Session");
			MethodInfo canonical = AccessTools.PropertyGetter(
				typeof(CanonicalJoinPointCoordinator),
				nameof(CanonicalJoinPointCoordinator.Current));
			MethodInfo worldLoad = AccessTools.PropertyGetter(
				typeof(WorldLoadLifecycleFence),
				nameof(WorldLoadLifecycleFence.Current));
			MethodInfo project = AccessTools.Method(
				typeof(AgentCanonicalJoinPointDiagnosticProjection),
				nameof(AgentCanonicalJoinPointDiagnosticProjection.ToJson));
			MethodInfo progress = AccessTools.Method(
				typeof(AgentSessionJoinProgressClock),
				nameof(AgentSessionJoinProgressClock.Observe));
			bool exact =
				ReflectionExecutionGraph.Reaches(query, canonical)
				&& ReflectionExecutionGraph.Reaches(query, worldLoad)
				&& ReflectionExecutionGraph.Reaches(query, project)
				&& ReflectionExecutionGraph.Reaches(query, progress);
			return exact
				? UnitTestResult.Pass(
					"query.session consumes the coordinator, WorldLoad fence, canonical JSON projection, and monotonic progress clock directly")
				: UnitTestResult.Fail(
					$"Agent canonical query wiring drifted: query={query != null},"
					+ $"canonical={canonical != null},worldLoad={worldLoad != null},"
					+ $"project={project != null},progress={progress != null},"
					+ $"exact={exact}");
		}

		private static AgentSessionJoinProgressSample Sample(
			AgentCanonicalJoinPointDiagnosticProjection canonical)
			=> new(
				active: true,
				connectionGeneration: 1,
				snapshotGeneration: 0,
				syncPhase: canonical.State == "Ready"
					? "canonicalSnapshotReady"
					: canonical.State == "Capturing"
						? "canonicalCapturing"
						: "canonicalCutScheduled",
				appliedThrough: canonical.MetadataAppliedThrough ?? -1,
				progressRevision: -1,
				readyState: "Connected",
				canonical: canonical,
				worldLoad: WorldLoadLifecycleStatus.Idle);

		private static AgentSessionJoinProgressSample WorldLoadSample(
			AgentCanonicalJoinPointDiagnosticProjection canonical,
			WorldLoadRole role,
			WorldLoadLifecyclePhase phase)
			=> new(
				active: true,
				connectionGeneration: 2,
				snapshotGeneration: canonical.Generation,
				syncPhase: "worldLoad" + phase,
				appliedThrough: canonical.MetadataAppliedThrough ?? -1,
				progressRevision: canonical.ProgressRevision,
				readyState: "Loading",
				canonical: canonical,
				worldLoad: new WorldLoadLifecycleStatus(
					operationGeneration: 7,
					role: role,
					phase: phase,
					snapshotGeneration: canonical.Generation,
					generatedWorld: false,
					requiresTeardown: false,
					failureReason: null));

		private static AgentCanonicalJoinPointDiagnosticProjection Canonical(
			long generation,
			string state,
			bool snapshotReady,
			bool quorumReady,
			int journalFrames = 0,
			int journalBytes = 0,
			ulong lastOrdinal = 10)
			=> new(
				generation: generation,
				cutTick: 120,
				cutSequence: 20,
				markerFrameOrdinal: 10,
				state: state,
				journalArmed: true,
				requiresAuthoritativeJournal: true,
				snapshotReady: snapshotReady,
				artifactPublished: snapshotReady,
				globalPeerQuorumReady: quorumReady,
				restoreAuthorized: false,
				attachedJoinerCount: 1,
				journalFrameCount: journalFrames,
				journalBytes: journalBytes,
				lastOrdinal: lastOrdinal,
				progressRevision: journalFrames,
				failure: null,
				failureDetail: null);
	}
}
#endif
