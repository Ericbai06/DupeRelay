using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	[HarmonyPatch(typeof(Assignable), nameof(Assignable.Assign), typeof(IAssignableIdentity))]
	public static class Assignable_Assign_Patch
	{
		public static bool Prefix(Assignable __instance, IAssignableIdentity new_assignee)
		{
			using var _ = Profiler.Scope();
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			return WorldProposalSubmission.SubmitAssignment(
				__instance, new_assignee);
		}
	}

	[HarmonyPatch(typeof(Assignable), nameof(Assignable.Assign), typeof(IAssignableIdentity),
		typeof(AssignableSlotInstance))]
	internal static class Assignable_Assign_SpecificSlot_Patch
	{
		internal static bool Prefix(Assignable __instance, IAssignableIdentity new_assignee,
			AssignableSlotInstance specificSlotInstance)
		{
			using var _ = Profiler.Scope();
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			return WorldProposalSubmission.SubmitAssignment(
				__instance, new_assignee, specificSlotInstance);
		}
	}

	[HarmonyPatch(typeof(Assignable), nameof(Assignable.Unassign))]
	public static class Assignable_Unassign_Patch
	{
		public static bool Prefix(Assignable __instance)
		{
			using var _ = Profiler.Scope();
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			return WorldProposalSubmission.SubmitAssignment(__instance, null);
		}
	}
}
