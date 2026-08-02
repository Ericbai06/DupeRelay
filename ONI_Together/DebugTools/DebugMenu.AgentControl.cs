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
using UnityEngine;

namespace ONI_Together.DebugTools
{
	public partial class DebugMenu
	{
		private const float AgentControlPollInterval = 0.25f;
		private AgentControlMailbox _agentControlMailbox;
		private float _nextAgentControlPollAt;

		private void PollAgentControl()
		{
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

		private static AgentControlResponse SubmitBuildProposalAction(
			AgentControlRequest request, JObject arguments)
		{
			string causalKey = "agent-control.build:" + request.Id;
			if (!AgentActionCatalog.TrySubmitIntent(
					"tool.build", arguments, causalKey, out string error))
			{
				return AgentControlFailure(request, "precondition_failed", error);
			}
			return AgentControlResponse.Ok(
				request.Id, request.Operation, new JObject
				{
					["correlation"] = request.Id,
					["proposalId"] = ToolContractIds.BuildProposal,
					["state"] = "queued",
					["scope"] = "intent_port",
				});
		}

		private static AgentControlResponse IntegrationStatusQuery(
			AgentControlRequest request)
		{
			DebugCommandOutcome status = GetIntegrationStatus();
			if (!status.Success
				&& status.Reason == "p13-runtime-status-unavailable")
			{
				return AgentControlFailure(
					request,
					"runtime_unavailable",
					"Typed P13 runtime status is unavailable.");
			}
			return AgentControlResponse.Ok(request.Id, request.Operation, new JObject
			{
				["ready"] = status.Success,
				["status"] = status.Reason,
			});
		}

		private sealed class DebugMenuAgentControlProviders :
			IAgentControlQueryProvider,
			IAgentControlActionProvider,
			IAgentControlScreenshotProvider
		{
			public IReadOnlyList<string> QueryNames => AgentControlQueries.Names;
			public IReadOnlyList<string> ActionNames => AgentActionCatalog.Names;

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
				if (name == "tool.build")
					return SubmitBuildProposalAction(request, arguments);
				return AgentControlFailure(
					request,
					"unknown_action",
					$"Unknown typed action '{name}'.");
			}

			public JArray DescribeActions()
				=> new(AgentActionCatalog.Descriptors.Select(descriptor => new JObject
				{
					["name"] = descriptor.Name,
					["submissionKind"] = descriptor.SubmissionKind,
					["submissionType"] = descriptor.SubmissionType.FullName,
					["available"] = descriptor.Available,
					["unavailableReason"] = descriptor.UnavailableReason,
					["argsSchema"] = descriptor.ArgsSchema,
					["description"] = descriptor.Description,
				}));
		}
	}
}
#endif
