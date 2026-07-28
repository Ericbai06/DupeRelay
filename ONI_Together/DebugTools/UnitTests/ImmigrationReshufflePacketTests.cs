using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ONI_Together.Networking.Packets.Social;

namespace ONI_Together.DebugTools.UnitTests;

public static class ImmigrationReshufflePacketTests
{
	private const string Commitment =
		"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

	[UnitTest(name: "Immigration: reshuffle wire roundtrips immutable target details", category: "Networking", liveSafe: true)]
	public static UnitTestResult WireRoundtripPreservesTargets()
	{
		ImmigrantReshufflePacket copy = Roundtrip(Packet(3, 8));
		bool valid = copy.PrintingPodNetId == 19 && copy.OfferGeneration == 4
			&& copy.OfferCommitment == Commitment && copy.Targets.Count == 2
			&& TargetEquals(copy.Targets[0], 3, ImmigrantReshuffleEntryType.Character,
				true, "athletics", "model-a", "model-b")
			&& TargetEquals(copy.Targets[1], 8, ImmigrantReshuffleEntryType.CarePackage,
				false, string.Empty);
		return valid
			? UnitTestResult.Pass("Reshuffle packet preserves offer identity and target selectors")
			: UnitTestResult.Fail("Reshuffle packet lost an immutable target field");
	}

	[UnitTest(name: "Immigration: reshuffle wire rejects invalid target boundaries", category: "Networking", liveSafe: true)]
	public static UnitTestResult WireBoundsAreRejected()
	{
		bool validMaximum = Roundtrip(ImmigrantReshufflePacket.Create(19, 4,
			Commitment, Enumerable.Range(0, ImmigrantReshufflePacket.MaxTargetCount)
				.Select(index => Character(index, "apt", "model" + index)))).Targets.Count
			== ImmigrantReshufflePacket.MaxTargetCount;
		bool rejected = SerializeRejects(ImmigrantReshufflePacket.Create(19, 4,
			Commitment, Enumerable.Range(0, ImmigrantReshufflePacket.MaxTargetCount + 1)
				.Select(index => Character(index, "apt", "model" + index))))
			&& DeserializeRejects(writer => WritePacket(writer, 0))
			&& DeserializeRejects(writer => WritePacket(writer, 1,
				Target(0, ImmigrantReshuffleEntryType.Character, true, "apt",
					Enumerable.Repeat("model", ImmigrantReshuffleTarget.MaxModelCount + 1))))
			&& DeserializeRejects(writer => WritePacket(writer, 1,
				Target(0, (ImmigrantReshuffleEntryType)9, false, string.Empty)));
		return validMaximum && rejected
			? UnitTestResult.Pass("Reshuffle target count, model count, and entry type are bounded")
			: UnitTestResult.Fail("Reshuffle wire accepted an invalid target boundary");
	}

	[UnitTest(name: "Immigration: reshuffle targets retain strictly increasing stable slots", category: "Determinism", liveSafe: true)]
	public static UnitTestResult StableSlotOrderIsRequired()
	{
		ImmigrantReshufflePacket ordered = Roundtrip(Packet(3, 8));
		bool preserved = ordered.Targets.Select(target => target.OptionIndex)
			.SequenceEqual(new[] { 3, 8 });
		bool rejected = SerializeRejects(Packet(8, 3))
			&& DeserializeRejects(writer => WritePacket(writer, 2,
				Target(3, ImmigrantReshuffleEntryType.Character, false, "apt", ["model"]),
				Target(3, ImmigrantReshuffleEntryType.CarePackage, false, string.Empty)));
		return preserved && rejected
			? UnitTestResult.Pass("Reshuffle targets preserve and enforce stable ascending option slots")
			: UnitTestResult.Fail("Reshuffle wire accepted duplicate or unordered target slots");
	}

	private static ImmigrantReshufflePacket Packet(int first, int second)
		=> ImmigrantReshufflePacket.Create(19, 4, Commitment,
			[Character(first, "athletics", "model-a", "model-b"),
				Target(second, ImmigrantReshuffleEntryType.CarePackage, false, string.Empty)]);

	private static ImmigrantReshuffleTarget Character(
		int index, string aptitude, params string[] models)
		=> Target(index, ImmigrantReshuffleEntryType.Character, true, aptitude, models);

	private static ImmigrantReshuffleTarget Target(
		int index, ImmigrantReshuffleEntryType type, bool starter, string aptitude,
		IEnumerable<string> models = null)
		=> new()
		{
			OptionIndex = index,
			EntryType = type,
			IsStarter = starter,
			GuaranteedAptitudeId = aptitude,
			PermittedModelIds = models?.ToList() ?? new List<string>(),
		};

	private static bool TargetEquals(ImmigrantReshuffleTarget target, int index,
		ImmigrantReshuffleEntryType type, bool starter, string aptitude,
		params string[] models)
		=> target.OptionIndex == index && target.EntryType == type
			&& target.IsStarter == starter && target.GuaranteedAptitudeId == aptitude
			&& target.PermittedModelIds.SequenceEqual(models);

	private static ImmigrantReshufflePacket Roundtrip(ImmigrantReshufflePacket input)
	{
		using var stream = new MemoryStream();
		using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
			input.Serialize(writer);
		stream.Position = 0;
		var output = new ImmigrantReshufflePacket();
		using var reader = new BinaryReader(stream);
		output.Deserialize(reader);
		if (stream.Position != stream.Length)
			throw new InvalidDataException("Reshuffle packet left unread bytes");
		return output;
	}

	private static bool SerializeRejects(ImmigrantReshufflePacket packet)
	{
		try { Roundtrip(packet); return false; }
		catch (InvalidDataException) { return true; }
	}

	private static bool DeserializeRejects(Action<BinaryWriter> write)
	{
		try
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				write(writer);
			stream.Position = 0;
			using var reader = new BinaryReader(stream);
			new ImmigrantReshufflePacket().Deserialize(reader);
			return false;
		}
		catch (InvalidDataException) { return true; }
	}

	private static void WritePacket(BinaryWriter writer, int count,
		params ImmigrantReshuffleTarget[] targets)
	{
		writer.Write(19);
		writer.Write(4);
		writer.Write(Commitment);
		writer.Write(count);
		foreach (ImmigrantReshuffleTarget target in targets)
			WriteTarget(writer, target);
	}

	private static void WriteTarget(BinaryWriter writer, ImmigrantReshuffleTarget target)
	{
		writer.Write(target.OptionIndex);
		writer.Write((byte)target.EntryType);
		writer.Write(target.IsStarter);
		writer.Write(target.GuaranteedAptitudeId);
		writer.Write(target.PermittedModelIds.Count);
		foreach (string model in target.PermittedModelIds)
			writer.Write(model);
	}
}
