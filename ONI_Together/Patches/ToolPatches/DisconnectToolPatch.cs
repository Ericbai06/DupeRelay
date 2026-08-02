using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches
{
	internal class DisconnectToolPatch
	{

        [HarmonyPatch(typeof(DisconnectTool), nameof(DisconnectTool.OnDragComplete),
            new[] { typeof(Vector3), typeof(Vector3) })]
        public class DisconnectTool_OnDragComplete_Patch
        {
            public static bool Prefix(DisconnectTool __instance, Vector3 downPos, Vector3 upPos)
            {
	            using var _ = Profiler.Scope();

				if (__instance.singleDisconnectMode)
				{
					upPos = __instance.SnapToLine(upPos);
				}
				return ToolProposalSubmission.ShouldRunOriginal(
					CellRangeToolAction.Disconnect,
					() => ToolProposalCapture.TryCreateCellRangeProposal(
						CellRangeToolAction.Disconnect,
						Grid.PosToCell(downPos),
						Grid.PosToCell(upPos),
						new WorldPosition(downPos.x, downPos.y, downPos.z),
						new WorldPosition(upPos.x, upPos.y, upPos.z),
						0, 0, __instance, out CellRangeToolProposal proposal)
							? proposal : null);
			}
        }
	}
}
