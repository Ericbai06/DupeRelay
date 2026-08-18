#if DEBUG
using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Tools;
using UnityEngine;

namespace ONI_Together.DebugTools.AgentControl.Actions
{
	/// <summary>
	/// The cell-range tools -- dig, cancel, clear, deconstruct, disinfect,
	/// empty pipe, harvest, mop, priority, attack, capture, disconnect -- are
	/// twelve of the player's tools behind one proposal contract. The bridge
	/// exposed none of them, so `tool.build` was the only player action any
	/// automated acceptance run could perform; the repository's own scenarios
	/// referenced `tool.dig` and friends that no catalog entry ever declared.
	/// </summary>
	internal static partial class AgentActionCatalog
	{
		private static readonly ProposalRegistryId CellRangeProposalId =
			new(ToolContractIds.CellRangeProposal);
		private static readonly CellRangeToolProposalCodec CellRangeCodec = new();

		private sealed class CellRangeInput
		{
			internal CellRangeToolAction Action;
			internal int CellStart;
			internal int CellEnd;
			internal int DistanceFromOrigin;
			internal int AnimationDelay;
			internal int PriorityClass;
			internal int PriorityValue;
			internal string[] EnabledFilters = Array.Empty<string>();
		}

		private static bool TrySubmitCellRangeProposal(
			JObject args, string causalKey, out string error)
		{
			if (!TryCreateCellRangeProposal(
				    args, out CellRangeToolProposal proposal, out error))
				return false;
			if (!DebugRuntimeDependencies.TryGetIntentPort(out IIntentPort intentPort))
				return AgentActionArgs.Fail(
					"Typed cell-range proposal ingress is unavailable.", out error);
			var intent = new ClientIntent(
				CellRangeProposalId,
				causalKey,
				CellRangeCodec.Encode(proposal));
			try
			{
				IntentSubmissionOutcome outcome = intentPort.Submit(intent);
				if (outcome.Disposition != IntentSubmissionDisposition.Queued)
					return AgentActionArgs.Fail(
						"Typed cell-range proposal ingress rejected the action: "
						+ outcome.Detail, out error);
			}
			catch (InvalidOperationException exception)
			{
				return AgentActionArgs.Fail(
					"Typed cell-range proposal ingress rejected the action: "
					+ exception.Message, out error);
			}
			error = string.Empty;
			return true;
		}

		private static bool TryCreateCellRangeProposal(
			JObject args, out CellRangeToolProposal proposal, out string error)
		{
			proposal = null;
			if (!TryReadCellRange(args, out CellRangeInput input, out error))
				return false;
			// The player's drag hands the ingress two world positions and lets
			// it derive the cells. Going through the same builder from the cell
			// centres keeps one definition of the range rules -- valid cells,
			// one world, ordered ends -- instead of a second copy here.
			Vector3 start = Grid.CellToPosCCC(
				input.CellStart, Grid.SceneLayer.Background);
			Vector3 end = Grid.CellToPosCCC(
				input.CellEnd, Grid.SceneLayer.Background);
			var min = new WorldPosition(
				Math.Min(start.x, end.x),
				Math.Min(start.y, end.y),
				Math.Min(start.z, end.z));
			var max = new WorldPosition(
				Math.Max(start.x, end.x),
				Math.Max(start.y, end.y),
				Math.Max(start.z, end.z));
			try
			{
				proposal = NativeToolProposalIngress.CreateCellRangeProposal(
					input.Action,
					min,
					max,
					input.DistanceFromOrigin,
					input.AnimationDelay,
					new ToolPriority(input.PriorityClass, input.PriorityValue),
					input.EnabledFilters);
			}
			catch (Exception exception)
			{
				return AgentActionArgs.Fail(
					"Cell-range proposal was refused: "
					+ exception.Message, out error);
			}
			return true;
		}

		private static bool TryReadCellRange(
			JObject args, out CellRangeInput input, out string error)
		{
			input = null;
			string[] fields = CellRangeArguments()
				.Select(argument => argument.Name).ToArray();
			if (!AgentActionArgs.RequireExact(args, out error, fields))
				return false;
			var read = new CellRangeInput();
			if (!AgentActionArgs.TryString(args, "action", out string action, out error)
			    || !AgentActionArgs.TryInt(args, "cell_start", out read.CellStart, out error)
			    || !AgentActionArgs.TryInt(args, "cell_end", out read.CellEnd, out error)
			    || !AgentActionArgs.TryInt(
				    args, "distance_from_origin", out read.DistanceFromOrigin, out error)
			    || !AgentActionArgs.TryInt(
				    args, "animation_delay", out read.AnimationDelay, out error)
			    || !AgentActionArgs.TryString(
				    args, "priority_class", out string priorityClass, out error)
			    || !AgentActionArgs.TryInt(
				    args, "priority_value", out read.PriorityValue, out error)
			    || !AgentActionArgs.TryStringArray(
				    args, "enabled_filters", out string[] filters, out error))
				return false;
			if (!TryReadCellRangeAction(action, out read.Action))
				return AgentActionArgs.Fail("args.action is not supported.", out error);
			if (!AgentActionArgs.TryPriorityClass(priorityClass, out var parsedPriority))
				return AgentActionArgs.Fail(
					"args.priority_class is not supported.", out error);
			read.PriorityClass = (int)parsedPriority;
			read.EnabledFilters = filters;
			if (!Grid.IsValidCell(read.CellStart) || !Grid.IsValidCell(read.CellEnd))
				return AgentActionArgs.Fail(
					"args.cell_start or args.cell_end is not a valid grid cell.",
					out error);
			if (Grid.WorldIdx[read.CellStart] == byte.MaxValue)
				return AgentActionArgs.Fail(
					"args.cell_start has no loaded world.", out error);
			input = read;
			return true;
		}

		private static bool TryReadCellRangeAction(
			string value, out CellRangeToolAction action)
		{
			action = value switch
			{
				"attack" => CellRangeToolAction.Attack,
				"capture" => CellRangeToolAction.Capture,
				"cancel" => CellRangeToolAction.Cancel,
				"clear" => CellRangeToolAction.Clear,
				"dig" => CellRangeToolAction.Dig,
				"disconnect" => CellRangeToolAction.Disconnect,
				"disinfect" => CellRangeToolAction.Disinfect,
				"empty_pipe" => CellRangeToolAction.EmptyPipe,
				"harvest" => CellRangeToolAction.Harvest,
				"mop" => CellRangeToolAction.Mop,
				"cell_priority" => CellRangeToolAction.CellPriority,
				"deconstruct" => CellRangeToolAction.Deconstruct,
				_ => default
			};
			return action != default;
		}
	}
}
#endif
