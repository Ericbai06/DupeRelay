#if DEBUG
using System;
using System.Globalization;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using ONI_Together.DebugTools.AgentControl;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport.Steamworks;

namespace ONI_Together.DebugTools
{
	internal static class AgentControlQueries
	{
		internal static readonly IReadOnlyList<string> Names = new[]
		{
			"integration_status", "save_artifacts", "session", "replay",
			"state_hash_seals",
		};

		internal static AgentControlResponse Execute(
			AgentControlRequest request, string name, JObject args)
		{
			if (args == null || args.HasValues)
				return Fail(
					request,
					"invalid_selector",
					$"{name} does not accept parameters.");
			return name switch
			{
				"save_artifacts" => SaveArtifacts(request),
				"session" => Session(request),
				"replay" => Replay(request),
				"state_hash_seals" => StateHashSeals(request),
				_ => Fail(request, "unsupported_op", $"Unknown query '{name}'."),
			};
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
			AgentSessionOperationState.Read(
				out bool pending, out string pendingDetail, out string error);
			string transportFaultCause = runtime.ClientTransportFaultCause?.ToString();
			string transportFaultDetail = transportFaultCause == null
				? null
				: "client transport fault: " + transportFaultCause
					+ (string.IsNullOrWhiteSpace(runtime.ClientTransportFaultDetail)
						? string.Empty
						: ": " + runtime.ClientTransportFaultDetail);
			string detail = string.IsNullOrWhiteSpace(error)
				? (transportFaultDetail ?? status.Detail)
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
					|| runtime.ClientTransportFaultCause.HasValue,
				["lastError"] = string.IsNullOrWhiteSpace(error)
					? transportFaultDetail == null
						? JValue.CreateNull()
						: new JValue(transportFaultDetail)
					: new JValue(error),
				["teardownComplete"] = status.State is
					SessionState.Idle or SessionState.Terminated,
				["detail"] = detail,
			});
		}

		/// <summary>
		/// The recent per-tick state-hash seals, per contributor.
		/// </summary>
		/// <remarks>
		/// Read this on both machines after a desync and diff the two at the
		/// same tick. The wire only carries the combined digest, so this is the
		/// only way to say which of the four contributors actually diverged --
		/// and they point at four unrelated causes.
		/// </remarks>
		private static AgentControlResponse StateHashSeals(
			AgentControlRequest request)
		{
			// Digests are truncated: a full response of 1024 seals at 5 full
			// hex digests each would blow the 1MB response cap, and 16 hex
			// characters is far more than enough to tell two digests apart.
			const int DigestPrefix = 16;
			var seals = new JArray();
			foreach (StateHashSeal seal in StateHashCollector.CaptureRecentSeals())
			{
				var contributors = new JObject();
				foreach (StateHashEntry entry in seal.Entries)
					contributors[entry.ContributorId] =
						entry.Digest.ToHex().Substring(0, DigestPrefix);
				var observations = new JObject();
				foreach (StateHashEntry entry in seal.Observations)
					observations[entry.ContributorId] =
						entry.Digest.ToHex().Substring(0, DigestPrefix);
				seals.Add(new JObject
				{
					["tick"] = seal.Tick,
					["lastExecutedSequence"] = seal.LastExecutedSequence,
					["combined"] = seal.CombinedDigest.ToHex()
						.Substring(0, DigestPrefix),
					["contributors"] = contributors,
					["observations"] = observations,
				});
			}
			return AgentControlResponse.Ok(request.Id, request.Operation, new JObject
			{
				["count"] = seals.Count,
				["seals"] = seals,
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
