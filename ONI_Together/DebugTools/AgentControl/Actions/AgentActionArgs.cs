#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace ONI_Together.DebugTools.AgentControl.Actions
{
	internal readonly struct AgentArgumentSpec
	{
		internal AgentArgumentSpec(
			string name, string type, string description, params string[] allowedValues)
		{
			Name = name;
			Type = type;
			Description = description;
			AllowedValues = allowedValues ?? Array.Empty<string>();
		}

		internal string Name { get; }
		internal string Type { get; }
		internal string Description { get; }
		internal IReadOnlyList<string> AllowedValues { get; }
	}

	internal static class AgentActionArgs
	{
		internal static AgentArgumentSpec Spec(
			string name, string type, string description, params string[] allowedValues)
			=> new(name, type, description, allowedValues);

		internal static JObject Schema(params AgentArgumentSpec[] specs)
		{
			var properties = new JObject();
			foreach (AgentArgumentSpec spec in specs)
				properties[spec.Name] = PropertySchema(spec);
			return new JObject
			{
				["type"] = "object",
				["additionalProperties"] = false,
				["required"] = new JArray(specs.Select(spec => spec.Name)),
				["properties"] = properties,
			};
		}

		internal static bool RequireExact(
			JObject args, out string error, params string[] expected)
		{
			if (args == null)
				return Fail("args must be an object.", out error);
			string[] actual = args.Properties().Select(property => property.Name).ToArray();
			if (actual.Length != expected.Length ||
			    expected.Except(actual, StringComparer.Ordinal).Any())
				return Fail(
					"args fields must exactly match: " + string.Join(", ", expected) + ".",
					out error);
			error = string.Empty;
			return true;
		}

		internal static bool TryInt(
			JObject args, string name, out int value, out string error)
		{
			value = 0;
			JToken token = args[name];
			if (token?.Type != JTokenType.Integer)
				return Fail($"args.{name} must be an integer.", out error);
			long candidate = token.Value<long>();
			if (candidate < int.MinValue || candidate > int.MaxValue)
				return Fail($"args.{name} is outside Int32 range.", out error);
			value = (int)candidate;
			error = string.Empty;
			return true;
		}

		internal static bool TryString(
			JObject args, string name, out string value, out string error)
		{
			value = string.Empty;
			JToken token = args[name];
			if (token?.Type != JTokenType.String)
				return Fail($"args.{name} must be a string.", out error);
			value = token.Value<string>();
			error = string.Empty;
			return true;
		}

		internal static bool TryStringArray(
			JObject args, string name, out string[] values, out string error)
		{
			values = Array.Empty<string>();
			if (args[name] is not JArray array ||
			    array.Any(token => token.Type != JTokenType.String))
				return Fail($"args.{name} must be an array of strings.", out error);
			values = array.Select(token => token.Value<string>()).ToArray();
			error = string.Empty;
			return true;
		}

		internal static bool TryPriorityClass(
			string value, out PriorityScreen.PriorityClass priorityClass)
		{
			priorityClass = value switch
			{
				"basic" => PriorityScreen.PriorityClass.basic,
				"high" => PriorityScreen.PriorityClass.high,
				"top_priority" => PriorityScreen.PriorityClass.topPriority,
				_ => (PriorityScreen.PriorityClass)(-1),
			};
			return priorityClass is PriorityScreen.PriorityClass.basic
				or PriorityScreen.PriorityClass.high
				or PriorityScreen.PriorityClass.topPriority;
		}

		internal static bool Fail(string message, out string error)
		{
			error = message;
			return false;
		}

		private static JObject PropertySchema(AgentArgumentSpec spec)
		{
			var schema = new JObject
			{
				["type"] = spec.Type,
				["description"] = spec.Description,
			};
			if (spec.AllowedValues.Count > 0)
				schema["enum"] = new JArray(spec.AllowedValues);
			return schema;
		}
	}
}
#endif
