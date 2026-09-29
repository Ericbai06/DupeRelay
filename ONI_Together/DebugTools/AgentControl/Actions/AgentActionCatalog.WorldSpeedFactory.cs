#if DEBUG
using System;
using Newtonsoft.Json.Linq;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.DebugTools.AgentControl.Actions
{
	internal static partial class AgentActionCatalog
	{
		private static readonly ProposalRegistryId SpeedProposalId =
			WorldContractIds.GameplaySpeedProposal;
		private static readonly WorldProposalCodec<GameplaySpeedProposal> SpeedCodec = new();

		private static bool TrySubmitSpeedProposal(
			JObject args, string causalKey, out string error)
		{
			if (!AgentActionArgs.RequireExact(args, out error, "speed")
			    || !AgentActionArgs.TryString(args, "speed", out string value, out error))
				return false;
			GameplaySpeed speed = value switch
			{
				"paused" => GameplaySpeed.Paused,
				"resume" when SpeedControlScreen.Instance != null =>
					(GameplaySpeed)SpeedControlScreen.Instance.GetSpeed(),
				_ => (GameplaySpeed)int.MinValue,
			};
			if (speed == (GameplaySpeed)int.MinValue)
				return AgentActionArgs.Fail("args.speed is not supported.", out error);
			if (!DebugRuntimeDependencies.TryGetIntentPort(out IIntentPort intentPort))
				return AgentActionArgs.Fail(
					"Typed gameplay speed proposal ingress is unavailable.", out error);
			var intent = new ClientIntent(
				SpeedProposalId, causalKey,
				SpeedCodec.Encode(new GameplaySpeedProposal(speed)));
			try
			{
				IntentSubmissionOutcome outcome = intentPort.Submit(intent);
				if (outcome.Disposition != IntentSubmissionDisposition.Queued)
					return AgentActionArgs.Fail(
						"Typed gameplay speed proposal ingress rejected the action: "
						+ outcome.Detail, out error);
			}
			catch (InvalidOperationException exception)
			{
				return AgentActionArgs.Fail(
					"Typed gameplay speed proposal ingress rejected the action: "
					+ exception.Message, out error);
			}
			error = string.Empty;
			return true;
		}
	}
}
#endif
