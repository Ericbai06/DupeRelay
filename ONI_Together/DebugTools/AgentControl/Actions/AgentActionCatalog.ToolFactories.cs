#if DEBUG
using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Tools;

namespace ONI_Together.DebugTools.AgentControl.Actions
{
	internal static partial class AgentActionCatalog
	{
		private static readonly ProposalRegistryId BuildProposalId =
			new(ToolContractIds.BuildProposal);
		private static readonly BuildProposalCodec BuildCodec = new();

		private sealed class BuildInput
		{
			internal string PrefabId = string.Empty;
			internal int Cell;
			internal BuildOrientation Orientation;
			internal string[] MaterialTags = Array.Empty<string>();
			internal string FacadeId = string.Empty;
			internal int PriorityClass;
			internal int PriorityValue;
			internal int WorldId;
		}

		private static bool TrySubmitBuildProposal(
			JObject args, string causalKey, out string error)
		{
			if (!TryCreateBuildProposal(args, out BuildProposal proposal, out error))
				return false;
			if (!DebugRuntimeDependencies.TryGetIntentPort(out IIntentPort intentPort))
				return AgentActionArgs.Fail(
					"Typed build proposal ingress is unavailable.", out error);
			var intent = new ClientIntent(
				BuildProposalId,
				causalKey,
				BuildCodec.Encode(proposal));
			try
			{
				IntentSubmissionOutcome outcome = intentPort.Submit(intent);
				if (outcome.Disposition != IntentSubmissionDisposition.Queued)
					return AgentActionArgs.Fail(
						"Typed build proposal ingress rejected the action: "
						+ outcome.Detail, out error);
			}
			catch (InvalidOperationException exception)
			{
				return AgentActionArgs.Fail(
					"Typed build proposal ingress rejected the action: "
					+ exception.Message, out error);
			}
			error = string.Empty;
			return true;
		}

		private static bool TryCreateBuildProposal(
			JObject args, out BuildProposal proposal, out string error)
		{
			proposal = null;
			if (!TryReadBuild(args, out BuildInput input, out error))
				return false;
			proposal = new BuildProposal(
				input.WorldId,
				new[] { input.Cell },
				input.Orientation,
				input.PrefabId,
				input.MaterialTags,
				input.FacadeId,
				input.PriorityClass,
				input.PriorityValue);
			return true;
		}

		private static bool TryReadBuild(
			JObject args, out BuildInput input, out string error)
		{
			input = null;
			string[] fields = BuildArguments().Select(argument => argument.Name).ToArray();
			if (!AgentActionArgs.RequireExact(args, out error, fields)
			    || !TryReadBuildScalars(args, out input, out error)
			    || !AgentActionArgs.TryStringArray(
				    args, "material_tags", out string[] tags, out error))
				return false;
			input.MaterialTags = tags;
			if (!Grid.IsValidCell(input.Cell))
				return AgentActionArgs.Fail("args.cell is not a valid grid cell.", out error);
			input.WorldId = Grid.WorldIdx[input.Cell];
			if (input.WorldId == byte.MaxValue)
				return AgentActionArgs.Fail("args.cell has no loaded world.", out error);
			if (string.IsNullOrWhiteSpace(input.PrefabId))
				return AgentActionArgs.Fail(
					"Build prefab id must be nonempty.", out error);
			// An omitted facade is the ordinary case -- the player's tool sends
			// the same sentinel through NormalizeFacade. Refusing "" here made
			// the plainest possible build unreachable from the bridge.
			input.FacadeId = NativeToolProposalIngress.NormalizeFacade(input.FacadeId);
			if (input.MaterialTags.Length == 0
			    || input.MaterialTags.Any(string.IsNullOrWhiteSpace))
				return AgentActionArgs.Fail(
					"Build material tags must be nonempty strings.", out error);
			return true;
		}

		private static bool TryReadBuildScalars(
			JObject args, out BuildInput input, out string error)
		{
			input = new BuildInput();
			if (!AgentActionArgs.TryString(args, "prefab_id", out input.PrefabId, out error)
			    || !AgentActionArgs.TryInt(args, "cell", out input.Cell, out error)
			    || !AgentActionArgs.TryString(
				    args, "orientation", out string orientation, out error)
			    || !AgentActionArgs.TryString(args, "facade_id", out input.FacadeId, out error)
			    || !AgentActionArgs.TryString(
				    args, "priority_class", out string priorityClass, out error)
			    || !AgentActionArgs.TryInt(
				    args, "priority_value", out input.PriorityValue, out error))
				return false;
			if (!TryReadBuildOrientation(orientation, out input.Orientation))
				return AgentActionArgs.Fail("args.orientation is not supported.", out error);
			if (!AgentActionArgs.TryPriorityClass(priorityClass, out var parsedPriority))
				return AgentActionArgs.Fail("args.priority_class is not supported.", out error);
			input.PriorityClass = (int)parsedPriority;
			return true;
		}

		private static bool TryReadBuildOrientation(
			string value, out BuildOrientation orientation)
		{
			orientation = value switch
			{
				"neutral" => BuildOrientation.Neutral,
				"r90" => BuildOrientation.R90,
				"r180" => BuildOrientation.R180,
				"r270" => BuildOrientation.R270,
				"flip_h" => BuildOrientation.FlipH,
				"flip_v" => BuildOrientation.FlipV,
				_ => default,
			};
			return value is "neutral"or "r90"or "r180"or "r270"
				or "flip_h"or "flip_v";
		}
	}
}
#endif
