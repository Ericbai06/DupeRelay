using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.U59.Harmony;

namespace ONI_Together.Patches.World.SideScreen
{
	[HarmonyPatch(typeof(AssignmentGroupController), nameof(AssignmentGroupController.SetMember))]
	internal static class AssignmentGroupController_SetMember_Patch
	{
		internal static bool Prefix(
			AssignmentGroupController __instance,
			MinionAssignablesProxy minion,
			bool isAllowed)
		{
			return !U59HarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}
}
