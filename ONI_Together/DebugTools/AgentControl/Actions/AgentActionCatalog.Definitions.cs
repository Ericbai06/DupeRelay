#if DEBUG
using System;
using System.Linq;
using ONI_Together.Multiplayer.GameBridge.Build;
using static ONI_Together.DebugTools.AgentControl.Actions.AgentActionArgs;

namespace ONI_Together.DebugTools.AgentControl.Actions
{
	internal static partial class AgentActionCatalog
	{
		private static AgentActionDescriptor[] CreateDescriptors() =>
		[
			new AgentActionDescriptor(
				"tool.build",
				typeof(BuildProposal),
				Schema(BuildArguments()),
				Array.AsReadOnly(
					BuildArguments().Select(argument => argument.Name).ToArray()),
				"Submit one typed building proposal to local production ingress.",
				TrySubmitBuildProposal),
		];

		private static AgentArgumentSpec[] BuildArguments() =>
		[
			Spec("prefab_id", "string", "Building prefab id."),
			Spec("cell", "integer", "Placement cell."),
			Spec("orientation", "string", "Building orientation.",
				"neutral", "r90", "r180", "r270", "flip_h", "flip_v"),
			Spec("material_tags", "array", "Ordered material tag ids."),
			Spec("facade_id", "string", "Building facade id."),
			Spec("priority_class", "string", "Priority class.",
				"basic", "high", "top_priority"),
			Spec("priority_value", "integer", "Priority value."),
		];
	}
}
#endif
