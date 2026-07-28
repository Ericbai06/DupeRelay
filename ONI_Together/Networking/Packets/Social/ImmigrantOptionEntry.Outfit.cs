using ONI_Together.Networking.Packets.DLC.Cosmetics;
using ONI_Together.Patches.DLC.Cosmetics;
using System;
using System.Collections.Generic;

namespace ONI_Together.Networking.Packets.Social
{
	public partial struct ImmigrantOptionEntry
	{
		internal const int MaxOutfitItems = OutfitStateData.MaxItemCount;
		internal const int MaxOutfitIdLength = OutfitStateData.MaxOutfitIdLength;
		internal const int MaxOutfitItemIdLength = OutfitStateData.MaxItemIdLength;

		private bool TryCaptureOutfitSnapshot()
		{
			OutfitTypeValue = -1;
			OutfitItemIds = new List<string>();
			if (string.IsNullOrEmpty(OutfitOverrideId))
				return true;
			Option<ClothingOutfitTarget> option =
				ClothingOutfitTarget.TryFromTemplateId(OutfitOverrideId);
			if (!option.HasValue
			    || !OutfitWriteSync.TryCapture(option.Value, out OutfitStateData data)
			    || data.TargetKind != OutfitTargetKind.Template
			    || !string.Equals(data.OutfitId, OutfitOverrideId,
				    StringComparison.Ordinal))
				return false;
			OutfitTypeValue = (int)data.OutfitType;
			OutfitItemIds = new List<string>(data.ItemIds);
			return HasValidOutfitSnapshot();
		}

		internal bool TryApplyOutfitSnapshot()
		{
			if (string.IsNullOrEmpty(OutfitOverrideId))
				return HasValidOutfitSnapshot();
			if (!HasValidOutfitSnapshot())
				return false;
			return OutfitWriteSync.TryApply(new OutfitStateData
			{
				TargetKind = OutfitTargetKind.Template,
				OutfitId = OutfitOverrideId,
				OutfitType = (ClothingOutfitUtility.OutfitType)OutfitTypeValue,
				ItemIds = new List<string>(OutfitItemIds),
			});
		}

		private bool HasValidOutfitSnapshot()
		{
			if (string.IsNullOrEmpty(OutfitOverrideId))
				return OutfitTypeValue == -1
				       && OutfitItemIds is { Count: 0 };
			if (OutfitOverrideId.Length > MaxOutfitIdLength
			    || OutfitTypeValue < 0
			    || OutfitTypeValue >= (int)ClothingOutfitUtility.OutfitType.LENGTH
			    || OutfitItemIds == null
			    || OutfitItemIds.Count > MaxOutfitItems)
				return false;
			var seen = new HashSet<string>(StringComparer.Ordinal);
			var outfitType = (ClothingOutfitUtility.OutfitType)OutfitTypeValue;
			foreach (string itemId in OutfitItemIds)
			{
				Database.ClothingItemResource item =
					Db.Get().Permits.ClothingItems.TryGet(itemId);
				if (string.IsNullOrEmpty(itemId)
				    || itemId.Length > MaxOutfitItemIdLength
				    || !seen.Add(itemId)
				    || item == null
				    || item.outfitType != outfitType)
					return false;
			}
			return true;
		}
	}
}
