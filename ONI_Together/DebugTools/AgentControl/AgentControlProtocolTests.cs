#if DEBUG
using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace ONI_Together.DebugTools.AgentControl
{
	public static class AgentControlProtocolTests
	{
		[UnitTest(
			name: "AgentControl accepts the exact v1 request envelope",
			category: "AgentControl",
			liveSafe: true)]
		public static UnitTestResult ExactEnvelopeAccepted()
		{
			AgentControlRequest request = AgentControlProtocol.ParseRequest(
				"{\"v\":1,\"id\":\"req-1\",\"op\":\"action.tool.build\",\"args\":{}}");
			return request.Id == "req-1"
			       && request.Operation == AgentControlOperations.ActionPrefix + "tool.build"
			       && !request.Arguments.Properties().Any()
				? UnitTestResult.Pass("Exact request parsed")
				: UnitTestResult.Fail("Parsed request fields were incorrect");
		}

		[UnitTest(
			name: "AgentControl accepts bare capabilities and screenshot operations",
			category: "AgentControl",
			liveSafe: true)]
		public static UnitTestResult BareOperationsAccepted()
		{
			AgentControlRequest capabilities = AgentControlProtocol.ParseRequest(
				"{\"v\":1,\"id\":\"caps\",\"op\":\"capabilities\",\"args\":{}}");
			AgentControlRequest screenshot = AgentControlProtocol.ParseRequest(
				"{\"v\":1,\"id\":\"shot\",\"op\":\"screenshot\",\"args\":{}}");
			return capabilities.Operation == AgentControlOperations.CapabilitiesOperation
			       && screenshot.Operation == AgentControlOperations.ScreenshotOperation
				? UnitTestResult.Pass("Bare operations parsed")
				: UnitTestResult.Fail("Bare operation parsing changed");
		}

		[UnitTest(
			name: "AgentControl rejects malformed request envelopes",
			category: "AgentControl",
			liveSafe: true)]
		public static UnitTestResult MalformedEnvelopesRejected()
		{
			string[] invalid =
			{
				"{\"v\":1,\"id\":\"req\",\"op\":\"query.session\",\"args\":{},\"extra\":1}",
				"{\"v\":2,\"id\":\"req\",\"op\":\"query.session\",\"args\":{}}",
				"{\"v\":1,\"id\":\"../req\",\"op\":\"query.session\",\"args\":{}}",
				"{\"v\":1,\"id\":\"req\",\"op\":\"query.session\",\"args\":{},\"id\":\"again\"}",
			};
			foreach (string json in invalid)
			{
				if (!ParseFails(json))
					return UnitTestResult.Fail("Malformed request was accepted: " + json);
			}
			return UnitTestResult.Pass("Malformed envelopes were rejected");
		}

		[UnitTest(
			name: "AgentControl orphan recovery separates queries from mutations",
			category: "AgentControl",
			liveSafe: true)]
		public static UnitTestResult OperationRecoveryKinds()
		{
			bool queriesReplay = AgentControlOperations.IsReplaySafe(
				AgentControlOperations.QueryPrefix + "session");
			bool screenshotsReplay = AgentControlOperations.IsReplaySafe(
				AgentControlOperations.ScreenshotOperation);
			bool actionsReplay = AgentControlOperations.IsReplaySafe(
				AgentControlOperations.ActionPrefix + "tool.build");
			return queriesReplay && screenshotsReplay && !actionsReplay
				? UnitTestResult.Pass("Recovery kinds are explicit")
				: UnitTestResult.Fail("Recovery kind classification changed");
		}

		[UnitTest(
			name: "AgentControl responses have stable success and error fields",
			category: "AgentControl",
			liveSafe: true)]
		public static UnitTestResult ResponseShape()
		{
			string success = AgentControlProtocol.SerializeResponse(
				AgentControlResponse.Ok("req", "query.session", new JObject()));
			string failure = AgentControlProtocol.SerializeResponse(
				AgentControlResponse.Fail(
					"req",
					"action.tool.build",
					AgentControlError.NonRetryable(
						"interrupted_unknown_outcome", "unknown")));
			return HasResponseShape(success, expectedSuccess: true)
			       && HasResponseShape(failure, expectedSuccess: false)
				? UnitTestResult.Pass("Response envelope is stable")
				: UnitTestResult.Fail("Response envelope fields changed");
		}

		private static bool ParseFails(string json)
		{
			try
			{
				AgentControlProtocol.ParseRequest(json);
				return false;
			}
			catch (AgentControlProtocolException)
			{
				return true;
			}
		}

		private static bool HasResponseShape(string text, bool expectedSuccess)
		{
			JObject json = JObject.Parse(text);
			string[] fields = expectedSuccess
				? new[] { "v", "id", "ok", "result" }
				: new[] { "v", "id", "ok", "error" };
			foreach (string field in fields)
			{
				if (json[field] == null)
					return false;
			}
			return json.Value<bool>("ok") == expectedSuccess
			       && json.Properties().Count() == fields.Length;
		}
	}
}
#endif
