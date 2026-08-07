using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Patches.ToolPatches;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	[HarmonyPatch(typeof(UserMenuScreen), "OnPriorityClicked")]
	public static class UserMenuPriorityPatch
	{
		public static bool Prefix(UserMenuScreen __instance, PrioritySetting priority)
		{
			return ToolProposalSubmission.ShouldRunOriginal(() =>
			{
				if (!ToolProposalCapture.IsValidClientPriority(priority))
					return null;

				GameObject selected = Traverse.Create(__instance)
					.Field("selected").GetValue<GameObject>();
				Prioritizable prioritizable = selected?.GetComponent<Prioritizable>();
				if (prioritizable == null || !prioritizable.IsPrioritizable()
					|| !NativeWorldProposalTargetCapture.TryCapture(
						selected, CommandScope.Entity, out SyncTargetId target))
					return null;

				return new EntityPriorityProposal(
					target,
					new ToolPriority((int)priority.priority_class, priority.priority_value));
			});
		}
	}
}
