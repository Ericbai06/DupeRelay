using System.Collections.Generic;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.DLC.Cosmetics;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Patches.Social;
using NetworkOutfitTemplateMutationKind =
	ONI_Together.Networking.Packets.DLC.Cosmetics.OutfitTemplateMutationKind;
using SocialOutfitTemplateMutationKind =
	ONI_Together.Multiplayer.GameBridge.Social.OutfitTemplateMutationKind;

namespace ONI_Together.Patches.DLC.Cosmetics
{
	internal static class CosmeticsSyncGuard
	{
		private static int _applyDepth;
		internal static bool IsApplying => _applyDepth > 0;

		public static void ResetSessionState() => _applyDepth = 0;

		internal static void Run(System.Action action)
		{
			_applyDepth++;
			try
			{
				action();
			}
			finally
			{
				_applyDepth--;
			}
		}
	}

	internal static class OutfitWriteSync
	{
		internal static bool TryBuildData(
			ClothingOutfitTarget target,
			ClothingOutfitUtility.OutfitType outfitType,
			IEnumerable<string> itemIds,
			out OutfitStateData data,
			out SyncTargetId minionTarget,
			out string outfitId)
		{
			data = null;
			minionTarget = null;
			outfitId = string.Empty;
			if (!TryIdentifyTarget(target, out minionTarget, out outfitId))
				return false;
			data = new OutfitStateData
			{
				OutfitType = outfitType,
				ItemIds = itemIds == null ? new List<string>() : new List<string>(itemIds)
			};
			return data.IsWireValid();
		}

		internal static bool TryCapture(ClothingOutfitTarget target, out OutfitStateData data)
			=> TryBuildData(target, target.OutfitType, target.ReadItems(), out data,
				out _, out _);

		internal static bool ItemsEqual(IReadOnlyCollection<string> current, IReadOnlyCollection<string> target)
		{
			if (current == null || target == null || current.Count != target.Count)
				return false;
			var currentSet = new HashSet<string>(current, System.StringComparer.Ordinal);
			foreach (string item in target)
			{
				if (!currentSet.Contains(item))
					return false;
			}
			return true;
		}

		internal static bool SendRequest(
			ClothingOutfitTarget target,
			ClothingOutfitUtility.OutfitType outfitType,
			string[] items)
		{
			if (!TryBuildData(target, outfitType, items, out OutfitStateData data,
				    out SyncTargetId minionTarget, out string outfitId))
				return false;
			var outfit = new OutfitStateValue(data.OutfitType.ToString(), data.ItemIds);
			if (minionTarget != null)
				return SocialProposalSubmission.ShouldRunOriginal(
					SocialProposalSubmission.RequireBindings().OutfitItems,
					SocialContractIds.MinionOutfitProposal,
					new MinionOutfitProposal(minionTarget, outfit));
			return SocialProposalSubmission.ShouldRunOriginal(
				SocialProposalSubmission.RequireBindings().OutfitItems,
				SocialContractIds.OutfitTemplateWriteProposal,
				new OutfitTemplateWriteProposal(outfitId, outfit));
		}

		private static bool TryIdentifyTarget(
			ClothingOutfitTarget target,
			out SyncTargetId minionTarget,
			out string outfitId)
		{
			minionTarget = null;
			outfitId = "";
			if (target.Is<ClothingOutfitTarget.MinionInstance>(out var minion))
				return SocialProposalSubmission.TryCapture(
					minion.minionInstance, CommandScope.Entity, out minionTarget);
			if (!target.Is<ClothingOutfitTarget.UserAuthoredTemplate>())
				return false;
			outfitId = target.OutfitId;
			return !string.IsNullOrEmpty(outfitId);
		}

	}

	internal static class OutfitTemplateMutationSync
	{
		internal static bool SendRequest(
			OutfitTemplateMutationData data,
			bool deleting)
		{
			if (!data.IsWireValid())
				return false;
			var proposal = new OutfitTemplateMutationProposal(
				data.Kind == NetworkOutfitTemplateMutationKind.Rename
					? SocialOutfitTemplateMutationKind.Rename
					: SocialOutfitTemplateMutationKind.Delete,
				data.OutfitType.ToString(),
				data.OutfitId,
				data.NewOutfitId);
			return SocialProposalSubmission.ShouldRunOriginal(
				deleting
					? SocialProposalSubmission.RequireBindings().OutfitDelete
					: SocialProposalSubmission.RequireBindings().OutfitName,
				SocialContractIds.OutfitTemplateMutationProposal,
				proposal);
		}

	}

	[HarmonyPatch(typeof(ClothingOutfitTarget), nameof(ClothingOutfitTarget.WriteItems))]
	internal static class ClothingOutfitWriteItemsPatch
	{
		internal static bool Prefix(
			ClothingOutfitTarget __instance,
			ClothingOutfitUtility.OutfitType outfitType,
			string[] items)
		{
			if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
				    out RuntimeSessionStatus status) || !status.IsLive)
				return true;
			return OutfitWriteSync.SendRequest(__instance, outfitType, items);
		}
	}

	internal sealed class OutfitTemplateMutationPatchState
	{
		internal OutfitTemplateMutationData Data;
	}

	[HarmonyPatch(typeof(ClothingOutfitTarget), nameof(ClothingOutfitTarget.WriteName))]
	internal static class ClothingOutfitWriteNamePatch
	{
		internal static bool Prefix(
			ClothingOutfitTarget __instance,
			string name,
			out OutfitTemplateMutationPatchState __state)
		{
			__state = OutfitTemplateMutationPatchHelper.BuildState(
				__instance, NetworkOutfitTemplateMutationKind.Rename, name);
			if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
				    out RuntimeSessionStatus status) || !status.IsLive)
				return true;
			return __state?.Data != null
				&& OutfitTemplateMutationSync.SendRequest(__state.Data, false);
		}
	}

	[HarmonyPatch(typeof(ClothingOutfitTarget), nameof(ClothingOutfitTarget.Delete))]
	internal static class ClothingOutfitDeletePatch
	{
		internal static bool Prefix(
			ClothingOutfitTarget __instance,
			out OutfitTemplateMutationPatchState __state)
		{
			__state = OutfitTemplateMutationPatchHelper.BuildState(
				__instance, NetworkOutfitTemplateMutationKind.Delete, "");
			if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
				    out RuntimeSessionStatus status) || !status.IsLive)
				return true;
			return __state?.Data != null
				&& OutfitTemplateMutationSync.SendRequest(__state.Data, true);
		}
	}

	internal static class OutfitTemplateMutationPatchHelper
	{
		internal static OutfitTemplateMutationPatchState BuildState(
			ClothingOutfitTarget target,
			NetworkOutfitTemplateMutationKind kind,
			string newId)
		{
			if (!target.Is<ClothingOutfitTarget.UserAuthoredTemplate>())
				return null;
			return new OutfitTemplateMutationPatchState
			{
				Data = new OutfitTemplateMutationData
				{
					Kind = kind,
					OutfitType = target.OutfitType,
					OutfitId = target.OutfitId,
					NewOutfitId = newId ?? ""
				}
			};
		}
	}
}
