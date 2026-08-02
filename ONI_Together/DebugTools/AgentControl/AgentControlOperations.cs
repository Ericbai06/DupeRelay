#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace ONI_Together.DebugTools.AgentControl
{
	internal interface IAgentControlQueryProvider
	{
		IReadOnlyList<string> QueryNames { get; }
		AgentControlResponse Query(AgentControlRequest request, string name, JObject parameters);
	}

	internal interface IAgentControlScreenshotProvider
	{
		AgentControlResponse Capture(
			AgentControlRequest request, string artifactPath, string artifactRelativePath);
	}

	internal interface IAgentControlActionProvider
	{
		IReadOnlyList<string> ActionNames { get; }
		JArray DescribeActions();
		AgentControlResponse Execute(
			AgentControlRequest request, string name, JObject arguments);
	}

	internal sealed class AgentControlProviderSet
	{
		internal IAgentControlQueryProvider Queries { get; set; }
		internal IAgentControlActionProvider Actions { get; set; }
		internal IAgentControlScreenshotProvider Screenshots { get; set; }
	}

	internal sealed class AgentControlOperations
	{
		internal const string CapabilitiesOperation = "capabilities";
		internal const string QueryPrefix = "query.";
		internal const string ActionPrefix = "action.";
		internal const string ScreenshotOperation = "screenshot";
		private readonly IAgentControlQueryProvider _queries;
		private readonly IAgentControlActionProvider _actions;
		private readonly IAgentControlScreenshotProvider _screenshots;
		private readonly string _artifactDirectory;

		internal AgentControlOperations(
			AgentControlProviderSet providers,
			string artifactDirectory)
		{
			if (providers == null)
				throw new ArgumentNullException(nameof(providers));
			_queries = providers.Queries
			           ?? throw new ArgumentException("Query provider is required.");
			_actions = providers.Actions
			           ?? throw new ArgumentException("Action provider is required.");
			_screenshots = providers.Screenshots
			               ?? throw new ArgumentException("Screenshot provider is required.");
			_artifactDirectory = artifactDirectory
			                     ?? throw new ArgumentNullException(nameof(artifactDirectory));
		}

		internal AgentControlResponse Execute(AgentControlRequest request)
		{
			if (request.Operation == CapabilitiesOperation)
				return Capabilities(request);
			if (request.Operation == ScreenshotOperation)
				return Screenshot(request);
			if (request.Operation.StartsWith(QueryPrefix, StringComparison.Ordinal))
				return Query(request, request.Operation.Substring(QueryPrefix.Length));
			if (request.Operation.StartsWith(ActionPrefix, StringComparison.Ordinal))
				return Action(request, request.Operation.Substring(ActionPrefix.Length));
			return Failure(
				request, "unsupported_operation",
				"Operation is not supported by AgentBridge v1.");
		}

		internal static bool IsReplaySafe(string operation)
			=> operation == CapabilitiesOperation
			   || operation == ScreenshotOperation
			   || operation?.StartsWith(QueryPrefix, StringComparison.Ordinal) == true;

		private AgentControlResponse Capabilities(AgentControlRequest request)
		{
			if (!RequireEmptyArguments(request, out AgentControlResponse failure))
				return failure;
			var operations = new JArray
			{
				CapabilitiesOperation,
				ScreenshotOperation,
			};
			foreach (string query in _queries.QueryNames.OrderBy(name => name))
				operations.Add(QueryPrefix + query);
			foreach (string action in _actions.ActionNames.OrderBy(name => name))
				operations.Add(ActionPrefix + action);
			return AgentControlResponse.Ok(request.Id, request.Operation, new JObject
			{
				["protocolVersion"] = AgentControlProtocol.Version,
				["operations"] = operations,
				["queries"] = NamespacedNames(QueryPrefix, _queries.QueryNames),
				["actions"] = NamespacedNames(ActionPrefix, _actions.ActionNames),
				["actionCatalog"] = _actions.DescribeActions(),
			});
		}

		private AgentControlResponse Query(AgentControlRequest request, string name)
		{
			if (!_queries.QueryNames.Contains(name, StringComparer.Ordinal))
				return Failure(request, "unsupported_query", $"Unknown query '{name}'.");
			return _queries.Query(request, name, request.Arguments);
		}

		private AgentControlResponse Action(AgentControlRequest request, string name)
		{
			if (!_actions.ActionNames.Contains(name, StringComparer.Ordinal))
				return Failure(request, "unsupported_action", $"Unknown action '{name}'.");
			return _actions.Execute(request, name, request.Arguments);
		}

		private AgentControlResponse Screenshot(AgentControlRequest request)
		{
			if (!RequireEmptyArguments(request, out AgentControlResponse failure))
				return failure;
			string fileName = request.Id + ".png";
			string path = System.IO.Path.Combine(_artifactDirectory, fileName);
			return _screenshots.Capture(
				request, path, "artifacts/" + fileName);
		}

		private static JArray NamespacedNames(
			string prefix, IEnumerable<string> names)
			=> new(names.OrderBy(name => name).Select(name => prefix + name));

		private static bool RequireEmptyArguments(
			AgentControlRequest request, out AgentControlResponse failure)
		{
			if (!request.Arguments.Properties().Any())
			{
				failure = null;
				return true;
			}
			failure = InvalidArguments(request, "args must be an empty object.");
			return false;
		}

		private static AgentControlResponse InvalidArguments(
			AgentControlRequest request, string message)
			=> Failure(request, "invalid_args", message);

		private static AgentControlResponse Failure(
			AgentControlRequest request, string code, string message)
			=> AgentControlResponse.Fail(
				request.Id,
				request.Operation,
				AgentControlError.NonRetryable(code, message));
	}
}
#endif
