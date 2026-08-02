using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches
{
	internal class EmptyPipeToolPatch
	{
		[HarmonyPatch(typeof(EmptyPipeTool), nameof(EmptyPipeTool.OnDragTool),
			new[] { typeof(int), typeof(int) })]
		public class EmptyPipeTool_OnDragTool_Patch
		{
			public static bool Prefix(int cell, int distFromOrigin)
			{
				using var _ = Profiler.Scope();

				return ToolProposalSubmission.ShouldRunOriginal(
					CellRangeToolAction.EmptyPipe,
					() => ToolProposalCapture.TryCreatePointToolProposal(
						CellRangeToolAction.EmptyPipe, cell, distFromOrigin, 0,
						EmptyPipeTool.Instance, out CellRangeToolProposal proposal)
							? proposal : null);
			}
		}
	}
}
