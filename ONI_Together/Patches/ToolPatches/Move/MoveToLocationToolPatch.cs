using HarmonyLib;
using ONI_Together.Networking.Components;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Move
{
	[HarmonyPatch(typeof(MoveToLocationTool), "SetMoveToLocation",
		new[] { typeof(int) })]
	public static class MoveToLocationToolPatch
	{
		public static bool Prefix(MoveToLocationTool __instance, int target_cell)
		{
			using var _ = Profiler.Scope();

			return ToolProposalSubmission.ShouldRunOriginal(
				() =>
				{
					var nav = __instance.targetNavigator;
					var movable = __instance.targetMovable;
					var go = nav?.gameObject ?? movable?.gameObject;

					if (go == null
						|| !go.TryGetComponent<NetworkIdentity>(out var identity))
						return null;

					return ToolProposalCapture.TryCreateMoveProposal(
						identity, target_cell, out MoveProposal proposal)
						? proposal
						: null;
				});
		}
	}
}
