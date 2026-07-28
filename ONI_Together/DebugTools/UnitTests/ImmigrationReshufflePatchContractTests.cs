using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;

namespace ONI_Together.DebugTools.UnitTests;

public static class ImmigrationReshufflePatchContractTests
{
	[UnitTest(
		name: "Immigration: every interactive reshuffle entry is session-prefix intercepted",
		category: "StaticContract")]
	public static UnitTestResult EveryInteractiveReshuffleIsIntercepted()
	{
		IReadOnlyList<MethodInfo> entries = RequiredEntries().ToArray();
		string[] missing = entries.Where(entry => !HasSchedulingPrefix(entry))
			.Select(Describe).ToArray();
		if (entries.Count == 0)
			return UnitTestResult.Fail("Could not discover the game reshuffle and selector entries");
		return missing.Length == 0
			? UnitTestResult.Pass("All Character/Care reshuffle and archetype selectors have scheduling Prefixes")
			: UnitTestResult.Fail("Missing deterministic reshuffle Prefix: "
				+ string.Join(", ", missing));
	}

	[UnitTest(
		name: "Immigration: ReshuffleAll schedules one immutable batch command",
		category: "StaticContract")]
	public static UnitTestResult ReshuffleAllUsesBatchCommand()
	{
		MethodInfo entry = AccessTools.Method(typeof(MinionSelectScreen), "ReshuffleAll");
		MethodInfo prefix = PrefixesFor(entry).SingleOrDefault();
		Type packet = BatchPacketType();
		bool valid = entry != null && prefix != null && packet != null
			&& typeof(IDeterministicGameCommand).IsAssignableFrom(packet)
			&& HasTargetList(packet)
			&& ReflectionExecutionGraph.ReachesType(prefix, packet)
			&& ReflectionExecutionGraph.ReachesPacketSender(prefix);
		return valid
			? UnitTestResult.Pass("ReshuffleAll emits one deterministic packet carrying immutable targets")
			: UnitTestResult.Fail("ReshuffleAll must route through one ImmigrantReshufflePacket target list");
	}

	private static IEnumerable<MethodInfo> RequiredEntries()
	{
		foreach (Type type in new[]
		         {
			         typeof(CharacterContainer), typeof(CarePackageContainer),
			         typeof(MinionSelectScreen)
		         })
			foreach (MethodInfo method in type.GetMethods(AllMethods))
				if (IsInteractiveEntry(method))
					yield return method;
	}

	private static bool IsInteractiveEntry(MethodInfo method)
		=> method.Name is "Reshuffle" or "ReshuffleAll"
			or "OnArchetypeEntryClick" or "OnModelEntryClick";

	private static bool HasSchedulingPrefix(MethodInfo entry)
		=> PrefixesFor(entry).Any(prefix => prefix.ReturnType == typeof(bool)
			&& ReflectionExecutionGraph.ReachesPacketSender(prefix));

	private static IEnumerable<MethodInfo> PrefixesFor(MethodInfo target)
	{
		if (target == null)
			yield break;
		foreach (Type type in typeof(ImmigrationReshufflePatchContractTests).Assembly.GetTypes())
		{
			if (!Targets(type, target))
				continue;
			MethodInfo prefix = AccessTools.Method(type, "Prefix");
			if (prefix != null)
				yield return prefix;
		}
	}

	private static bool Targets(Type patchType, MethodInfo target)
		=> patchType.GetCustomAttributes(typeof(HarmonyPatch), false)
			.Cast<HarmonyPatch>().Any(patch => TargetMatches(patch, target));

	private static bool TargetMatches(HarmonyPatch patch, MethodInfo target)
	{
		object info = ReadMember(patch, "info");
		return ReadMember(info, "declaringType") as Type == target.DeclaringType
			&& string.Equals(ReadMember(info, "methodName") as string, target.Name,
				StringComparison.Ordinal);
	}

	private static object ReadMember(object value, string name)
	{
		if (value == null)
			return null;
		Type type = value.GetType();
		return type.GetField(name, AllMethods)?.GetValue(value)
			?? type.GetProperty(name, AllMethods)?.GetValue(value);
	}

	private static string Describe(MethodInfo method)
		=> method.DeclaringType.Name + "." + method.Name;

	private static Type BatchPacketType()
		=> typeof(ImmigrationReshufflePatchContractTests).Assembly.GetTypes()
			.SingleOrDefault(type => type.Name == "ImmigrantReshufflePacket");

	private static bool HasTargetList(Type packet)
		=> packet.GetMembers(AllMethods).Any(member => member switch
		{
			FieldInfo field => IsTargetList(field.FieldType),
			PropertyInfo property => IsTargetList(property.PropertyType),
			_ => false,
		});

	private static bool IsTargetList(Type type)
		=> type.IsGenericType
			&& type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)
			&& type.GetGenericArguments()[0].Name == "ImmigrantReshuffleTarget";

	private const BindingFlags AllMethods = BindingFlags.Public
		| BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
}
