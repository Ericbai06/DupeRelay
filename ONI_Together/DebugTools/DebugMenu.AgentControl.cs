#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using ONI_Together.DebugTools.AgentControl;
using ONI_Together.DebugTools.AgentControl.Actions;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.Integration.Runtime;
using UnityEngine;

namespace ONI_Together.DebugTools
{
	public partial class DebugMenu
	{
		private const float AgentControlPollInterval = 0.25f;
		private AgentControlMailbox _agentControlMailbox;
		private float _nextAgentControlPollAt;
		private bool _agentControlProbeLogged;

		private void PollAgentControl()
		{
			if (!_agentControlProbeLogged)
			{
				_agentControlProbeLogged = true;
				Debug.Log("[U8-probe] DebugMenu.Update reached AgentControl poll.");
			}
			if (Time.unscaledTime < _nextAgentControlPollAt)
				return;
			_nextAgentControlPollAt = Time.unscaledTime + AgentControlPollInterval;
			_agentControlMailbox ??= CreateAgentControlMailbox();
			_agentControlMailbox.Poll();
		}

		private AgentControlMailbox CreateAgentControlMailbox()
		{
			string root = Path.Combine(
				Application.persistentDataPath, "ONI_Together", "AgentBridge", "v1");
			Debug.Log("[U8-probe] AgentControl mailbox root=" + root);
			var providers = new DebugMenuAgentControlProviders();
			return new AgentControlMailbox(
				root,
				artifacts => new AgentControlOperations(
					new AgentControlProviderSet
					{
						Queries = providers,
						Actions = providers,
						Screenshots = providers,
					},
					artifacts));
		}

		private static AgentControlResponse QueryAgentControl(
			AgentControlRequest request, string name, JObject arguments)
		{
			if (name != "integration_status")
				return AgentControlQueries.Execute(request, name, arguments);
			if (arguments.Properties().Any())
			{
				return AgentControlFailure(
					request,
					"invalid_selector",
					"integration_status does not accept parameters.");
			}
			return IntegrationStatusQuery(request);
		}

		private static AgentControlResponse CaptureAgentControlScreenshot(
			AgentControlRequest request,
			string artifactPath,
			string artifactRelativePath)
		{
			MethodInfo capture = ResolveScreenshotMethod();
			if (capture == null)
			{
				return AgentControlFailure(
					request,
					"screenshot_unavailable",
					"Unity ScreenCapture API is unavailable.");
			}
			Texture2D texture = capture.Invoke(null, null) as Texture2D;
			if (texture == null)
			{
				return AgentControlFailure(
					request,
					"execution_failed",
					"Unity returned no screenshot texture.");
			}
			try
			{
				File.WriteAllBytes(artifactPath, texture.EncodeToPNG());
				return AgentControlResponse.Ok(request.Id, request.Operation, new JObject
				{
					["state"] = "captured",
					["artifact"] = artifactRelativePath,
					["bytes"] = new FileInfo(artifactPath).Length,
				});
			}
			finally
			{
				UnityEngine.Object.Destroy(texture);
			}
		}

		private static MethodInfo ResolveScreenshotMethod()
		{
			Type type = Type.GetType(
				"UnityEngine.ScreenCapture, UnityEngine.ScreenCaptureModule",
				throwOnError: false);
			return type?.GetMethod(
				"CaptureScreenshotAsTexture",
				BindingFlags.Public | BindingFlags.Static,
				binder: null,
				types: Type.EmptyTypes,
				modifiers: null);
		}

		private static AgentControlResponse AgentControlFailure(
			AgentControlRequest request, string code, string message)
			=> AgentControlResponse.Fail(
				request.Id,
				request.Operation,
				AgentControlError.NonRetryable(code, message));

		/// <summary>
		/// Submits any catalogued typed action.
		/// </summary>
		/// <remarks>
		/// This used to be a single hand-written arm for <c>tool.build</c>.
		/// Every other entry the catalog declared -- <c>tool.cell_range</c>, the
		/// twelve player tools behind it -- was advertised by
		/// <c>op=capabilities</c> and answered with <c>unknown_action</c>: the
		/// registration and the dispatch were two separate lists and only one
		/// of them grew. There is one list now.
		/// </remarks>
		private static AgentControlResponse SubmitCatalogAction(
			AgentControlRequest request,
			AgentActionDescriptor descriptor,
			JObject arguments)
		{
			string causalKey = "agent-control." + descriptor.Name + ":" + request.Id;
			if (!AgentActionCatalog.TrySubmitIntent(
					descriptor.Name, arguments, causalKey, out string error))
			{
				return AgentControlFailure(request, "precondition_failed", error);
			}
			return AgentControlResponse.Ok(
				request.Id, request.Operation, new JObject
				{
					["correlation"] = request.Id,
					["proposalId"] = descriptor.ProposalId,
					["state"] = "queued",
					["scope"] = "intent_port",
				});
		}

		private static AgentControlResponse IntegrationStatusQuery(
			AgentControlRequest request)
		{
			DebugCommandOutcome status = GetIntegrationStatus();
			if (!status.Success
				&& status.Reason == "runtime-status-unavailable")
			{
				return AgentControlFailure(
					request,
					"runtime_unavailable",
					"Typed  runtime status is unavailable.");
			}
			return AgentControlResponse.Ok(request.Id, request.Operation, new JObject
			{
				["ready"] = status.Success,
				["status"] = status.Reason,
			});
		}

		private static AgentControlResponse ExecuteSessionAction(
			AgentControlRequest request, string name, JObject arguments)
		{
			if (!DebugRuntimeDependencies.TryGetSessionActivation(
					out ISessionActivationPort activation))
				return AgentControlFailure(
					request,
					"runtime_unavailable",
					"Typed  session activation port is unavailable.");
			try
			{
				SessionActivationOutcome outcome = name switch
				{
					"session.host" => BeginHostSession(request, arguments, activation),
					"session.join" => BeginClientSession(request, arguments, activation),
					"session.terminate" => TerminateSession(request, arguments, activation),
					_ => throw new InvalidOperationException(
						"Unknown session action '" + name + "'.")
				};
				return SessionOutcomeResponse(request, outcome);
			}
			catch (ArgumentException exception)
			{
				return AgentControlFailure(request, "invalid_args", exception.Message);
			}
			catch (InvalidOperationException exception)
			{
				return AgentControlFailure(
					request, "precondition_failed", exception.Message);
			}
		}

		private static AgentControlResponse SessionOutcomeResponse(
			AgentControlRequest request, SessionActivationOutcome outcome)
		{
			if (outcome == null)
				return AgentControlFailure(
					request, "precondition_failed", "Session activation returned no outcome.");
			bool accepted = outcome.Code is
				SessionActivationOutcomeCode.Applied
				or SessionActivationOutcomeCode.AwaitingNativeSpawn
				or SessionActivationOutcomeCode.AwaitingClientMaterial
				or SessionActivationOutcomeCode.AwaitingSteamLobby
				or SessionActivationOutcomeCode.Terminated;
			if (!accepted)
				return AgentControlFailure(
					request, "precondition_failed", outcome.Detail);
			return AgentControlResponse.Ok(request.Id, request.Operation,
				new JObject
				{
					["code"] = outcome.Code.ToString(),
					["state"] = outcome.State.ToString(),
					["detail"] = outcome.Detail,
				});
		}

		private static bool TryPort(
			JObject arguments, string name, out ushort value, out string error)
		{
			value = 0;
			if (arguments[name]?.Type != JTokenType.Integer)
				return AgentActionArgs.Fail(
					$"args.{name} must be an integer.", out error);
			long candidate = arguments[name].Value<long>();
			if (candidate <= 0 || candidate > ushort.MaxValue)
				return AgentActionArgs.Fail(
					$"args.{name} must be in the range 1..65535.", out error);
			value = (ushort)candidate;
			error = string.Empty;
			return true;
		}

		private static bool TryUnsignedLong(
			JObject arguments, string name, out ulong value, out string error)
		{
			value = 0;
			if (arguments[name]?.Type != JTokenType.Integer)
				return AgentActionArgs.Fail(
					$"args.{name} must be an integer.", out error);
			if (!ulong.TryParse(arguments[name].ToString(), out value) || value == 0)
				return AgentActionArgs.Fail(
					$"args.{name} must be a positive unsigned integer.", out error);
			error = string.Empty;
			return true;
		}

		private static bool TryNonNegativeLong(
			JObject arguments, string name, out long value, out string error)
		{
			value = 0;
			if (arguments[name]?.Type != JTokenType.Integer)
				return AgentActionArgs.Fail(
					$"args.{name} must be an integer.", out error);
			if (!long.TryParse(arguments[name].ToString(), out value) || value < 0)
				return AgentActionArgs.Fail(
					$"args.{name} must be a non-negative integer.", out error);
			error = string.Empty;
			return true;
		}

		private sealed class DebugMenuAgentControlProviders :
			IAgentControlQueryProvider,
			IAgentControlActionProvider,
			IAgentControlScreenshotProvider
		{
			public IReadOnlyList<string> QueryNames => AgentControlQueries.Names;
			public IReadOnlyList<string> ActionNames => AgentActionCatalog.Names
				.Concat(SessionActionNames).ToArray();
			private static readonly string[] SessionActionNames =
				{ "session.host", "session.join", "session.terminate",
				  "diagnostics.desync_report" };

			public AgentControlResponse Query(
				AgentControlRequest request, string name, JObject parameters)
				=> QueryAgentControl(request, name, parameters);

			public AgentControlResponse Capture(
				AgentControlRequest request,
				string artifactPath,
				string artifactRelativePath)
				=> CaptureAgentControlScreenshot(
					request, artifactPath, artifactRelativePath);

			public AgentControlResponse Execute(
				AgentControlRequest request, string name, JObject arguments)
			{
				if (AgentActionCatalog.TryDescribe(
						name, out AgentActionDescriptor descriptor))
					return SubmitCatalogAction(request, descriptor, arguments);
				// Writes the same bundle a desync writes. Exists so that path
				// is exercised on demand instead of first running during the
				// incident it is supposed to document.
				if (name == "diagnostics.desync_report")
				{
					Diagnostics.DesyncReport.Write(0, "(manual)", "(manual)");
					return AgentControlResponse.Ok(
						request.Id, request.Operation, new JObject
						{
							["directory"] = Diagnostics.DesyncReport.Directory
								?? "(unbound)",
						});
				}
				if (SessionActionNames.Contains(name, StringComparer.Ordinal))
					return ExecuteSessionAction(request, name, arguments);
				return AgentControlFailure(
					request,
					"unknown_action",
					$"Unknown typed action '{name}'.");
			}

			public JArray DescribeActions()
			{
				var descriptors = AgentActionCatalog.Descriptors.Select(descriptor => new JObject
				{
					["name"] = descriptor.Name,
					["submissionKind"] = descriptor.SubmissionKind,
					["submissionType"] = descriptor.SubmissionType.FullName,
					["available"] = descriptor.Available,
					["unavailableReason"] = descriptor.UnavailableReason,
					["argsSchema"] = descriptor.ArgsSchema,
					["description"] = descriptor.Description,
				}).ToList();
				descriptors.Add(SessionDescriptor(
					"session.host", typeof(HostActivationRequest),
					"Start a root-owned host session through the typed activation port.",
					new JObject
						{
							["type"] = "object",
							["additionalProperties"] = false,
							["required"] = new JArray(
								"bindAddress", "port", "transport"),
							["properties"] = new JObject
							{
								["bindAddress"] = new JObject { ["type"] = "string" },
								["port"] = new JObject { ["type"] = "integer" },
								["transport"] = new JObject
								{
									["type"] = "string",
									["enum"] = new JArray("lan", "steam"),
								},
								["artifactId"] = new JObject { ["type"] = "string" },
							}
					}));
				descriptors.Add(SessionDescriptor(
					"session.join", typeof(ClientActivationRequest),
					"Start a root-owned client session through the typed activation port.",
					new JObject
					{
						["type"] = "object",
						["additionalProperties"] = false,
							["required"] = new JArray("transport"),
							["properties"] = new JObject
							{
								["transport"] = new JObject
								{
									["type"] = "string",
									["enum"] = new JArray("lan", "steam"),
								},
								["hostAddress"] = new JObject { ["type"] = "string" },
								["port"] = new JObject { ["type"] = "integer" },
								["lobbyCode"] = new JObject { ["type"] = "string" },
							}
					}));
				descriptors.Add(SessionDescriptor(
					"session.terminate", typeof(ISessionActivationPort),
					"Terminate the root-owned session through the typed activation port.",
					new JObject
					{
						["type"] = "object",
						["additionalProperties"] = false,
						["required"] = new JArray(),
						["properties"] = new JObject(),
					}));
				descriptors.Add(SessionDescriptor(
					"diagnostics.desync_report",
					typeof(ISessionActivationPort),
					"Write the desync diagnostic bundle on demand, so that path"
					+ " is exercised outside the incident it documents.",
					new JObject
					{
						["type"] = "object",
						["additionalProperties"] = false,
						["required"] = new JArray(),
						["properties"] = new JObject(),
					}));
				return new JArray(descriptors);
			}

			private static JObject SessionDescriptor(
				string name, Type submissionType, string description, JObject schema)
				=> new()
				{
					["name"] = name,
					["submissionKind"] = "SessionActivation",
					["submissionType"] = submissionType.FullName,
					["available"] = true,
					["unavailableReason"] = string.Empty,
					["argsSchema"] = schema,
					["description"] = description,
				};
		}
	}
}
#endif
