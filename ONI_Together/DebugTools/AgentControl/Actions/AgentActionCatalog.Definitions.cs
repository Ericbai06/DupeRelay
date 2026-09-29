#if DEBUG
using System;
using System.Linq;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.World;
using static ONI_Together.DebugTools.AgentControl.Actions.AgentActionArgs;

namespace ONI_Together.DebugTools.AgentControl.Actions
{
	internal static partial class AgentActionCatalog
	{
		private static AgentActionDescriptor[] CreateDescriptors() =>
		[
			new AgentActionDescriptor(
				"tool.build",
				ToolContractIds.BuildProposal,
				typeof(BuildProposal),
				Schema(BuildArguments()),
				Array.AsReadOnly(
					BuildArguments().Select(argument => argument.Name).ToArray()),
				"Submit one typed building proposal to local production ingress.",
				TrySubmitBuildProposal),
			new AgentActionDescriptor(
				"tool.cell_range",
				ToolContractIds.CellRangeProposal,
				typeof(CellRangeToolProposal),
				Schema(CellRangeArguments()),
				Array.AsReadOnly(
					CellRangeArguments().Select(argument => argument.Name).ToArray()),
				"Submit one typed cell-range tool proposal (dig, cancel, clear,"
				+ " deconstruct, disinfect, empty pipe, harvest, mop, priority,"
				+ " attack, capture, disconnect) to local production ingress.",
				TrySubmitCellRangeProposal),
			new AgentActionDescriptor(
				"world.speed",
				WorldContractIds.GameplaySpeedProposal.Value,
				typeof(GameplaySpeedProposal),
				Schema(SpeedArguments()),
				Array.AsReadOnly(
					SpeedArguments().Select(argument => argument.Name).ToArray()),
				"Submit the same gameplay speed proposal as the in-game speed controls.",
				TrySubmitSpeedProposal),
		];

		private static AgentArgumentSpec[] SpeedArguments() =>
		[
			Spec("speed", "string", "Pause or resume at the selected game speed.",
				"paused", "resume"),
		];

		private static AgentArgumentSpec[] CellRangeArguments() =>
		[
			Spec("action", "string", "Cell-range tool action.",
				"attack", "capture", "cancel", "clear", "dig", "disconnect",
				"disinfect", "empty_pipe", "harvest", "mop", "cell_priority",
				"deconstruct"),
			Spec("cell_start", "integer", "One corner of the dragged range."),
			Spec("cell_end", "integer", "The opposite corner of the dragged range."),
			Spec("distance_from_origin", "integer",
				"Drag distance the tool reports; 0 for a single-cell use."),
			Spec("animation_delay", "integer", "Tool animation delay; 0 for none."),
			Spec("priority_class", "string", "Priority class.",
				"basic", "high", "top_priority"),
			Spec("priority_value", "integer", "Priority value."),
			Spec("enabled_filters", "array",
				"Exact enabled filter keys, such as ALL or DIGPLACER; empty disables all filters on filtered tools."),
		];

		private static AgentArgumentSpec[] BuildArguments() =>
		[
			Spec("prefab_id", "string", "Building prefab id."),
			Spec("cell", "integer", "Placement cell."),
			Spec("orientation", "string", "Building orientation.",
				"neutral", "r90", "r180", "r270", "flip_h", "flip_v"),
			Spec("material_tags", "array", "Ordered material tag ids."),
			Spec("facade_id", "string",
				"Building facade id; empty means the default facade."),
			Spec("priority_class", "string", "Priority class.",
				"basic", "high", "top_priority"),
			Spec("priority_value", "integer", "Priority value."),
		];
	}
}
#endif
