using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	[HarmonyPatch(typeof(Assignable), nameof(Assignable.OnSpawn))]
	public static class Assignable_OnSpawn_Patch
	{
		public static void Postfix(Assignable __instance)
		{
			using var _ = Profiler.Scope();
			NetworkIdentity identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();
		}
	}

	[HarmonyPatch(typeof(Assignable), nameof(Assignable.Assign), typeof(IAssignableIdentity))]
	public static class Assignable_Assign_Patch
	{
		public static bool Prefix(Assignable __instance, IAssignableIdentity new_assignee)
		{
			using var _ = Profiler.Scope();
			if (ShouldRunLocally(MultiplayerSession.InSession, AssignmentSync.IsApplying))
				return true;
			AssignmentSync.SendRequest(__instance, new_assignee);
			return false;
		}

		internal static bool ShouldRunLocally(bool inSession, bool isApplying)
			=> !inSession || isApplying;
	}

	[HarmonyPatch(typeof(Assignable), nameof(Assignable.Assign), typeof(IAssignableIdentity),
		typeof(AssignableSlotInstance))]
	internal static class Assignable_Assign_SpecificSlot_Patch
	{
		internal static bool Prefix(Assignable __instance, IAssignableIdentity new_assignee,
			AssignableSlotInstance specificSlotInstance)
		{
			using var _ = Profiler.Scope();
			if (ShouldRunLocally(MultiplayerSession.InSession, AssignmentSync.IsApplying))
				return true;
			AssignmentSync.SendRequest(__instance, new_assignee, specificSlotInstance);
			return false;
		}

		internal static bool ShouldRunLocally(bool inSession, bool isApplying)
			=> Assignable_Assign_Patch.ShouldRunLocally(inSession, isApplying);
	}

	[HarmonyPatch(typeof(Assignable), nameof(Assignable.Unassign))]
	public static class Assignable_Unassign_Patch
	{
		public static bool Prefix(Assignable __instance)
		{
			using var _ = Profiler.Scope();
			if (Assignable_Assign_Patch.ShouldRunLocally(
				    MultiplayerSession.InSession, AssignmentSync.IsApplying))
				return true;
			AssignmentSync.SendRequest(__instance, null);
			return false;
		}
	}
}
