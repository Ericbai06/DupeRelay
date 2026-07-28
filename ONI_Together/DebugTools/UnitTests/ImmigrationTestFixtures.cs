using System.Collections.Generic;
using ONI_Together.Networking.Packets.Social;

namespace ONI_Together.DebugTools.UnitTests;

internal static class ImmigrationTestFixtures
{
	internal static ImmigrantOptionEntry ValidCarePackage(
		string packageId = "TestCarePackage") => new()
	{
		EntryType = 1,
		CarePackageId = packageId,
		Quantity = 1.5f,
		CarePackageFacadeId = "TestFacade"
	};

	internal static ImmigrantOptionEntry ValidDuplicant(string name) => new()
	{
		EntryType = 0,
		Name = name,
		PersonalityId = "TestPersonality",
		TraitIds = new List<string> { "TestTrait" },
		StressTraitId = "TestStressTrait",
		JoyTraitId = "TestJoyTrait",
		VoiceIdx = 4,
		StickerType = "TestSticker",
		OutfitOverrideId = string.Empty,
		SkillAptitudes = new Dictionary<string, float> { ["TestSkill"] = 1.5f },
		StartingLevels = new Dictionary<string, int> { ["TestAttribute"] = 2 }
	};
}
