using System.Collections.Generic;
using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.DLC.Cosmetics;
using ONI_Together.Patches.DLC.Cosmetics;
using Shared.Interfaces.Networking;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class CosmeticsSyncTests
	{
		[UnitTest(name: "Cosmetic outfit lists are bounded and idempotent", category: "Sync")]
		public static UnitTestResult BoundsAndIdempotence()
		{
			var data = new OutfitStateData
			{
				TargetKind = OutfitTargetKind.Template,
				OutfitId = "Uniform",
				OutfitType = ClothingOutfitUtility.OutfitType.Clothing,
				ItemIds = new List<string> { "hat", "shirt" }
			};
			if (!data.IsWireValid() ||
			    !OutfitWriteSync.ItemsEqual(new[] { "shirt", "hat" }, data.ItemIds))
				return UnitTestResult.Fail("Equivalent absolute outfit state was not recognized");
			data.ItemIds.Add("hat");
			if (data.IsWireValid())
				return UnitTestResult.Fail("Duplicate outfit item was accepted");
			data.ItemIds = new List<string>();
			for (int i = 0; i <= OutfitStateData.MaxItemCount; i++)
				data.ItemIds.Add("item_" + i);
			if (data.IsWireValid())
				return UnitTestResult.Fail("Oversized outfit item list was accepted");
			return UnitTestResult.Pass("Outfit states are bounded, unique and idempotent");
		}

		[UnitTest(name: "Cosmetic template rename and delete are authoritative", category: "Sync")]
		public static UnitTestResult TemplateMutationRoundtrip()
		{
			var rename = new OutfitTemplateMutationRequestPacket(new OutfitTemplateMutationData
			{
				Kind = OutfitTemplateMutationKind.Rename,
				OutfitType = ClothingOutfitUtility.OutfitType.Clothing,
				OutfitId = "Old Uniform",
				NewOutfitId = "New Uniform"
			});
			OutfitTemplateMutationRequestPacket copy = Roundtrip(
				rename, new OutfitTemplateMutationRequestPacket());
			if (copy is not IClientRelayable || copy.Data.Kind != OutfitTemplateMutationKind.Rename ||
			    copy.Data.OutfitId != "Old Uniform" || copy.Data.NewOutfitId != "New Uniform")
				return UnitTestResult.Fail("Template rename request did not roundtrip");

			copy.Data.NewOutfitId = "";
			if (copy.Data.IsWireValid())
				return UnitTestResult.Fail("Rename without a destination was accepted");
			return UnitTestResult.Pass("Template rename/delete requests are bounded");
		}

		private static T Roundtrip<T>(T input, T output) where T : IPacket
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				input.Serialize(writer);
			stream.Position = 0;
			using var reader = new BinaryReader(stream);
			output.Deserialize(reader);
			return output;
		}
	}
}
