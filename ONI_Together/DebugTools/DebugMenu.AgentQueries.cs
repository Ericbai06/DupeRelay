#if DEBUG
using System;
using System.Globalization;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using ONI_Together.DebugTools.AgentControl;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport.Steamworks;
using UnityEngine;

namespace ONI_Together.DebugTools
{
	internal static class AgentControlQueries
	{
		internal static readonly IReadOnlyList<string> Names = new[]
		{
			"integration_status", "save_artifacts", "session", "replay",
			"state_hash_seals", "proposal_refusals", "tool_targets", "cell_samples",
			"bucket_layout", "bucket_snapshots", "grid_cells", "desync_capture",
			"world_speed", "minion_census",
		};

		internal static AgentControlResponse Execute(
			AgentControlRequest request, string name, JObject args)
		{
			if (name == "tool_targets")
				return AgentToolTargetQuery.Execute(request, args);
			// The per-band movable-mass census and the cells that carry most of
			// it, recorded inside the same seal as cell_samples. Separate for
			// the same reason: sixteen bands of eight named cells is about 5 KB
			// a seal, and that response has about 30 KB of headroom in total
			// against a cap the CLI enforces by refusing the whole response.
			//
			// It takes an optional `band` selector, which is why it is routed
			// ahead of the no-parameter guard below: dumping one band's solid
			// cells is what names the cell the band totals can only localise,
			// and dumping all sixteen would be about 900 KB against a 768 KiB
			// budget.
			if (name == "grid_cells")
				return AgentGridCellCensus.Read(request, args);
			if (args == null || args.HasValues)
				return Fail(
					request,
					"invalid_selector",
					$"{name} does not accept parameters.");
			return name switch
			{
				"save_artifacts" => SaveArtifacts(request),
				"session" => Session(request),
				"world_speed" => WorldSpeed(request),
				"minion_census" => AgentControlResponse.Ok(
					request.Id, request.Operation, AgentDesyncState.CaptureMinions()),
				"replay" => Replay(request),
				"state_hash_seals" => StateHashSeals(request),
				"proposal_refusals" => ProposalRefusals(request),
				"cell_samples" => AgentCellSampleWatch.Read(request),
				"desync_capture" => AgentControlResponse.Ok(
					request.Id, request.Operation, AgentDesyncCapture.Status()),
				"bucket_layout" => AgentBucketLayoutQuery.Execute(request),
				// The canonical, seal-aligned snapshots. Separate from
				// cell_samples because they are the one part of that capture
				// whose size no declared constant bounds, and while they rode
				// it the whole response was refused above 1 MiB -- taking the
				// acceptance reading with it.
				"bucket_snapshots" =>
					AgentBucketLayoutQuery.ReadCanonicalSnapshots(request),
				_ => Fail(request, "unsupported_op", $"Unknown query '{name}'."),
			};
		}

		private static AgentControlResponse WorldSpeed(AgentControlRequest request)
		{
			SpeedControlScreen screen = SpeedControlScreen.Instance;
			if (screen == null)
				return Unavailable(request);
			return AgentControlResponse.Ok(request.Id, request.Operation, new JObject
			{
				["paused"] = screen.IsPaused,
				["canonicalPaused"] = Multiplayer.GameBridge.Native.Simulation.CanonicalGameplayPause.IsPaused,
				["speed"] = screen.GetSpeed(),
				["timeScale"] = Time.timeScale,
			});
		}

		private static AgentControlResponse Session(AgentControlRequest request)
		{
			if (!MultiplayerRuntimeBootstrap.TryReadSessionActivation(
					out ISessionActivationPort activation)
				|| !MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
					out RuntimeSessionStatus runtime)
				|| runtime == null)
				return Unavailable(request);
			SessionActivationStatus status = activation.Read();
			SessionLoadingProgressSnapshot loading = SessionLoadingProgress.Read();
			AgentSessionOperationState.Read(
				out bool pending, out string pendingDetail, out string error);
			string transportFaultCause = runtime.ClientTransportFaultCause?.ToString();
			string transportFaultDetail = transportFaultCause == null
				? null
				: "client transport fault: " + transportFaultCause
					+ (string.IsNullOrWhiteSpace(runtime.ClientTransportFaultDetail)
						? string.Empty
						: ": " + runtime.ClientTransportFaultDetail);
			// The port's own verdict on the last attempt, which outlives the
			// state it failed from: a refused join hands the port back to Idle
			// so the next attempt is not poisoned, and a reader that inferred
			// failure from a terminal state name would otherwise see nothing
			// and wait out its own timeout.
			string lastFailure = status.LastFailure;
			string lastError = string.IsNullOrWhiteSpace(error)
				? transportFaultDetail ?? lastFailure
				: error;
			string detail = string.IsNullOrWhiteSpace(error)
				? (transportFaultDetail ?? lastFailure ?? status.Detail)
				: error;
			return AgentControlResponse.Ok(request.Id, request.Operation, new JObject
			{
				["availability"] = "Available",
				["activationState"] = status.State.ToString(),
				["state"] = status.State.ToString(),
				["inSession"] = runtime.IsRoleBound,
				["role"] = RoleName(runtime),
				["transport"] = TransportName(status.Transport),
				["lobbyCode"] = CurrentLobbyCode(),
				// Whether this session's lobby is password protected -- never
				// what the password is. It reports the session the owner is
				// actually running, so a host can confirm the lobby it opened
				// is the one it meant to open.
				["lobbyPasswordRequired"] = status.LobbyPasswordRequired.HasValue
					? new JValue(status.LobbyPasswordRequired.Value)
					: JValue.CreateNull(),
				["worldLoadPhase"] = runtime.WorldLoad.Phase.ToString(),
				["loadingStage"] = loading.Stage.ToString(),
				["loadingElapsedSeconds"] = loading.ElapsedSeconds,
				["loadingStageElapsedSeconds"] = loading.StageElapsedSeconds,
				["loadingCompletedBytes"] = loading.CompletedBytes.HasValue
					? new JValue(loading.CompletedBytes.Value) : JValue.CreateNull(),
				["loadingTotalBytes"] = loading.TotalBytes.HasValue
					? new JValue(loading.TotalBytes.Value) : JValue.CreateNull(),
				// Moves while the joiner waits for the live bucket graph, which
				// is the one stretch of a join where nothing else on this
				// object changes. A poller that sees this advancing knows the
				// joiner is working; one that sees it frozen knows it is not.
				["worldLoadSettle"] = runtime.WorldLoadSettle == null
					? JValue.CreateNull()
					: new JValue(runtime.WorldLoadSettle),
				["canonicalGeneration"] = NumberOrNull(
					runtime.WorldLoad.CanonicalGeneration),
				["clientCanonicalGeneration"] = NumberOrNull(
					runtime.ClientCanonicalGeneration),
				["connectionGeneration"] = NumberOrNull(
					runtime.ClientConnectionGeneration),
				["clientEpochState"] = runtime.ClientEpoch?.ToString(),
				["clientTerminal"] = runtime.IsClientTerminal,
				["clientTransportFaultCause"] = transportFaultCause == null
					? JValue.CreateNull()
					: new JValue(transportFaultCause),
				["clientTransportState"] = runtime.ClientTransportState == null
					? JValue.CreateNull()
					: new JValue(runtime.ClientTransportState),
				["clientTransportEndReason"] =
					runtime.ClientTransportEndReason.HasValue
						? new JValue(runtime.ClientTransportEndReason.Value)
						: JValue.CreateNull(),
				["clientTransportEndDebug"] = runtime.ClientTransportEndDebug == null
					? JValue.CreateNull()
					: new JValue(runtime.ClientTransportEndDebug),
				["clientTransportConnectionDescription"] =
					runtime.ClientTransportConnectionDescription == null
						? JValue.CreateNull()
						: new JValue(
							runtime.ClientTransportConnectionDescription),
				["isLive"] = runtime.IsLive,
				["pending"] = pending,
				["pendingDetail"] = pendingDetail,
				["failed"] = !string.IsNullOrWhiteSpace(error)
					|| !string.IsNullOrWhiteSpace(lastFailure)
					|| runtime.ClientTransportFaultCause.HasValue,
				["lastError"] = lastError == null
					? JValue.CreateNull()
					: new JValue(lastError),
				["teardownComplete"] = status.State is
					SessionState.Idle or SessionState.Terminated,
				// Lockstep health, and the only fields that separate "this peer
				// is keeping up" from "this peer has been cut off for minutes".
				// Everything else on this status held perfectly still through
				// nine minutes of exactly that.
				["clientTicksBehindAuthority"] =
					runtime.ClientTicksBehindAuthority.HasValue
						? new JValue(runtime.ClientTicksBehindAuthority.Value)
						: JValue.CreateNull(),
				["msSinceAuthorityFrame"] =
					runtime.MillisecondsSinceAuthorityFrame.HasValue
						? new JValue(runtime.MillisecondsSinceAuthorityFrame.Value)
						: JValue.CreateNull(),
				["peerWorstTicksBehind"] =
					runtime.PeerWorstTicksBehind.HasValue
						? new JValue(runtime.PeerWorstTicksBehind.Value)
						: JValue.CreateNull(),
				["detail"] = detail,
			});
		}

		/// <summary>
		/// The recent per-tick state-hash seals, per contributor, for one
		/// canonical generation.
		/// </summary>
		/// <remarks>
		/// Read this on both machines after a desync and diff the two at the
		/// same tick. The wire only carries the combined digest, so this is the
		/// only way to say which of the four contributors actually diverged --
		/// and they point at four unrelated causes.
		///
		/// Every seal states its canonical generation, and the retained set is
		/// always one generation's. A comparison that ignores the generation
		/// would be comparing tick numbers that restart at 1 on every rehost:
		/// that is what produced a false desync during acceptance, with a host
		/// holding 563 entries whose generation boundary showed up only as a
		/// tick number that decreased at index 535.
		/// </remarks>
		private static AgentControlResponse StateHashSeals(
			AgentControlRequest request)
		{
			// Digests are truncated: a full response of 1024 seals at 5 full
			// hex digests each would blow the 1MB response cap, and 16 hex
			// characters is far more than enough to tell two digests apart.
			const int DigestPrefix = 16;
			// Observations are truncated harder, because there are now
			// fifteen of them per seal against eight contributors: one
			// registration cursor, one per seeded draw window, and one draw
			// count vector. Measured on a captured host/client pair, a seal was
			// 548 bytes with a single observation, and the 1024-seal ring
			// therefore spent 0.54 MiB of the 1 MiB the control CLI accepts.
			// Thirteen more entries at this width costs 260 bytes per seal and
			// lands the full ring at about 0.79 MiB; at the contributors' 16
			// they would land it at 0.89 MiB, which is not enough room to add
			// anything else later.
			//
			// The draw counts are one entry and not thirteen for that same
			// reason: after the windows there were 96 bytes per seal left in
			// this channel and thirteen more entries would have cost 247. The
			// measurement is still per window -- the payload is the whole
			// vector -- and only its rendering is one digest.
			//
			// What 8 hex characters buy: 32 bits against at most 15 entries
			// across 1024 compared seals, so the chance of a real difference
			// hiding behind a matching prefix anywhere in a whole capture is
			// about three in a million. The contributors keep 16 because they
			// are what a desync verdict is attributed to.
			const int ObservationDigestPrefix = 8;
			var seals = new JArray();
			foreach (StateHashSeal seal in StateHashCollector.CaptureRecentSeals())
			{
				// Restated on every seal, not only at the top: a consumer that
				// merges two captures must still be unable to put two
				// generations' ticks in one series.

				var contributors = new JObject();
				foreach (StateHashEntry entry in seal.Entries)
					contributors[entry.ContributorId] =
						entry.Digest.ToHex().Substring(0, DigestPrefix);
				var observations = new JObject();
				foreach (StateHashEntry entry in seal.Observations)
					observations[entry.ContributorId] =
						entry.Digest.ToHex().Substring(0, ObservationDigestPrefix);
				seals.Add(new JObject
				{
					["canonicalGeneration"] = seal.CanonicalGeneration.Value,
					["tick"] = seal.Tick,
					["lastExecutedSequence"] = seal.LastExecutedSequence,
					// The fourth and last part of a seal's key. Generation,
					// tick and executed sequence are not unique on their own:
					// a generation's first tick is sealed both before it runs
					// (the pre-CUT hash) and after (the completion hash), and
					// live captures from generations 2 and 5 carried both under
					// tick 1 / sequence 1 with different combined digests. A
					// comparator keying on (canonicalGeneration, tick,
					// lastExecutedSequence) alone silently dropped one of the
					// pair; keying on this as well cannot.
					["phase"] = seal.Phase.ToString(),
					["combined"] = seal.CombinedDigest.ToHex()
						.Substring(0, DigestPrefix),
					["contributors"] = contributors,
					["observations"] = observations,
				});
			}
			CanonicalEpochGeneration? generation =
				StateHashCollector.RecentSealGeneration;
			return AgentControlResponse.Ok(request.Id, request.Operation, new JObject
			{
				["canonicalGeneration"] = generation.HasValue
					? new JValue(generation.Value.Value)
					: JValue.CreateNull(),
				["count"] = seals.Count,
				["seals"] = seals,
			});
		}

		/// <summary>
		/// The refusals this machine's own proposals came back with.
		/// </summary>
		/// <remarks>
		/// A refused proposal is answered, not lost. The authority's reason
		/// already reached this machine and was logged here; before this query
		/// existed, the only reader that could act on it was a human tailing
		/// Player.log, so the bridge that submitted the proposal kept waiting
		/// for an execution that would never come and eventually called it a
		/// timeout -- reporting silence about a question that had a definite
		/// answer.
		///
		/// Correlate on <c>causalKey</c>: the submitter minted it, the refusal
		/// carries it back verbatim, and <c>action.*</c> returns it on the
		/// queued receipt. <c>proposalId</c> names the frozen registration and
		/// is shared by every submission of that action, so it cannot tell two
		/// of them apart.
		/// </remarks>
		private static AgentControlResponse ProposalRefusals(
			AgentControlRequest request)
		{
			var refusals = new JArray();
			foreach (ProposalRefusalRecord record in
				ProposalRefusalLedger.CaptureRecent())
				refusals.Add(new JObject
				{
					["ordinal"] = record.Ordinal,
					["proposalId"] = record.ProposalId,
					["causalKey"] = record.CausalKey,
					["reason"] = record.Reason,
				});
			return AgentControlResponse.Ok(request.Id, request.Operation, new JObject
			{
				["count"] = refusals.Count,
				["refusals"] = refusals,
			});
		}

		private static AgentControlResponse SaveArtifacts(
			AgentControlRequest request)
		{
			if (!MultiplayerRuntimeBootstrap.TryReadSaveArtifactCatalog(
					out ISaveArtifactCatalogPort catalog)
				|| catalog == null)
				return Unavailable(request);
			var artifacts = new JArray();
			foreach (SaveArtifactSummary artifact in catalog.ListHostableArtifacts())
				artifacts.Add(new JObject
				{
					["artifactId"] = artifact.ArtifactId,
					["displayName"] = artifact.DisplayName,
					["cycle"] = artifact.Cycle,
					["lastWriteTimeUtc"] = artifact.LastWriteTimeUtc
						.ToUniversalTime()
						.ToString("O", CultureInfo.InvariantCulture),
					["dlcMarker"] = artifact.DlcMarker,
				});
			return AgentControlResponse.Ok(request.Id, request.Operation, new JObject
			{
				["artifacts"] = artifacts,
			});
		}

		private static string RoleName(RuntimeSessionStatus runtime)
			=> runtime.Role.HasValue
				? runtime.Role.Value.ToString().ToLowerInvariant()
				: null;

		private static string TransportName(SessionTransportKind? transport)
			=> transport.HasValue
				? transport.Value.ToString().ToLowerInvariant()
				: null;

		private static JToken CurrentLobbyCode()
			=> SteamLobby.InLobby
				? new JValue(SteamLobby.CurrentLobby.m_SteamID.ToString(
					CultureInfo.InvariantCulture))
				: JValue.CreateNull();

		private static JToken NumberOrNull(long? value)
			=> value.HasValue ? new JValue(value.Value) : JValue.CreateNull();

		private static AgentControlResponse Replay(AgentControlRequest request)
		{
			if (!DebugRuntimeDependencies.TryGetQueryPort(out IReadOnlyQueryPort queryPort))
				return Unavailable(request);
			ReplayStatus status = queryPort.GetReplayStatus();
			return AgentControlResponse.Ok(request.Id, request.Operation, new JObject
			{
				["availability"] = status.Availability.ToString(),
				["canonicalGeneration"] = status.CanonicalGeneration.HasValue
					? new JValue(status.CanonicalGeneration.Value.Value)
					: JValue.CreateNull(),
				["lastAppliedTick"] = status.LastAppliedTick,
				["lastExecutedSequence"] = status.LastExecutedSequence,
				["stateHash"] = status.StateHash == null
					? JValue.CreateNull()
					: new JValue(status.StateHash.ToHex()),
				["detail"] = status.Detail,
			});
		}

		private static AgentControlResponse Unavailable(AgentControlRequest request)
			=> Fail(
				request,
				"runtime_unavailable",
				"Typed  debug query ingress is unavailable.");

		private static AgentControlResponse Fail(
			AgentControlRequest request, string code, string message)
			=> AgentControlResponse.Fail(
				request.Id,
				request.Operation,
				AgentControlError.NonRetryable(code, message));
	}
}
#endif
