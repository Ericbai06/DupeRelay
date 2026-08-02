using HarmonyLib;
using ONI_Together.Networking.Components;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Deconstruct
{
	[HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.QueueDeconstruction),
		new System.Type[] { typeof(bool) })]
	public static class DeconstructableQueuePatch
	{
		public static bool Prefix(Deconstructable __instance, bool userTriggered)
		{
			using var _ = Profiler.Scope();
			if (!userTriggered)
				return true;
			return ToolProposalSubmission.ShouldRunOriginal(
				BuildingLifecycleAction.QueueDeconstruction,
				() => ToolProposalCapture.TryCreateBuildingLifecycleProposal(
					__instance?.GetComponent<NetworkIdentity>(),
					BuildingLifecycleAction.QueueDeconstruction,
					out BuildingLifecycleProposal proposal)
						? proposal : null);
		}
	}
}
