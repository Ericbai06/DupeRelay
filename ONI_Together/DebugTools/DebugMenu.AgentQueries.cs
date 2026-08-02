#if DEBUG
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using ONI_Together.DebugTools.AgentControl;
using ONI_Together.Multiplayer.Common.Control;

namespace ONI_Together.DebugTools
{
	internal static class AgentControlQueries
	{
		internal static readonly IReadOnlyList<string> Names = new[]
		{
			"integration_status", "session", "replay",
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
				"session" => Session(request),
				"replay" => Replay(request),
				_ => Fail(request, "unsupported_op", $"Unknown query '{name}'."),
			};
		}

		private static AgentControlResponse Session(AgentControlRequest request)
		{
			if (!DebugRuntimeDependencies.TryGetQueryPort(out IReadOnlyQueryPort queryPort))
				return Unavailable(request);
			SessionStatus status = queryPort.GetSessionStatus();
			return AgentControlResponse.Ok(request.Id, request.Operation, new JObject
			{
				["availability"] = status.Availability.ToString(),
				["canonicalGeneration"] = status.CanonicalGeneration.HasValue
					? new JValue(status.CanonicalGeneration.Value.Value)
					: JValue.CreateNull(),
				["connectionGeneration"] = status.ConnectionGeneration.HasValue
					? new JValue(status.ConnectionGeneration.Value.Value)
					: JValue.CreateNull(),
				["detail"] = status.Detail,
			});
		}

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
				"Typed P13 debug query ingress is unavailable.");

		private static AgentControlResponse Fail(
			AgentControlRequest request, string code, string message)
			=> AgentControlResponse.Fail(
				request.Id,
				request.Operation,
				AgentControlError.NonRetryable(code, message));
	}
}
#endif
