#if DEBUG
using System;
using Newtonsoft.Json.Linq;
using ONI_Together.Diagnostics;
using ONI_Together.DebugTools.AgentControl;
using ONI_Together.DebugTools.AgentControl.Actions;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport.Steamworks;
using Steamworks;

namespace ONI_Together.DebugTools
{
	internal static class AgentSessionOperationState
	{
		private static readonly object Gate = new object();
		private static bool _pending;
		private static string _detail = string.Empty;
		private static string _error = string.Empty;

		internal static void Begin(string detail)
		{
			lock (Gate)
			{
				_pending = true;
				_detail = detail ?? string.Empty;
				_error = string.Empty;
			}
		}

		internal static void Complete(string detail)
		{
			lock (Gate)
			{
				_pending = false;
				_detail = detail ?? string.Empty;
				_error = string.Empty;
			}
		}

		internal static void Fail(string detail)
		{
			lock (Gate)
			{
				_pending = false;
				_detail = string.Empty;
				_error = string.IsNullOrWhiteSpace(detail)
					? "Steam session operation failed."
					: detail;
			}
		}

		internal static void Cancel()
		{
			lock (Gate)
			{
				_pending = false;
				_detail = string.Empty;
				_error = string.Empty;
			}
		}

		internal static void Read(
			out bool pending, out string detail, out string error)
		{
			lock (Gate)
			{
				pending = _pending;
				detail = _detail;
				error = _error;
			}
		}
	}

	public partial class DebugMenu
	{
		private static SessionActivationOutcome BeginHostSession(
			AgentControlRequest request,
			JObject arguments,
			ISessionActivationPort activation)
		{
			RequireHostFields(arguments, out string error);
			if (!AgentActionArgs.TryString(
					arguments, "bindAddress", out string bindAddress, out error)
				|| !TryPort(arguments, "port", out ushort port, out error)
				|| !AgentActionArgs.TryString(
					arguments, "transport", out string transport, out error))
				throw new ArgumentException(error);
			if (!TryTransport(transport, out SessionTransportKind transportKind))
				throw new ArgumentException(
					"args.transport must be either 'lan' or 'steam'.");
			string artifactId = ReadOptionalString(arguments, "artifactId", out error);
			if (error != string.Empty)
				throw new ArgumentException(error);
			if (transportKind == SessionTransportKind.Steam
				&& string.IsNullOrWhiteSpace(artifactId))
				throw new ArgumentException(
					"args.artifactId is required when args.transport is 'steam'.");
			LobbySessionPassword lobbyPassword =
				ReadLobbyPassword(arguments, out error);
			if (error != string.Empty)
				throw new ArgumentException(error);
			AgentSessionOperationState.Cancel();
			var requestValue = new HostActivationRequest(
				bindAddress, port, transportKind, lobbyPassword);
			if (transportKind == SessionTransportKind.Steam)
				return BeginSteamHost(artifactId, requestValue);
			if (string.IsNullOrWhiteSpace(artifactId))
				return activation.TryBeginHost(requestValue);
			return LoadHostSave(artifactId, requestValue);
		}

		private static SessionActivationOutcome BeginClientSession(
			AgentControlRequest request,
			JObject arguments,
			ISessionActivationPort activation)
		{
			if (!AgentActionArgs.TryString(
					arguments, "transport", out string transport, out string error))
				throw new ArgumentException(error);
			if (!TryTransport(transport, out SessionTransportKind transportKind))
				throw new ArgumentException(
					"args.transport must be either 'lan' or 'steam'.");
			if (transportKind == SessionTransportKind.Steam)
			{
				AgentSessionOperationState.Cancel();
				return BeginSteamClient(arguments);
			}
			if (!AgentActionArgs.RequireExact(
					arguments, out error, "transport", "hostAddress", "port")
				&& !AgentActionArgs.RequireExact(
					arguments, out error,
					"transport", "hostAddress", "port", "lobbyPassword"))
				throw new ArgumentException(error);
			if (!AgentActionArgs.TryString(
					arguments, "hostAddress", out string hostAddress, out error)
				|| !TryPort(arguments, "port", out ushort port, out error))
				throw new ArgumentException(error);
			LobbySessionPassword lobbyPassword =
				ReadLobbyPassword(arguments, out error);
			if (error != string.Empty)
				throw new ArgumentException(error);
			AgentSessionOperationState.Cancel();
			return activation.TryBeginClient(new ClientActivationRequest(
				hostAddress, port, lobbyPassword));
		}

		private static SessionActivationOutcome TerminateSession(
			AgentControlRequest request,
			JObject arguments,
			ISessionActivationPort activation)
		{
			if (!AgentActionArgs.RequireExact(arguments, out string error))
				throw new ArgumentException(error);
			AgentSessionOperationState.Cancel();
			if (SteamLobby.InLobby || SteamLobby.HasPendingJoin)
				SteamLobby.LeaveLobby();
			return activation.TryTerminate();
		}

		private static SessionActivationOutcome LoadHostSave(
			string artifactId, HostActivationRequest request)
		{
			if (!MultiplayerRuntimeBootstrap.TryLoadHostSave(
					artifactId, request, out SessionActivationOutcome outcome))
				throw new InvalidOperationException(
					"Typed host save-load port is unavailable.");
			return outcome;
		}

		private static SessionActivationOutcome BeginSteamHost(
			string artifactId, HostActivationRequest request)
		{
			AgentSessionOperationState.Begin(
				"Steam lobby creation is pending before host save loading.");
			// Same reason as the lobby dialog: the host activation only runs
			// from Steam's callback, and a reader polling query.session in
			// between would otherwise be handed the previous attempt's verdict
			// as this one's.
			MultiplayerRuntimeBootstrap.NoteSessionAttemptStarting();
			SteamLobby.Initialize();
			SteamLobby.CreateLobby(
				virtualPort: request.Port,
				requiresPassword: request.LobbyPassword.IsRequired,
				isPrivate: request.IsPrivateLobby,
				onSuccess: () => CompleteSteamHost(artifactId, request),
				onError: AgentSessionOperationState.Fail);
			return new SessionActivationOutcome(
				SessionActivationOutcomeCode.AwaitingSteamLobby,
				SessionState.HostArming,
				"Steam lobby creation is pending.");
		}

		private static void CompleteSteamHost(
			string artifactId, HostActivationRequest request)
		{
			try
			{
				SessionActivationOutcome outcome = string.IsNullOrWhiteSpace(artifactId)
					? throw new InvalidOperationException(
						"Steam host requires artifactId for CLI save loading.")
					: LoadHostSave(artifactId, request);
				if (outcome.Code == SessionActivationOutcomeCode.Rejected)
				{
					SteamLobby.LeaveLobby();
					AgentSessionOperationState.Fail(outcome.Detail);
					return;
				}
				AgentSessionOperationState.Complete(outcome.Detail);
			}
			catch (Exception error)
			{
				SteamLobby.LeaveLobby();
				AgentSessionOperationState.Fail(error.Message);
			}
		}

		private static SessionActivationOutcome BeginSteamClient(JObject arguments)
		{
			if (!AgentActionArgs.RequireExact(
					arguments, out string error, "transport", "lobbyCode")
				&& !AgentActionArgs.RequireExact(
					arguments, out error, "transport", "lobbyCode", "lobbyPassword"))
				throw new ArgumentException(error);
			if (!AgentActionArgs.TryString(
					arguments, "lobbyCode", out string lobbyCode, out error)
				|| !ulong.TryParse(lobbyCode, out ulong lobbyId)
				|| lobbyId == 0)
				throw new ArgumentException(
					"args.lobbyCode must be a positive Steam lobby id.");
			LobbySessionPassword lobbyPassword =
				ReadLobbyPassword(arguments, out error);
			if (error != string.Empty)
				throw new ArgumentException(error);
			AgentSessionOperationState.Begin(
				"Steam lobby join is pending before client activation.");
			MultiplayerRuntimeBootstrap.NoteSessionAttemptStarting();
			SteamLobby.Initialize();
			if (!SteamLobby.TryJoinLobby(
					new CSteamID(lobbyId),
					_ => CompleteSteamClient(lobbyPassword),
					AgentSessionOperationState.Fail))
			{
				AgentSessionOperationState.Fail("Steam lobby join did not start.");
			}
			return new SessionActivationOutcome(
				SessionActivationOutcomeCode.AwaitingSteamLobby,
				SessionState.ClientJoining,
				"Steam lobby join is pending.");
		}

		private static void CompleteSteamClient(LobbySessionPassword lobbyPassword)
		{
			try
			{
				if (!DebugRuntimeDependencies.TryGetSessionActivation(
						out ISessionActivationPort activation))
					throw new InvalidOperationException(
						"Typed session activation port is unavailable.");
				// The lobby's own advertisement, logged before the hello goes
				// out: it is the only warning a joiner gets that it is about to
				// offer a password the lobby does not want, or none where one is
				// wanted. It decides nothing -- the host still refuses.
				ProductionLog.Log(
					"[lobby] steam lobby advertises hasPassword="
					+ SteamLobby.LobbyRequiresPassword(SteamLobby.CurrentLobby)
					+ "; this joiner offers a password="
					+ lobbyPassword.IsRequired + ".");
				SessionActivationOutcome outcome = activation.TryBeginClient(
					new ClientActivationRequest(
						SteamLobby.CurrentHostPlatformId, lobbyPassword));
				if (outcome.Code == SessionActivationOutcomeCode.Rejected)
				{
					AgentSessionOperationState.Fail(outcome.Detail);
					return;
				}
				AgentSessionOperationState.Complete(outcome.Detail);
			}
			catch (Exception error)
			{
				AgentSessionOperationState.Fail(error.Message);
			}
		}

		private static void RequireHostFields(JObject arguments, out string error)
		{
			string[] allowed =
				{ "bindAddress", "port", "transport", "artifactId", "lobbyPassword" };
			if (arguments == null)
			{
				error = "args must be an object.";
				throw new ArgumentException(error);
			}
			foreach (JProperty property in arguments.Properties())
				if (Array.IndexOf(allowed, property.Name) < 0)
				{
					error = "args contains an unsupported field: " + property.Name;
					throw new ArgumentException(error);
				}
			foreach (string field in new[] { "bindAddress", "port", "transport" })
				if (arguments[field] == null)
				{
					error = "args is missing required field: " + field + ".";
					throw new ArgumentException(error);
				}
			error = string.Empty;
		}

		/// <summary>
		/// The stated lobby password, which is the empty one when the caller
		/// named none.
		/// </summary>
		/// <remarks>
		/// Absent is not a third case. A request that omits the field is a
		/// request offering the empty password, and the host compares it like
		/// any other -- an open lobby matches it, a protected one refuses it.
		/// There is deliberately no path from "no field" to "no check".
		/// </remarks>
		private static LobbySessionPassword ReadLobbyPassword(
			JObject arguments, out string error)
		{
			error = string.Empty;
			if (arguments?["lobbyPassword"] == null)
				return LobbySessionPassword.Open;
			if (!AgentActionArgs.TryString(
					arguments, "lobbyPassword", out string secret, out error))
				return LobbySessionPassword.Open;
			if (secret.Length > LobbySessionPassword.MaximumLength)
			{
				error = "args.lobbyPassword must not exceed "
					+ LobbySessionPassword.MaximumLength + " characters.";
				return LobbySessionPassword.Open;
			}
			return new LobbySessionPassword(secret);
		}

		private static string ReadOptionalString(
			JObject arguments, string name, out string error)
		{
			if (arguments[name] == null)
			{
				error = string.Empty;
				return string.Empty;
			}
		if (!AgentActionArgs.TryString(arguments, name, out string value, out error))
			return string.Empty;
		if (string.IsNullOrWhiteSpace(value))
		{
			error = "args." + name + " must not be empty.";
			return string.Empty;
		}
		error = string.Empty;
		return value.Trim();
		}

		private static bool TryTransport(
			string value, out SessionTransportKind transport)
		{
			transport = value switch
			{
				"lan" => SessionTransportKind.Lan,
				"steam" => SessionTransportKind.Steam,
				_ => (SessionTransportKind)0,
			};
			return transport != 0;
		}
	}
}
#endif
