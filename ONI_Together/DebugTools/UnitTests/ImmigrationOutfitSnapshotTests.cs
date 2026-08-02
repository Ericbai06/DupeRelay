using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Packets.DLC.Cosmetics;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Patches.DLC.Cosmetics;

namespace ONI_Together.DebugTools.UnitTests;

public static class ImmigrationOutfitSnapshotTests
{
	private static OutfitStateData appliedOutfit;

	[UnitTest(
		name: "Immigration: restored outfit snapshot invokes template write with ordered items",
		category: "Networking",
		headlessUnsupportedReason: "Requires loaded clothing outfit resources and template write runtime")]
	public static UnitTestResult OutfitSnapshotInvokesTemplateWrite()
	{
		ImmigrantOptionEntry option = ImmigrationTestFixtures.ValidDuplicant("OutfitApply");
		if (!TryFindOutfitSnapshot(out OutfitSnapshot expected))
			return UnitTestResult.Skip("Requires loaded clothing outfit resources");
		if (!TrySetOutfitSnapshot(ref option, expected, out string failure))
			return UnitTestResult.Fail(failure);
		MethodInfo apply = AccessTools.Method(typeof(OutfitWriteSync),
			name: "TryApply", parameters: new[] { typeof(OutfitStateData) });
		MethodInfo capture = AccessTools.Method(
			typeof(ImmigrationOutfitSnapshotTests),
			nameof(CaptureOutfitApply),
			new[] { typeof(OutfitStateData), typeof(bool).MakeByRefType() });
		if (apply == null || capture == null)
			return UnitTestResult.Fail(
				"Outfit apply harness could not resolve the exact write signature");
		var harmony = new Harmony("oni-together.tests.immigration-outfit-apply");
		try
		{
			appliedOutfit = null;
			harmony.Patch(apply, prefix: new HarmonyMethod(capture));
			bool applied = option.TryApplyOutfitSnapshot();
			bool exact = appliedOutfit != null
				&& appliedOutfit.TargetKind == OutfitTargetKind.Template
				&& appliedOutfit.OutfitId == expected.OutfitId
				&& (int)appliedOutfit.OutfitType == expected.Type
				&& appliedOutfit.ItemIds.SequenceEqual(expected.ItemIds, StringComparer.Ordinal);
			return applied && exact
				? UnitTestResult.Pass("TryApplyOutfitSnapshot writes the template type and ordered item IDs")
				: UnitTestResult.Fail("TryApplyOutfitSnapshot did not emit the exact template outfit payload");
		}
		finally
		{
			appliedOutfit = null;
			harmony.UnpatchAll(harmony.Id);
		}
	}

	[UnitTest(
		name: "Immigration: outfit snapshot wire and baseline preserve ordered item IDs",
		category: "Networking",
		headlessUnsupportedReason: "Requires loaded clothing outfit resources")]
	public static UnitTestResult OutfitSnapshotWireBaselinePreservesOrderedItems()
	{
		ImmigrantOptionEntry option = ImmigrationTestFixtures.ValidDuplicant("OutfitSnapshot");
		if (!TryFindOutfitSnapshot(out OutfitSnapshot expected))
			return UnitTestResult.Skip("Requires loaded clothing outfit resources");
		if (!TrySetOutfitSnapshot(ref option, expected, out string failure))
			return UnitTestResult.Fail(failure);
		ImmigrantOptionEntry copy;
		try { copy = RoundTrip(option); }
		catch (Exception exception) { return UnitTestResult.Fail(exception.Message); }
		var identity = new ImmigrantOfferIdentity(401, 19);
		DeterministicImmigrantOfferState baseline =
			ImmigrantOfferState.CreateSnapshot(identity, new[] { copy });
		try
		{
			if (!ImmigrantOfferState.Restore(baseline))
				return UnitTestResult.Fail("Outfit snapshot baseline was rejected");
			DeterministicImmigrantOfferState restored = ImmigrantOfferState.Capture();
			bool hasWire = TryGetOutfitSnapshot(copy, out OutfitSnapshot wire);
			OutfitSnapshot persisted = default;
			bool hasBaseline = restored.Offers.Count == 1
				&& TryGetOutfitSnapshot(restored.Offers[0], out persisted);
			return copy.ContentEquals(option) && hasWire && Matches(wire, expected)
				&& hasBaseline && Matches(persisted, expected)
				? UnitTestResult.Pass("Outfit type and item IDs retain exact order through wire and baseline restore")
				: UnitTestResult.Fail("Outfit snapshot order or content drifted across wire or baseline restore");
		}
		finally { ImmigrantOfferState.ResetSessionState(); }
	}

	[UnitTest(
		name: "Immigration: selection admission rejects immutable outfit snapshot tampering",
		category: "Networking")]
	public static UnitTestResult OutfitSnapshotAdmissionRejectsTampering()
	{
		ImmigrantOptionEntry offered = ImmigrationTestFixtures.ValidDuplicant("OutfitAdmission");
		var original = new OutfitSnapshot(
			"DeterministicOutfitSnapshot", 0, new[] { "HatA", "HatB" });
		var changed = new OutfitSnapshot(
			original.OutfitId, original.Type, original.ItemIds.Reverse().ToArray());
		if (!TrySetOutfitSnapshot(ref offered, original, out string failure))
			return UnitTestResult.Fail(failure);
		ImmigrantOptionEntry tampered = offered;
		if (!TrySetOutfitSnapshot(ref tampered, changed, out failure))
			return UnitTestResult.Fail(failure);
		return !offered.MatchesOfferIdentity(tampered)
			? UnitTestResult.Pass("Selection identity rejects reordered immutable outfit item IDs")
			: UnitTestResult.Fail("Selection identity admitted a mismatched outfit snapshot");
	}

	private static ImmigrantOptionEntry RoundTrip(ImmigrantOptionEntry option)
	{
		using var stream = new MemoryStream();
		using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
			option.Serialize(writer);
		stream.Position = 0;
		using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
		return ImmigrantOptionEntry.Deserialize(reader);
	}

	private static ImmigrantSelectionPacket Selection(
		ImmigrantOfferIdentity identity, string commitment, ImmigrantOptionEntry option) => new()
	{
		PrintingPodNetId = identity.PrintingPodNetId,
		OfferGeneration = identity.Generation,
		OfferCommitment = commitment,
		SelectedOption = option
	};

	private static bool TrySetOutfitSnapshot(
		ref ImmigrantOptionEntry option, OutfitSnapshot snapshot, out string failure)
	{
		if (!TryField("OutfitOverrideId", typeof(string), out FieldInfo outfitId)
			|| !TryField("OutfitTypeValue", typeof(int), out FieldInfo type)
			|| !TryField("OutfitItemIds", typeof(List<string>), out FieldInfo items))
		{
			failure = "Immigrant option must expose OutfitTypeValue and ordered OutfitItemIds";
			return false;
		}
		object boxed = option;
		outfitId.SetValue(boxed, snapshot.OutfitId);
		type.SetValue(boxed, snapshot.Type);
		items.SetValue(boxed, new List<string>(snapshot.ItemIds));
		option = (ImmigrantOptionEntry)boxed;
		failure = string.Empty;
		return true;
	}

	internal static bool CaptureOutfitApply(OutfitStateData data, ref bool __result)
	{
		appliedOutfit = data == null
			? null
			: new OutfitStateData
			{
				TargetKind = data.TargetKind,
				TargetNetId = data.TargetNetId,
				OutfitId = data.OutfitId,
				OutfitType = data.OutfitType,
				ItemIds = data.ItemIds == null
					? null
					: new List<string>(data.ItemIds),
			};
		__result = data != null;
		return false;
	}

	private static bool TryGetOutfitSnapshot(
		ImmigrantOptionEntry option, out OutfitSnapshot snapshot)
	{
		snapshot = default;
		if (!TryField("OutfitOverrideId", typeof(string), out FieldInfo outfitId)
			|| !TryField("OutfitTypeValue", typeof(int), out FieldInfo type)
			|| !TryField("OutfitItemIds", typeof(List<string>), out FieldInfo items))
			return false;
		object boxed = option;
		if (outfitId.GetValue(boxed) is not string resolvedId
			|| type.GetValue(boxed) is not int outfitType
			|| items.GetValue(boxed) is not List<string> itemIds)
			return false;
		snapshot = new OutfitSnapshot(resolvedId, outfitType, itemIds);
		return true;
	}

	private static bool TryFindOutfitSnapshot(out OutfitSnapshot snapshot)
	{
		snapshot = default;
		try
		{
			var candidates = Db.Get().Permits.ClothingItems.resources
				.Where(item => item != null)
				.GroupBy(item => item.outfitType)
				.FirstOrDefault(group => group.Count() >= 2);
			if (candidates == null)
				return false;
			var items = candidates.Take(2).Select(item => item.Id).ToArray();
			snapshot = new OutfitSnapshot(
				"DeterministicOutfitSnapshot", (int)candidates.Key, items);
			return true;
		}
		catch (Exception) { return false; }
	}

	private static bool TryField(string name, Type type, out FieldInfo field)
	{
		field = AccessTools.Field(typeof(ImmigrantOptionEntry), name);
		return field?.FieldType == type;
	}

	private static bool Matches(OutfitSnapshot left, OutfitSnapshot right)
		=> left.OutfitId == right.OutfitId && left.Type == right.Type
			&& left.ItemIds.SequenceEqual(right.ItemIds, StringComparer.Ordinal);

	private readonly struct OutfitSnapshot
	{
		internal OutfitSnapshot(
			string outfitId, int type, IReadOnlyList<string> itemIds)
		{
			OutfitId = outfitId;
			Type = type;
			ItemIds = itemIds;
		}

		internal string OutfitId { get; }
		internal int Type { get; }
		internal IReadOnlyList<string> ItemIds { get; }
	}
}
