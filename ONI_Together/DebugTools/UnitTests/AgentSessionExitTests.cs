using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using ONI_Together.Misc;
using ONI_Together.Misc.World;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.States;
using ONI_Together.Networking.Transport.Steamworks;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class AgentSessionExitTests
	{
		[UnitTest(
			name: "Agent session connection generation survives peer object replacement",
			category: "AgentControl")]
		internal static UnitTestResult ConnectionGenerationIsProcessMonotonic()
		{
			var first = new MultiplayerPlayer(900001);
			var replacement = new MultiplayerPlayer(900001);
			var directReplacement = new MultiplayerPlayer(900001);
			object firstConnection = new();
			object replacementConnection = new();
			object directReplacementConnection = new();
			try
			{
				AgentConnectionGenerationTracker.ResetForTests();
				first.BeginConnection(firstConnection);
				long firstGeneration =
					AgentConnectionGenerationTracker.Observe(new[] { first });
				long repeatedGeneration =
					AgentConnectionGenerationTracker.Observe(new[] { first });
				long disconnectedGeneration =
					AgentConnectionGenerationTracker.Observe(
						System.Array.Empty<MultiplayerPlayer>());

				replacement.BeginConnection(replacementConnection);
				long reconnectedGeneration =
					AgentConnectionGenerationTracker.Observe(new[] { replacement });
				directReplacement.BeginConnection(directReplacementConnection);
				long directGeneration =
					AgentConnectionGenerationTracker.Observe(new[] { directReplacement });

				bool wireGenerationWasRecreated =
					first.ConnectionGeneration == replacement.ConnectionGeneration;
				bool monotonic = firstGeneration > 0
				                 && repeatedGeneration == firstGeneration
				                 && disconnectedGeneration == firstGeneration
				                 && reconnectedGeneration > firstGeneration
				                 && directGeneration > reconnectedGeneration;
				return monotonic && wireGenerationWasRecreated
					? UnitTestResult.Pass(
						"query.session connectionGeneration advances across disconnects and peer replacement")
					: UnitTestResult.Fail(
						$"Agent connection generation drifted: first={firstGeneration}, "
						+ $"repeat={repeatedGeneration}, disconnected={disconnectedGeneration}, "
						+ $"reconnected={reconnectedGeneration}, direct={directGeneration}, "
						+ $"wireRecreated={wireGenerationWasRecreated}");
			}
			finally
			{
				first.EndConnection(firstConnection, first.ConnectionGeneration);
				replacement.EndConnection(
					replacementConnection, replacement.ConnectionGeneration);
				directReplacement.EndConnection(
					directReplacementConnection, directReplacement.ConnectionGeneration);
				AgentConnectionGenerationTracker.ResetForTests();
			}
			}

			[UnitTest(
				name: "Agent session starts fence transport mismatch and pending work",
				category: "AgentControl")]
			internal static UnitTestResult
				SessionStartsFenceTransportMismatchAndPendingWork()
			{
				bool matchingHost =
					DebugMenu.ValidateAgentHostRequestState(
						inGame: true,
						inMenu: false,
						inSession: true,
						isTransportHost: true,
						inSteamLobby: true,
						hostAfterLoadPending: false,
						clientState: ClientState.Disconnected,
						serverState: ServerState.Started,
						currentTransport:
							NetworkConfig.NetworkTransport.STEAMWORKS,
						requestedTransport:
							NetworkConfig.NetworkTransport.STEAMWORKS,
						out bool alreadyHosting,
						out string matchingReason)
					&& alreadyHosting
					&& matchingReason == null;
				bool mismatchedHost =
					!DebugMenu.ValidateAgentHostRequestState(
						true, false, true, true, true, false,
						ClientState.Disconnected,
						ServerState.Started,
						NetworkConfig.NetworkTransport.STEAMWORKS,
						NetworkConfig.NetworkTransport.RIPTIDE,
						out alreadyHosting,
						out string mismatchReason)
					&& !alreadyHosting
					&& mismatchReason
					== "active-session-transport-mismatch";
				bool pendingHost =
					!DebugMenu.ValidateAgentHostRequestState(
						false, true, false, false, false, true,
						ClientState.Disconnected,
						ServerState.Stopped,
						NetworkConfig.NetworkTransport.RIPTIDE,
						NetworkConfig.NetworkTransport.RIPTIDE,
						out _,
						out string pendingHostReason)
					&& pendingHostReason == "session-start-pending";
				bool idleHost =
					DebugMenu.ValidateAgentHostRequestState(
						true, false, false, false, false, false,
						ClientState.Disconnected,
						ServerState.Stopped,
						NetworkConfig.NetworkTransport.STEAMWORKS,
						NetworkConfig.NetworkTransport.RIPTIDE,
						out bool idleAlreadyHosting,
						out string idleHostReason)
					&& !idleAlreadyHosting
					&& idleHostReason == null;
				bool idleJoin =
					DebugMenu.ValidateDebugPreGameJoinRequestState(
						true, false, false, false, false,
						ClientState.Disconnected,
						ServerState.Stopped,
						out string idleJoinReason)
					&& idleJoinReason == null;
				bool pendingJoin =
					!DebugMenu.ValidateDebugPreGameJoinRequestState(
						true, false, false, false, true,
						ClientState.Disconnected,
						ServerState.Stopped,
						out string pendingJoinReason)
					&& pendingJoinReason == "session-already-active";
				MethodInfo updateTransport = AccessTools.Method(
					typeof(NetworkConfig),
					nameof(NetworkConfig.UpdateTransport),
					new[] { typeof(NetworkConfig.NetworkTransport) });
				bool bothHostsSelectTransport = new[]
					{
						"StartConfiguredLanHost",
						"StartConfiguredSteamHost",
					}
					.Select(name => AccessTools.Method(
						typeof(DebugMenu), name))
					.All(method => ReflectionExecutionGraph.Reaches(
						method, updateTransport));
				return matchingHost && mismatchedHost
				       && pendingHost && idleHost
				       && idleJoin && pendingJoin
				       && bothHostsSelectTransport
					? UnitTestResult.Pass(
						"Host idempotence is transport-exact, pending starts are fenced, and both host paths explicitly select their transport")
					: UnitTestResult.Fail(
						$"Agent session start state drifted: matching="
						+ $"{matchingHost},mismatch={mismatchedHost},"
						+ $"pendingHost={pendingHost},idleHost={idleHost},"
						+ $"idleJoin={idleJoin},pendingJoin={pendingJoin},"
						+ $"transportSelection={bothHostsSelectTransport}");
			}

			[UnitTest(
				name: "Steam join callbacks are generation fenced and terminal",
				category: "AgentControl")]
			internal static UnitTestResult
				SteamJoinCallbacksAreGenerationFencedAndTerminal()
			{
				const long joinGeneration = 17;
				const long sessionGeneration = 29;
				const ulong lobbyId = 76561198000000001;
				bool exactCallback = SteamLobby.IsCurrentLobbyJoinCallback(
					joinGeneration,
					joinGeneration,
					sessionGeneration,
					sessionGeneration,
					lobbyId,
					lobbyId);
				bool staleJoinRejected =
					!SteamLobby.IsCurrentLobbyJoinCallback(
						joinGeneration - 1,
						joinGeneration,
						sessionGeneration,
						sessionGeneration,
						lobbyId,
						lobbyId);
				bool staleSessionRejected =
					!SteamLobby.IsCurrentLobbyJoinCallback(
						joinGeneration,
						joinGeneration,
						sessionGeneration - 1,
						sessionGeneration,
						lobbyId,
						lobbyId);
				bool wrongLobbyRejected =
					!SteamLobby.IsCurrentLobbyJoinCallback(
						joinGeneration,
						joinGeneration,
						sessionGeneration,
						sessionGeneration,
						lobbyId,
						lobbyId + 1);
				bool responseExact =
					SteamLobby.IsSuccessfulLobbyEnter(
						ioFailure: false,
						(uint)Steamworks.EChatRoomEnterResponse
							.k_EChatRoomEnterResponseSuccess)
					&& !SteamLobby.IsSuccessfulLobbyEnter(
						ioFailure: true,
						(uint)Steamworks.EChatRoomEnterResponse
							.k_EChatRoomEnterResponseSuccess)
					&& !SteamLobby.IsSuccessfulLobbyEnter(
						ioFailure: false,
						(uint)Steamworks.EChatRoomEnterResponse
							.k_EChatRoomEnterResponseFull);

				MethodInfo lobbyEntered = AccessTools.Method(
					typeof(SteamLobby), "OnLobbyEntered");
				MethodInfo callbackGuard = AccessTools.Method(
					typeof(SteamLobby),
					nameof(SteamLobby.IsCurrentLobbyJoinCallback));
				MethodInfo responseGuard = AccessTools.Method(
					typeof(SteamLobby),
					nameof(SteamLobby.IsSuccessfulLobbyEnter));
				MethodInfo failPending = AccessTools.Method(
					typeof(SteamLobby), "FailPendingLobbyJoin");
				MethodInfo beginJoin = AccessTools.Method(
					typeof(GameClient),
					nameof(GameClient.BeginSessionJoinAttempt));
				MethodInfo failJoin = AccessTools.Method(
					typeof(GameClient),
					nameof(GameClient.FailSessionJoin));
				MethodInfo setError = AccessTools.Method(
					typeof(GameClient), "SetError");
				MethodInfo startConfigured = AccessTools.Method(
					typeof(DebugMenu), "StartConfiguredSteamJoin");
				MethodInfo handleFailure = AccessTools.Method(
					typeof(DebugMenu),
					"HandleConfiguredSteamJoinFailure");
				MethodInfo sharedCancel = AccessTools.Method(
					typeof(DebugMenu), "CancelPendingAgentSessionWork");
				MethodInfo cancelSteam = AccessTools.Method(
					typeof(SteamLobby),
					nameof(SteamLobby.CancelPendingJoin));
				MethodInfo joinLobby = AccessTools.Method(
					typeof(SteamLobby),
					nameof(SteamLobby.TryJoinLobby));
				MethodInfo legacyJoin = AccessTools.Method(
					typeof(SteamLobby),
					nameof(SteamLobby.JoinLobby),
					new[]
					{
						typeof(Steamworks.CSteamID),
						typeof(System.Action<Steamworks.CSteamID>),
						typeof(string),
					});
				MethodInfo legacyJoinByCode = AccessTools.Method(
					typeof(SteamLobby),
					nameof(SteamLobby.JoinLobbyByCode),
					new[]
					{
						typeof(string),
						typeof(string),
						typeof(System.Action<Steamworks.CSteamID>),
						typeof(System.Action<string>),
					});
				MethodInfo tryJoinByCode = AccessTools.Method(
					typeof(SteamLobby),
					nameof(SteamLobby.TryJoinLobbyByCode));
				bool responseWiring =
					ReflectionExecutionGraph.Reaches(
						lobbyEntered, callbackGuard)
					&& ReflectionExecutionGraph.Reaches(
						lobbyEntered, responseGuard)
					&& ReflectionExecutionGraph.Reaches(
						lobbyEntered, failPending);
				bool terminalWiring =
					ReflectionExecutionGraph.Reaches(
						joinLobby, beginJoin)
					&& ReflectionExecutionGraph.Reaches(
						startConfigured, handleFailure)
					&& ReflectionExecutionGraph.Reaches(
						failPending, failJoin)
					&& ReflectionExecutionGraph.Reaches(
						failJoin, setError);
				bool teardownWiring =
					ReflectionExecutionGraph.Reaches(
						sharedCancel, cancelSteam);
				bool publicApiStable =
					legacyJoin?.ReturnType == typeof(void)
					&& legacyJoinByCode?.ReturnType == typeof(void)
					&& ReflectionExecutionGraph.Reaches(
						legacyJoin, joinLobby)
					&& ReflectionExecutionGraph.Reaches(
						legacyJoinByCode, tryJoinByCode);

				return exactCallback && staleJoinRejected
				       && staleSessionRejected && wrongLobbyRejected
				       && responseExact && responseWiring
				       && terminalWiring && teardownWiring
				       && publicApiStable
					? UnitTestResult.Pass(
						"Only the exact Steam/session generation can enter; rejection becomes queryable GameClient.Error and teardown cancels pending callbacks")
					: UnitTestResult.Fail(
						"Steam async join contract drifted: "
						+ $"exact={exactCallback},staleJoin="
						+ $"{staleJoinRejected},staleSession="
						+ $"{staleSessionRejected},lobby="
						+ $"{wrongLobbyRejected},response={responseExact},"
						+ $"wiring={responseWiring},terminal="
						+ $"{terminalWiring},teardown={teardownWiring},"
						+ $"api={publicApiStable}");
			}

			[UnitTest(
				name: "Agent host attempts fence delayed LAN and Steam callbacks by generation",
				category: "AgentControl")]
		internal static UnitTestResult HostAttemptsAreGenerationFenced()
		{
			FieldInfo state = typeof(GameServer).GetField(
				"_state", BindingFlags.Static | BindingFlags.NonPublic);
			FieldInfo generation = typeof(GameServer).GetField(
				"_startAttemptGeneration",
				BindingFlags.Static | BindingFlags.NonPublic);
			FieldInfo lastError = typeof(GameServer).GetField(
				"_lastError", BindingFlags.Static | BindingFlags.NonPublic);
			FieldInfo stage = typeof(GameServer).GetField(
				"_currentStage", BindingFlags.Static | BindingFlags.NonPublic);
			FieldInfo terminal = typeof(GameServer).GetField(
				"_terminalDiagnostic",
				BindingFlags.Static | BindingFlags.NonPublic);
			object originalState = state?.GetValue(null);
			object originalGeneration = generation?.GetValue(null);
			object originalError = lastError?.GetValue(null);
			object originalStage = stage?.GetValue(null);
			object originalTerminal = terminal?.GetValue(null);
			try
			{
				if (state == null || generation == null || lastError == null
				    || stage == null || terminal == null)
					return UnitTestResult.Fail(
						"Could not inspect host start attempt generation");
				state.SetValue(null, ServerState.Stopped);
				generation.SetValue(null, 0L);
				long first = GameServer.BeginStartAttempt("request.lan");
				bool firstCurrent =
					GameServer.IsCurrentStartAttempt(first);
				long second = GameServer.BeginStartAttempt("request.steam");
				bool replacementFenced =
					!GameServer.IsCurrentStartAttempt(first)
					&& GameServer.IsCurrentStartAttempt(second);
				GameServer.InvalidateStartAttempt();
				bool teardownFenced =
					!GameServer.IsCurrentStartAttempt(second);
				return first > 0 && second > first
				       && firstCurrent && replacementFenced && teardownFenced
					? UnitTestResult.Pass(
						"Replaced and torn-down host attempts cannot execute delayed LAN or Steam callbacks")
					: UnitTestResult.Fail(
						$"Host attempt generation drifted: first={first},"
						+ $"second={second},firstCurrent={firstCurrent},"
						+ $"replacementFenced={replacementFenced},"
						+ $"teardownFenced={teardownFenced}");
			}
			finally
			{
				if (state != null)
					state.SetValue(null, originalState);
				if (generation != null)
					generation.SetValue(null, originalGeneration);
				if (lastError != null)
					lastError.SetValue(null, originalError);
				if (stage != null)
					stage.SetValue(null, originalStage);
				if (terminal != null)
					terminal.SetValue(null, originalTerminal);
			}
		}

		[UnitTest(
			name: "Agent session exit invalidates pending reconnect work",
			category: "AgentControl")]
			internal static UnitTestResult ExitInvalidatesPendingReconnectWork()
			{
				long before = GameClient.CaptureSessionControlGeneration();
				bool originalHostAfterLoad =
					MultiplayerSession.ShouldHostAfterLoad;
				try
				{
					MultiplayerSession.ShouldHostAfterLoad = true;
					DebugMenu.CancelPendingAgentSessionWork();
					long after =
						GameClient.CaptureSessionControlGeneration();
					bool invalidated = after > before
					                   && !GameClient
						                   .IsCurrentSessionControlGeneration(
							                   before)
					                   && GameClient
						                   .IsCurrentSessionControlGeneration(
							                   after);
					bool hostLoadCancelled =
						!MultiplayerSession.ShouldHostAfterLoad;
					bool reconnectGuarded =
						ReflectionExecutionGraph.Reaches(
							IteratorMoveNext("AutoReconnectCoroutine"),
							AccessTools.Method(
								typeof(GameClient),
								nameof(GameClient
									.IsCurrentSessionControlGeneration)));
					bool errorReturnGuarded =
						ReflectionExecutionGraph.Reaches(
							IteratorMoveNext(
								"ShowMessageAndReturnToTitle"),
							AccessTools.Method(
								typeof(GameClient),
								nameof(GameClient
									.IsCurrentSessionControlGeneration)));
					return invalidated && hostLoadCancelled
					       && reconnectGuarded && errorReturnGuarded
						? UnitTestResult.Pass(
							"session.exit cancellation invalidates client reconnect, delayed error-return, and pending host-after-load work")
						: UnitTestResult.Fail(
							$"session.exit cancellation drifted: "
							+ $"invalidated={invalidated},hostLoad="
							+ $"{hostLoadCancelled},reconnect="
							+ $"{reconnectGuarded},errorReturn="
							+ $"{errorReturnGuarded}");
				}
				finally
				{
					MultiplayerSession.ShouldHostAfterLoad =
						originalHostAfterLoad;
				}
			}

			[UnitTest(
				name: "Agent session teardown normalizes every terminal server state",
				category: "AgentControl")]
			internal static UnitTestResult TeardownNormalizesTerminalServerState()
			{
				FieldInfo state = typeof(GameServer).GetField(
					"_state", BindingFlags.Static | BindingFlags.NonPublic);
				FieldInfo lastError = typeof(GameServer).GetField(
					"_lastError", BindingFlags.Static | BindingFlags.NonPublic);
				object originalState = state?.GetValue(null);
				object originalError = lastError?.GetValue(null);
				try
				{
					if (state == null || lastError == null)
						return UnitTestResult.Fail(
							"Could not inspect GameServer terminal state");
					state.SetValue(null, ServerState.Error);
					lastError.SetValue(null, "stale transport failure");
					bool activeSessionRejected =
						!GameServer.TryFinalizeSessionTeardown(
							inSession: true, isTransportHost: false)
						&& GameServer.State == ServerState.Error;
					bool activeHostRejected =
						!GameServer.TryFinalizeSessionTeardown(
							inSession: false, isTransportHost: true)
						&& GameServer.State == ServerState.Error;
					state.SetValue(null, ServerState.Started);
					bool activeServerRejected =
						!GameServer.TryFinalizeSessionTeardown(
							inSession: false, isTransportHost: false)
						&& GameServer.State == ServerState.Started;
					state.SetValue(null, ServerState.Error);
					bool finalized = GameServer.TryFinalizeSessionTeardown(
						                 inSession: false,
						                 isTransportHost: false)
					                 && GameServer.State == ServerState.Stopped
					                 && string.IsNullOrEmpty(GameServer.LastError);
					return activeSessionRejected && activeHostRejected
					       && activeServerRejected && finalized
						? UnitTestResult.Pass(
							"Only a transport-free teardown clears stale server errors and reaches Stopped")
						: UnitTestResult.Fail(
							$"Server teardown normalization drifted: sessionGuard="
							+ $"{activeSessionRejected},hostGuard="
							+ $"{activeHostRejected},serverGuard="
							+ $"{activeServerRejected},finalized={finalized},"
							+ $"state={GameServer.State},error={GameServer.LastError}");
				}
				finally
				{
					if (state != null)
						state.SetValue(null, originalState);
					if (lastError != null)
						lastError.SetValue(null, originalError);
				}
			}

			[UnitTest(
				name: "Agent server terminal diagnostic is scoped to one host attempt",
				category: "AgentControl")]
			internal static UnitTestResult
				ServerTerminalDiagnosticIsHostAttemptScoped()
			{
				FieldInfo state = typeof(GameServer).GetField(
					"_state", BindingFlags.Static | BindingFlags.NonPublic);
				FieldInfo lastError = typeof(GameServer).GetField(
					"_lastError", BindingFlags.Static | BindingFlags.NonPublic);
				FieldInfo stage = typeof(GameServer).GetField(
					"_currentStage",
					BindingFlags.Static | BindingFlags.NonPublic);
				FieldInfo terminal = typeof(GameServer).GetField(
					"_terminalDiagnostic",
					BindingFlags.Static | BindingFlags.NonPublic);
				object originalState = state?.GetValue(null);
				object originalError = lastError?.GetValue(null);
				object originalStage = stage?.GetValue(null);
				object originalTerminal = terminal?.GetValue(null);
				try
				{
					if (state == null || lastError == null || stage == null
					    || terminal == null)
						return UnitTestResult.Fail(
							"Could not inspect GameServer terminal diagnostic state");
					const string firstStage = "deterministic.restore";
					const string firstReason =
						"plan.state_owner canonicalization failure";
					GameServer.MarkRuntimeError(firstStage, firstReason);
					bool recorded =
						GameServer.TryGetTerminalDiagnostic(
							out ServerTerminalDiagnostic diagnostic)
						&& diagnostic.Stage == firstStage
						&& diagnostic.Reason == firstReason
						&& GameServer.LastError == firstReason;
					GameServer.FailStart(
						"transport.start",
						"later generic transport failure");
					bool repeatedFailurePreserved =
						GameServer.TryGetTerminalDiagnostic(
							out diagnostic)
						&& diagnostic.Stage == firstStage
						&& diagnostic.Reason == firstReason
						&& GameServer.LastError == firstReason;
					JObject projectedDiagnostic =
						AgentControlQueries.ProjectServerTerminalDiagnostic(
							available: true, diagnostic) as JObject;
					bool structuredQuery =
						projectedDiagnostic?.Value<string>("stage")
						== firstStage
						&& projectedDiagnostic.Value<string>("reason")
						== firstReason;
					AgentSessionDiagnosticProjection projection =
						AgentSessionDiagnosticProjection.Create(
							inSession: false,
							transportConnected: false,
							isTransportHost: false,
							inSteamLobby: false,
							clientState: ClientState.Disconnected,
							clientError: null,
							serverState: GameServer.State,
							serverError: GameServer.LastError,
							clientSyncPhase: "Disconnected",
							readyState: "None",
							activeSyncBarrier: false,
							transferMatchesLifecycle: false,
							transfer: null,
							serverTerminalOwned: diagnostic.IsValid);
					bool survivesOwnershipCleanup =
						projection.State == ServerState.Error.ToString()
						&& projection.StateOwner == "server"
						&& projection.LastError == firstReason;

					GameServer.BeginStartAttempt("request.lan");
					bool newAttemptCleared =
						GameServer.State == ServerState.Preparing
						&& string.IsNullOrEmpty(GameServer.LastError)
						&& !GameServer.TryGetTerminalDiagnostic(out _);

					GameServer.MarkRuntimeError(
						"transport.start", "second attempt failed");
					bool teardownCleared =
						GameServer.TryFinalizeSessionTeardown(
							inSession: false, isTransportHost: false)
						&& GameServer.State == ServerState.Stopped
						&& string.IsNullOrEmpty(GameServer.LastError)
						&& !GameServer.TryGetTerminalDiagnostic(out _);
					return recorded && repeatedFailurePreserved
					       && structuredQuery
					       && survivesOwnershipCleanup
					       && newAttemptCleared && teardownCleared
						? UnitTestResult.Pass(
							"Server terminal stage and reason survive host-flag cleanup, then clear on the next attempt and completed teardown")
						: UnitTestResult.Fail(
							$"Server terminal diagnostic lifecycle drifted: "
							+ $"recorded={recorded},repeated="
							+ $"{repeatedFailurePreserved},query="
							+ $"{structuredQuery},ownership="
							+ $"{survivesOwnershipCleanup},newAttempt="
							+ $"{newAttemptCleared},teardown={teardownCleared},"
							+ $"state={GameServer.State},error="
							+ $"{GameServer.LastError}");
				}
				finally
				{
					if (state != null)
						state.SetValue(null, originalState);
					if (lastError != null)
						lastError.SetValue(null, originalError);
					if (stage != null)
						stage.SetValue(null, originalStage);
					if (terminal != null)
						terminal.SetValue(null, originalTerminal);
				}
			}

			[UnitTest(
				name: "Agent leave exit and quit share one clean teardown path",
				category: "AgentControl")]
			internal static UnitTestResult SessionMutationsShareCleanTeardown()
			{
				MethodInfo shared = AccessTools.Method(
					typeof(DebugMenu), "TryFinalizeAgentSessionTeardown");
				MethodInfo finalizeServer = AccessTools.Method(
					typeof(GameServer),
					nameof(GameServer.TryFinalizeSessionTeardown));
				bool everyMutationUsesShared = new[]
					{
						"LeaveAgentSession", "ExitAgentSession", "QuitAgentSession",
					}
					.Select(name => AccessTools.Method(typeof(DebugMenu), name))
					.All(method => ReflectionExecutionGraph.Reaches(method, shared));
				bool sharedOwnsInvariants =
					ReflectionExecutionGraph.Reaches(
						shared,
						AccessTools.Method(
							typeof(GameClient),
							nameof(GameClient.CancelPendingSessionJoin)))
					&& ReflectionExecutionGraph.Reaches(
						shared,
						AccessTools.Method(
							typeof(NetworkConfig), nameof(NetworkConfig.Stop)))
					&& ReflectionExecutionGraph.Reaches(
						shared,
						AccessTools.Method(
							typeof(GameClient), nameof(GameClient.Disconnect)))
					&& ReflectionExecutionGraph.Reaches(
						shared,
						AccessTools.Method(
							typeof(MultiplayerSession),
							nameof(MultiplayerSession.Clear)))
					&& ReflectionExecutionGraph.Reaches(shared, finalizeServer);
				bool queryExposesCleanTerminal =
					AgentControlQueries.IsSessionTeardownComplete(
						inSession: false,
						transportConnected: false,
						isTransportHost: false,
						inSteamLobby: false,
						clientState: ClientState.Disconnected,
						serverState: ServerState.Stopped)
					&& !AgentControlQueries.IsSessionTeardownComplete(
						inSession: false,
						transportConnected: false,
						isTransportHost: false,
						inSteamLobby: false,
						clientState: ClientState.Disconnected,
						serverState: ServerState.Error)
					&& !AgentControlQueries.IsSessionTeardownComplete(
						inSession: true,
						transportConnected: true,
						isTransportHost: false,
						inSteamLobby: false,
						clientState: ClientState.InGame,
						serverState: ServerState.Stopped);
				return everyMutationUsesShared && sharedOwnsInvariants
				       && queryExposesCleanTerminal
					? UnitTestResult.Pass(
						"leave, exit, and quit cancel pending work, stop transport, and normalize one queryable terminal state")
					: UnitTestResult.Fail(
						$"Agent teardown path drifted: shared="
						+ $"{everyMutationUsesShared},invariants="
						+ $"{sharedOwnsInvariants},query={queryExposesCleanTerminal}");
			}

		[UnitTest(
			name: "Agent session exit returns to frontend without terminating the process",
			category: "AgentControl")]
		internal static UnitTestResult ExitPreservesGameProcess()
		{
			MethodInfo exit = IteratorMoveNext(
				typeof(DebugMenu), "ExitWorldToFrontend");
			MethodInfo quit = IteratorMoveNext(
				typeof(DebugMenu), "QuitApplicationAfterResponse");
			MethodInfo requestFrontend = AccessTools.Method(
				typeof(Utils), nameof(Utils.RequestReturnToFrontend));
			MethodInfo loadingOverlay = AccessTools.Method(
				typeof(LoadingOverlay), nameof(LoadingOverlay.Load),
				new[] { typeof(System.Action) });
			MethodInfo normalQuit = AccessTools.Method(
				typeof(PauseScreen), "OnQuitConfirm",
				new[] { typeof(bool) });
			MethodInfo triggerQuit = AccessTools.Method(
				typeof(PauseScreen), nameof(PauseScreen.TriggerQuitGame));
			MethodInfo forceStop = AccessTools.Method(
				typeof(LoadScreen), nameof(LoadScreen.ForceStopGame));
			MethodInfo loadFrontend = AccessTools.Method(
				typeof(App), nameof(App.LoadScene), new[] { typeof(string) });
			MethodInfo applicationQuit = AccessTools.Method(
				typeof(Application), nameof(Application.Quit), System.Type.EmptyTypes);
			MethodInfo clientReturn = AccessTools.Method(
				typeof(GameClient), "BackToMainMenu");
			MethodInfo clientFailureReturn =
				IteratorMoveNext("ShowMessageAndReturnToTitle");
			MethodInfo saveFailureReturn =
				IteratorMoveNext(typeof(SaveHelper), "ShowMessageAndReturnToTitle");
			bool officialLifecycle =
				ReflectionExecutionGraph.Reaches(exit, requestFrontend)
				&& ReflectionExecutionGraph.Reaches(requestFrontend, loadingOverlay)
				&& ReflectionExecutionGraph.Reaches(requestFrontend, normalQuit)
				&& ReflectionExecutionGraph.Reaches(requestFrontend, triggerQuit)
				&& ReflectionExecutionGraph.Reaches(triggerQuit, forceStop)
				&& ReflectionExecutionGraph.Reaches(triggerQuit, loadFrontend);
			bool allReturnPathsShared =
				ReflectionExecutionGraph.Reaches(clientReturn, requestFrontend)
				&& ReflectionExecutionGraph.Reaches(
					clientFailureReturn, requestFrontend)
				&& ReflectionExecutionGraph.Reaches(
					saveFailureReturn, requestFrontend);
			bool exitPreservesProcess =
				AccessTools.Method(typeof(Utils), "ForceQuitGame") == null
				&& !ReflectionExecutionGraph.Reaches(exit, applicationQuit);
			bool quitTerminatesProcess =
				ReflectionExecutionGraph.Reaches(quit, applicationQuit);
			return officialLifecycle && allReturnPathsShared
			       && exitPreservesProcess && quitTerminatesProcess
				? UnitTestResult.Pass(
					"All world exits use ONI's ForceStopGame lifecycle while session.quit alone terminates the process")
				: UnitTestResult.Fail(
					$"Session exit/quit boundary drifted: lifecycle={officialLifecycle}, "
					+ $"shared={allReturnPathsShared}, preserve={exitPreservesProcess}, "
					+ $"quit={quitTerminatesProcess}");
		}

			[UnitTest(
				name: "Agent session failures expose their exact terminal reason",
				category: "AgentControl")]
			internal static UnitTestResult SessionFailureReasonIsQueryable()
		{
			MethodInfo clientError = AccessTools.Method(
				typeof(GameClient), "SetError");
			MethodInfo clientErrorGetter = AccessTools.PropertyGetter(
				typeof(GameClient), nameof(GameClient.LastError));
			MethodInfo serverErrorGetter = AccessTools.PropertyGetter(
				typeof(GameServer), nameof(GameServer.LastError));
			MethodInfo serverTerminalGetter = AccessTools.Method(
				typeof(GameServer),
				nameof(GameServer.TryGetTerminalDiagnostic));
			MethodInfo serverFailureWithReason = AccessTools.Method(
				typeof(GameServer),
				"FailStart",
				new[] { typeof(string) });
			MethodInfo serverFailureWithStage = AccessTools.Method(
				typeof(GameServer),
				"FailStart",
				new[] { typeof(string), typeof(string) });
			MethodInfo runtimeFailureWithStage = AccessTools.Method(
				typeof(GameServer),
				nameof(GameServer.MarkRuntimeError),
				new[] { typeof(string), typeof(string) });
			MethodInfo lanStart = AccessTools.Method(
				typeof(NetworkConfig), "StartRawServer");
			MethodInfo startRequest = AccessTools.Method(
				typeof(NetworkConfig), nameof(NetworkConfig.StartServer));
			MethodInfo serverStart = AccessTools.Method(
				typeof(GameServer), nameof(GameServer.Start));
			MethodInfo serverUpdate = AccessTools.Method(
				typeof(GameServer), nameof(GameServer.Update));
			MethodInfo steamCreated = AccessTools.Method(
				typeof(Networking.Transport.Steamworks.SteamLobby),
				"OnLobbyCreated");
			MethodInfo pendingSteamGuard = AccessTools.Method(
				typeof(Networking.Transport.Steamworks.SteamLobby),
				"CanStartPendingLobby");
			MethodInfo currentStartAttempt = AccessTools.Method(
				typeof(GameServer),
				nameof(GameServer.IsCurrentStartAttempt));
			MethodInfo delayedLanStart = IteratorMoveNext(
				typeof(NetworkConfig), "StartRawDelayed");
			MethodInfo query = AccessTools.Method(
				typeof(AgentControlQueries), "Session");
			bool clientBoundaries = new[]
				{
					AccessTools.Method(
						typeof(GameClient), nameof(GameClient.ConnectToHost)),
					AccessTools.Method(
						typeof(GameClient), "HandleHostProtocolRejection"),
					AccessTools.Method(
						typeof(GameClient), "FailConnectionValidation"),
					IteratorMoveNext("ShowMessageAndReturnToTitle"),
				}
				.All(method => ReflectionExecutionGraph.Reaches(
					method, clientError));
			bool queryExposesReason =
				ReflectionExecutionGraph.Reaches(query, clientErrorGetter)
				&& ReflectionExecutionGraph.Reaches(query, serverErrorGetter)
				&& ReflectionExecutionGraph.Reaches(
					query, serverTerminalGetter);
			bool serverBoundary =
				ReflectionExecutionGraph.Reaches(
					lanStart, serverFailureWithReason)
				&& ReflectionExecutionGraph.Reaches(
					startRequest, serverFailureWithStage)
				&& ReflectionExecutionGraph.Reaches(
					serverStart, serverFailureWithStage)
				&& ReflectionExecutionGraph.Reaches(
					serverUpdate, runtimeFailureWithStage)
				&& ReflectionExecutionGraph.Reaches(
					steamCreated, serverStart);
			bool asyncHostBoundaries =
				ReflectionExecutionGraph.Reaches(
					delayedLanStart, currentStartAttempt)
				&& ReflectionExecutionGraph.Reaches(
					steamCreated, pendingSteamGuard);
			return clientBoundaries && serverBoundary && asyncHostBoundaries
			       && queryExposesReason
				? UnitTestResult.Pass(
					"Client and server terminal failures flow into query.session.lastError")
				: UnitTestResult.Fail(
					$"Session failure diagnostics drifted: boundaries="
					+ $"{clientBoundaries},server={serverBoundary},"
					+ $"async={asyncHostBoundaries},query={queryExposesReason}");
			}

			[UnitTest(
				name: "Agent session terminal lifecycle outranks stale transfer diagnostics",
				category: "AgentControl")]
			internal static UnitTestResult TerminalLifecycleOutranksStaleTransfer()
			{
				var staleTransfer = new WorldDataTransferStatus
				{
					SyncPhase = "worldData",
					SnapshotGeneration = 42,
					AppliedThrough = 12,
					TotalParts = 20,
				};
				AgentSessionDiagnosticProjection committed =
					AgentSessionDiagnosticProjection.Create(
						inSession: true,
						transportConnected: true,
						isTransportHost: false,
						inSteamLobby: false,
						clientState: ClientState.InGame,
						clientError: null,
						serverState: ServerState.Stopped,
						serverError: null,
						clientSyncPhase: "readyCommitted",
						readyState: "ReadyCommitted",
						activeSyncBarrier: false,
						transferMatchesLifecycle: false,
						transfer: staleTransfer);
				AgentSessionDiagnosticProjection tornDown =
					AgentSessionDiagnosticProjection.Create(
						inSession: false,
						transportConnected: false,
						isTransportHost: false,
						inSteamLobby: false,
						clientState: ClientState.Disconnected,
						clientError: null,
						serverState: ServerState.Stopped,
						serverError: null,
						clientSyncPhase: "Disconnected",
						readyState: "None",
						activeSyncBarrier: false,
						transferMatchesLifecycle: true,
						transfer: staleTransfer);
				bool committedWins =
					committed.State == ClientState.InGame.ToString()
					&& committed.ReadyState == "ReadyCommitted"
					&& committed.SyncPhase == "readyCommitted"
					&& committed.Transfer == null;
				bool teardownWins =
					tornDown.TeardownComplete
					&& tornDown.SyncPhase == "teardownComplete"
					&& tornDown.Transfer == null;
				return committedWins && teardownWins
					? UnitTestResult.Pass(
						"Ready commit and teardown suppress stale transfer phase and progress")
					: UnitTestResult.Fail(
						$"Terminal session projection leaked transfer state: "
						+ $"committedPhase={committed.SyncPhase},"
						+ $"committedTransfer={committed.Transfer != null},"
						+ $"teardown={tornDown.TeardownComplete},"
						+ $"teardownPhase={tornDown.SyncPhase},"
						+ $"teardownTransfer={tornDown.Transfer != null}");
			}

			[UnitTest(
				name: "Agent session projection scopes errors and transfer refinements",
				category: "AgentControl")]
			internal static UnitTestResult ProjectionScopesErrorsAndTransferRefinements()
			{
				var transfer = new WorldDataTransferStatus
				{
					SyncPhase = "worldData",
					SnapshotGeneration = 7,
				};
				AgentSessionDiagnosticProjection unmatched =
					AgentSessionDiagnosticProjection.Create(
						true, true, false, false,
						ClientState.Connected, null,
						ServerState.Stopped, null,
						"worldBaseline", "WorldBaseline",
						false, false, transfer);
				AgentSessionDiagnosticProjection matched =
					AgentSessionDiagnosticProjection.Create(
						true, true, false, false,
						ClientState.Connected, null,
						ServerState.Stopped, null,
						"worldBaseline", "WorldBaseline",
						false, true, transfer);
				AgentSessionDiagnosticProjection host =
					AgentSessionDiagnosticProjection.Create(
						true, true, true, false,
						ClientState.Error, "stale client failure",
						ServerState.Started, null,
						"Error", "HostReady",
						false, false, null);
				AgentSessionDiagnosticProjection client =
					AgentSessionDiagnosticProjection.Create(
						true, true, false, false,
						ClientState.InGame, null,
						ServerState.Error, "stale server failure",
						"readyCommitted", "ReadyCommitted",
						false, false, null);
				AgentSessionDiagnosticProjection hostFailure =
					AgentSessionDiagnosticProjection.Create(
						false, false, true, false,
						ClientState.Error, "stale client failure",
						ServerState.Error, "host failure",
						"Error", "None",
						false, false, null);
				AgentSessionDiagnosticProjection clientFailure =
					AgentSessionDiagnosticProjection.Create(
						false, false, false, false,
						ClientState.Error, "client failure",
						ServerState.Error, "stale server failure",
						"Error", "None",
						false, false, null);
				bool matchingOnly =
					unmatched.SyncPhase == "worldBaseline"
					&& unmatched.Transfer == null
					&& matched.SyncPhase == "worldData"
					&& object.ReferenceEquals(matched.Transfer, transfer);
				bool roleIsolation =
					host.State == ServerState.Started.ToString()
					&& host.StateOwner == "server"
					&& string.IsNullOrEmpty(host.LastError)
					&& client.State == ClientState.InGame.ToString()
					&& client.StateOwner == "client"
					&& string.IsNullOrEmpty(client.LastError)
					&& hostFailure.LastError == "host failure"
					&& clientFailure.LastError == "client failure";
				return matchingOnly && roleIsolation
					? UnitTestResult.Pass(
						"Only matching transfers refine phase and only the active role owns errors")
					: UnitTestResult.Fail(
						$"Session projection ownership drifted: matching="
						+ $"{matchingOnly},unmatchedPhase={unmatched.SyncPhase},"
						+ $"matchedPhase={matched.SyncPhase},host={host.State}/"
						+ $"{host.LastError},client={client.State}/{client.LastError},"
						+ $"hostFailure={hostFailure.LastError},"
						+ $"clientFailure={clientFailure.LastError}");
			}

			private static MethodInfo IteratorMoveNext(string methodName)
				=> IteratorMoveNext(typeof(GameClient), methodName);

		private static MethodInfo IteratorMoveNext(
			System.Type owner, string methodName)
		{
			MethodInfo iterator = AccessTools.Method(owner, methodName);
			var attribute = iterator?
				.GetCustomAttribute<IteratorStateMachineAttribute>();
			return AccessTools.Method(attribute?.StateMachineType, "MoveNext");
		}
	}
}
