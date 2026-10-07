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
					// The key the authority's refusal comes back under, handed
					// to the caller rather than left to be reconstructed from
					// this method's private string format. A caller that has to
					// rebuild it is a second copy of the rule, and this
					// repository's recurring defect is exactly that: two lists,
					// one of which grows.
					["causalKey"] = causalKey,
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

		// Optional arguments for the two UI entrances, which are driven far
		// more often with no arguments at all than with any.
		private static ulong ReadUlong(
			JObject arguments, string name, ulong fallback)
			=> arguments?[name] == null
			   || !ulong.TryParse(
				   arguments[name].ToString(),
				   System.Globalization.NumberStyles.None,
				   System.Globalization.CultureInfo.InvariantCulture,
				   out ulong value)
				? fallback
				: value;

		private static bool ReadBool(
			JObject arguments, string name, bool fallback)
			=> arguments?[name] == null
			   || !bool.TryParse(arguments[name].ToString(), out bool value)
				? fallback
				: value;

		private static string ReadString(
			JObject arguments, string name, string fallback)
		{
			string value = arguments?[name]?.ToString();
			return string.IsNullOrWhiteSpace(value) ? fallback : value;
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
				  "diagnostics.desync_report", "diagnostics.watch_cells",
				  "diagnostics.desync_capture",
				  "ui.open_lobby", "ui.simulate_invite" };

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
				if (name == "diagnostics.watch_cells")
					return AgentCellSampleWatch.Configure(request, arguments);
				if (name == "diagnostics.desync_capture")
				{
					try
					{
						return AgentControlResponse.Ok(request.Id, request.Operation,
							AgentDesyncCapture.Configure(arguments));
					}
					catch (Exception error)
					{
						return AgentControlResponse.Fail(request.Id, request.Operation,
							AgentControlError.NonRetryable("capture_failed", error.Message));
					}
				}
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
				// The two entrances a screenshot cannot reach on its own: the
				// lobby page is opened by a main-menu click, and the invite
				// prompt by a friend's invitation arriving from Steam.
				if (name == "ui.open_lobby")
				{
					Multiplayer.Integration.Presentation.MultiplayerLobbyDialog
						.OpenFromMainMenu();
					return AgentControlResponse.Ok(
						request.Id, request.Operation, new JObject
						{
							["opened"] = true,
						});
				}
				if (name == "ui.simulate_invite")
				{
					Multiplayer.Integration.Presentation.MultiplayerLobbyDialog
						.DebugSimulateInvite(
							ReadUlong(arguments, "lobby_id", 109775240000000000UL),
							ReadBool(arguments, "requires_password", true),
							ReadString(arguments, "lobby_name", "Rust Belt"),
							ReadString(arguments, "host_name", "Testy McHost"));
					return AgentControlResponse.Ok(
						request.Id, request.Operation, new JObject
						{
							["simulated"] = true,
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
				descriptors.Add(SessionDescriptor(
					"diagnostics.desync_capture", typeof(AgentDesyncCapture),
					"Arm or freeze bounded every-tick full-grid and physical-input evidence; no watched cells required.",
					new JObject
					{
						["type"] = "object", ["additionalProperties"] = false,
						["required"] = new JArray("operation"),
						["properties"] = new JObject
						{
							["operation"] = new JObject { ["type"] = "string", ["enum"] = new JArray("arm", "freeze", "disarm") },
							["runId"] = new JObject { ["type"] = "string" },
							["maxFrames"] = new JObject { ["type"] = "integer" },
							["maxBytes"] = new JObject { ["type"] = "integer" },
                            ["thermalWriterNetIds"] = new JObject { ["type"] = "array", ["maxItems"] = 16, ["uniqueItems"] = true,
                                ["items"] = new JObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = long.MaxValue } },
						},
					}));
				descriptors.Add(SessionDescriptor(
					"diagnostics.watch_cells", typeof(AgentCellSampleWatch),
					"Capture selected native cells at canonical post-execution ticks; empty cells disables observation.",
					new JObject
					{
						["type"] = "object", ["additionalProperties"] = false,
						["required"] = new JArray("cells"),
						["properties"] = new JObject
						{
							["cells"] = new JObject { ["type"] = "array", ["maxItems"] = 8 },
						},
					}));
				descriptors.Add(SessionDescriptor(
					"ui.open_lobby",
					typeof(Multiplayer.Integration.Presentation
						.MultiplayerLobbyDialog),
					"Open the multiplayer lobby page, which is otherwise only"
					+ " reachable by a main-menu click.",
					new JObject
					{
						["type"] = "object",
						["additionalProperties"] = false,
						["required"] = new JArray(),
						["properties"] = new JObject(),
					}));
				descriptors.Add(SessionDescriptor(
					"ui.simulate_invite",
					typeof(Multiplayer.Integration.Presentation
						.MultiplayerLobbyDialog),
					"Drive the Steam invite path without a second account, so"
					+ " the invited player's prompt can be inspected.",
					new JObject
					{
						["type"] = "object",
						["additionalProperties"] = false,
						["required"] = new JArray(),
						["properties"] = new JObject
						{
							["lobby_id"] = new JObject { ["type"] = "string" },
							["requires_password"] =
								new JObject { ["type"] = "boolean" },
							["lobby_name"] = new JObject { ["type"] = "string" },
							["host_name"] = new JObject { ["type"] = "string" },
						},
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
