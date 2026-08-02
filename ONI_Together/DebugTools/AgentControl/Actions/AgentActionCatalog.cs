#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace ONI_Together.DebugTools.AgentControl.Actions
{
	internal static partial class AgentActionCatalog
	{
		private static readonly AgentActionDescriptor[] Registered = CreateDescriptors();
		private static readonly IReadOnlyDictionary<string, AgentActionDescriptor> ByName =
			Registered.ToDictionary(descriptor => descriptor.Name, StringComparer.Ordinal);

		static AgentActionCatalog()
		{
			if (Registered.Length != 1 || ByName.Count != Registered.Length)
				throw new InvalidOperationException(
					"Agent action catalog must contain only the typed build proposal action.");
		}

		internal static IReadOnlyList<string> Names { get; } =
			Array.AsReadOnly(Registered.Select(descriptor => descriptor.Name).ToArray());

		internal static IReadOnlyList<AgentActionDescriptor> Descriptors { get; } =
			Array.AsReadOnly(Registered);

		internal static bool TrySubmitIntent(
			string name,
			JObject args,
			string causalKey,
			out string error)
		{
			if (string.IsNullOrWhiteSpace(name))
				return AgentActionArgs.Fail("Action name is required.", out error);
			if (!ByName.TryGetValue(name, out AgentActionDescriptor descriptor))
				return AgentActionArgs.Fail($"Unknown typed action '{name}'.", out error);
			try
			{
				return descriptor.TrySubmitIntent(args, causalKey, out error);
			}
			catch (Exception exception)
			{
				return AgentActionArgs.Fail(
					$"Action proposal rejected local runtime state: {exception.Message}",
					out error);
			}
		}
	}
}
#endif
