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
			// The invariant that matters is that every action is addressable:
			// one entry, and one name per entry. Pinning the *count* as well
			// meant the catalog could never grow past the single build action
			// without taking the whole bridge down with a TypeInitialization
			// failure at first use.
			if (Registered.Length == 0)
				throw new InvalidOperationException(
					"Agent action catalog must declare at least one action.");
			if (ByName.Count != Registered.Length)
				throw new InvalidOperationException(
					"Agent action catalog declares a duplicate action name.");
			if (Registered.Any(descriptor =>
				    string.IsNullOrWhiteSpace(descriptor.Name)))
				throw new InvalidOperationException(
					"Agent action catalog declares an unnamed action.");
		}

		internal static IReadOnlyList<string> Names { get; } =
			Array.AsReadOnly(Registered.Select(descriptor => descriptor.Name).ToArray());

		internal static IReadOnlyList<AgentActionDescriptor> Descriptors { get; } =
			Array.AsReadOnly(Registered);

		/// <summary>
		/// The one place that turns an advertised action name into the entry
		/// that answers it, so registering an action is what makes it callable.
		/// </summary>
		internal static bool TryDescribe(
			string name,
			out AgentActionDescriptor descriptor)
		{
			descriptor = null;
			return !string.IsNullOrWhiteSpace(name)
				&& ByName.TryGetValue(name, out descriptor);
		}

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
