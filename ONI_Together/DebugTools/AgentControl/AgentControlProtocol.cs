#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ONI_Together.DebugTools.AgentControl
{
	internal static class AgentControlProtocol
	{
		internal const int Version = 1;
		internal const int MaxRequestBytes = 64 * 1024;
		private static readonly string[] RequestFields = { "v", "id", "op", "args" };
		private static readonly Regex IdPattern = new(
			"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$",
			RegexOptions.CultureInvariant);
		private static readonly Regex OperationPattern = new(
			"^(?:capabilities|screenshot|(?:query|action)\\.[a-z][a-z0-9_-]*" +
			"(?:\\.[a-z][a-z0-9_-]*)*)$",
			RegexOptions.CultureInvariant);

		internal static AgentControlRequest ParseRequest(string text)
		{
			if (text == null)
				throw Error("invalid_json", "Request body is missing.");
			ValidateTokens(text);
			JObject json = ParseObject(text);
			RequireExactFields(json, RequestFields);
			RequireType(json, "v", JTokenType.Integer);
			RequireType(json, "id", JTokenType.String);
			RequireType(json, "op", JTokenType.String);
			RequireType(json, "args", JTokenType.Object);

			string id = json.Value<string>("id");
			string operation = json.Value<string>("op");
			if (json["v"].ToString(Formatting.None) != Version.ToString())
				throw Error("unsupported_version", $"Only protocol v{Version} is supported.");
			if (!IsValidId(id))
				throw Error("invalid_id", "id must be 1-64 safe filename characters.");
			if (!IsValidOperation(operation))
				throw Error("invalid_operation", "op has an invalid format.");
			return new AgentControlRequest(id, operation, (JObject)json["args"]);
		}

		internal static string SerializeResponse(AgentControlResponse response)
		{
			var json = new JObject
			{
				["v"] = Version,
				["id"] = response.Id,
				["ok"] = response.Success,
			};
			if (response.Success)
				json["result"] = response.Result ?? new JObject();
			else
				json["error"] = SerializeError(response.Error);
			return json.ToString(Formatting.None);
		}

		internal static bool IsValidId(string value)
			=> value != null && IdPattern.IsMatch(value);

		private static bool IsValidOperation(string value)
			=> value is { Length: <= 64 } && OperationPattern.IsMatch(value);

		private static JObject ParseObject(string text)
		{
			try
			{
				using var reader = CreateReader(text);
				JToken token = JToken.Load(reader);
				if (reader.Read())
					throw Error("invalid_json", "Request contains trailing JSON content.");
				return token as JObject
				       ?? throw Error("invalid_json", "Request must be one JSON object.");
			}
			catch (AgentControlProtocolException)
			{
				throw;
			}
			catch (JsonException exception)
			{
				throw Error("invalid_json", "Request JSON is invalid.", exception);
			}
		}

		private static void ValidateTokens(string text)
		{
			try
			{
				using var reader = CreateReader(text);
				var objectProperties = new Stack<HashSet<string>>();
				while (reader.Read())
				{
					if (reader.TokenType == JsonToken.Comment)
						throw Error("invalid_json", "JSON comments are not allowed.");
					if (reader.TokenType == JsonToken.StartObject)
						objectProperties.Push(new HashSet<string>(StringComparer.Ordinal));
					else if (reader.TokenType == JsonToken.PropertyName)
						RequireUniqueProperty(reader, objectProperties);
					else if (reader.TokenType == JsonToken.EndObject)
						objectProperties.Pop();
				}
			}
			catch (AgentControlProtocolException)
			{
				throw;
			}
			catch (JsonException exception)
			{
				throw Error("invalid_json", "Request JSON is invalid.", exception);
			}
		}

		private static void RequireUniqueProperty(
			JsonTextReader reader, Stack<HashSet<string>> objectProperties)
		{
			string name = Convert.ToString(reader.Value);
			if (objectProperties.Count == 0 || !objectProperties.Peek().Add(name))
				throw Error("invalid_json", "Duplicate JSON property: " + name);
		}

		private static JsonTextReader CreateReader(string text)
			=> new(new StringReader(text))
			{
				DateParseHandling = DateParseHandling.None,
				FloatParseHandling = FloatParseHandling.Decimal,
				MaxDepth = 16,
			};

		private static void RequireExactFields(JObject json, IReadOnlyCollection<string> fields)
		{
			string[] actual = json.Properties().Select(property => property.Name).ToArray();
			if (actual.Length != fields.Count || fields.Except(actual, StringComparer.Ordinal).Any())
				throw Error("invalid_request", "Request fields must be exactly v, id, op, and args.");
		}

		private static void RequireType(JObject json, string field, JTokenType expected)
		{
			if (json[field]?.Type != expected)
				throw Error("invalid_request", $"Request field '{field}' has the wrong type.");
		}

		private static JObject SerializeError(AgentControlError error)
		{
			var result = new JObject
			{
				["code"] = error?.Code ?? "internal_error",
				["message"] = error?.Message ?? "The operation failed.",
				["retryable"] = error?.Retryable ?? false,
			};
			if (error?.Details != null)
				result["details"] = error.Details;
			return result;
		}

		private static AgentControlProtocolException Error(
			string code, string message, Exception inner = null)
			=> new(code, message, inner);
	}

	internal sealed class AgentControlRequest
	{
		internal string Id { get; }
		internal string Operation { get; }
		internal JObject Arguments { get; }

		internal AgentControlRequest(string id, string operation, JObject arguments)
		{
			Id = id;
			Operation = operation;
			Arguments = arguments;
		}
	}

	internal sealed class AgentControlError
	{
		internal string Code { get; }
		internal string Message { get; }
		internal bool Retryable { get; }
		internal JToken Details { get; }

		internal AgentControlError(
			string code, string message, bool retryable, JToken details = null)
		{
			Code = code;
			Message = message;
			Retryable = retryable;
			Details = details;
		}

		internal static AgentControlError NonRetryable(string code, string message)
			=> new(code, message, false);

		internal static AgentControlError RetryableError(string code, string message)
			=> new(code, message, true);
	}

	internal sealed class AgentControlResponse
	{
		internal string Id { get; private set; }
		internal string Operation { get; private set; }
		internal bool Success { get; private set; }
		internal JToken Result { get; private set; }
		internal AgentControlError Error { get; private set; }

		private AgentControlResponse() { }

		internal static AgentControlResponse Ok(
			string id, string operation, JToken result = null)
			=> new()
			{
				Id = id ?? string.Empty,
				Operation = operation ?? string.Empty,
				Success = true,
				Result = result,
			};

		internal static AgentControlResponse Fail(
			string id, string operation, AgentControlError error)
			=> new()
			{
				Id = id ?? string.Empty,
				Operation = operation ?? string.Empty,
				Success = false,
				Error = error ?? AgentControlError.NonRetryable(
					"internal_error", "The operation failed."),
			};
	}

	internal sealed class AgentControlProtocolException : Exception
	{
		internal string Code { get; }

		internal AgentControlProtocolException(
			string code, string message, Exception inner = null)
			: base(message, inner)
		{
			Code = code;
		}
	}
}
#endif
