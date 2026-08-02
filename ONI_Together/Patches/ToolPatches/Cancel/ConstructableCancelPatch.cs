using HarmonyLib;
using ONI_Together.Networking.Components;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Cancel
{
	[HarmonyPatch(typeof(Constructable), "OnCancel", new[] { typeof(object) })]
	public static class ConstructableCancelPatch
	{
		public static bool Prefix(Constructable __instance, object __0)
		{
			using var _ = Profiler.Scope();
			return ToolProposalSubmission.ShouldRunOriginal(
				BuildingLifecycleAction.CancelConstruction,
				() => ToolProposalCapture.TryCreateBuildingLifecycleProposal(
					__instance?.GetComponent<NetworkIdentity>(),
					BuildingLifecycleAction.CancelConstruction,
					out BuildingLifecycleProposal proposal)
						? proposal : null);
		}
	}
}
