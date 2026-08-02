using HarmonyLib;
using ONI_Together.Networking.Components;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Deconstruct
{
	[HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.CancelDeconstruction))]
	public static class DeconstructableCancelPatch
	{
		public static bool Prefix(Deconstructable __instance)
		{
			using var _ = Profiler.Scope();
			return ToolProposalSubmission.ShouldRunOriginal(
				BuildingLifecycleAction.CancelDeconstruction,
				() => ToolProposalCapture.TryCreateBuildingLifecycleProposal(
					__instance?.GetComponent<NetworkIdentity>(),
					BuildingLifecycleAction.CancelDeconstruction,
					out BuildingLifecycleProposal proposal)
						? proposal : null);
		}
	}
}
