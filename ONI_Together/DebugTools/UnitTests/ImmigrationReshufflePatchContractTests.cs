using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Social;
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

	[UnitTest(
		name: "Immigration: reshuffle validates every native result before staging or committing",
		category: "StaticContract")]
	public static UnitTestResult ReshuffleStagesOnlyValidatedNativeResults()
	{
		MethodInfo reshuffle = AccessTools.Method(typeof(ImmigrantOfferState),
			"TryReshuffle");
		MethodInfo apply = AccessTools.Method(typeof(ImmigrantOfferState),
			"ApplyReshuffle");
		MethodInfo valid = AccessTools.Method(typeof(ImmigrantOptionEntry),
			"HasValidWireShape");
		MethodInfo add = AccessTools.Method(typeof(List<ImmigrantOfferReplacement>),
			nameof(List<ImmigrantOfferReplacement>.Add));
		MethodInfo commit = AccessTools.Method(typeof(ImmigrantOfferState),
			"TryApplyReshuffleTransaction");
		if (reshuffle == null || apply == null || valid == null || add == null || commit == null)
			return UnitTestResult.Fail("Could not resolve reshuffle apply, validation, staging, and commit methods");
		IReadOnlyList<ReflectedIlInstruction> il =
			ReflectionExecutionGraph.ReadInstructions(reshuffle);
		int applied = CallIndex(il, apply);
		int validated = CallIndex(il, valid);
		int staged = CallIndex(il, add);
		int committed = CallIndex(il, commit);
		int guard = ConditionalBetween(il, validated, staged);
		bool ordered = applied >= 0 && applied < validated && validated < staged
			&& staged < committed;
		bool immediateValidation = NoMethodCallBetween(il, applied, validated);
		bool failFast = IsFailFastGuard(il, guard, staged);
		bool loopsBeforeCommit = il.Skip(staged + 1).Take(committed - staged - 1)
			.Any(instruction => (instruction.Code.FlowControl == FlowControl.Branch
					|| instruction.Code.FlowControl == FlowControl.Cond_Branch)
				&& instruction.Operand is int target
				&& target <= il[applied].Offset);
		bool singleCommit = CallCount(il, commit) == 1;
		return ordered && immediateValidation && failFast && loopsBeforeCommit && singleCommit
			? UnitTestResult.Pass("Each native reshuffle result is wire-validated before staging; one transaction commits after the loop")
			: UnitTestResult.Fail("Reshuffle must validate each native result and fail before staging or the next iteration");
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

	private static int CallIndex(
		IReadOnlyList<ReflectedIlInstruction> instructions, MethodInfo method)
		=> instructions.ToList().FindIndex(instruction =>
			instruction.Operand is MethodInfo called
			&& ReflectionExecutionGraph.Same(called, method));

	private static int CallCount(
		IReadOnlyList<ReflectedIlInstruction> instructions, MethodInfo method)
		=> instructions.Count(instruction => instruction.Operand is MethodInfo called
			&& ReflectionExecutionGraph.Same(called, method));

	private static bool NoMethodCallBetween(
		IReadOnlyList<ReflectedIlInstruction> instructions, int start, int end)
		=> start >= 0 && end > start && !instructions.Skip(start + 1)
			.Take(end - start - 1).Any(instruction => instruction.Operand is MethodInfo);

	private static int ConditionalBetween(
		IReadOnlyList<ReflectedIlInstruction> instructions, int start, int end)
	{
		for (int index = start + 1; index >= 0 && index < end; index++)
			if (instructions[index].Code.FlowControl == FlowControl.Cond_Branch)
				return index;
		return -1;
	}

	private static bool IsFailFastGuard(
		IReadOnlyList<ReflectedIlInstruction> instructions, int guard, int staged)
	{
		if (guard < 0)
			return false;
		OpCode code = instructions[guard].Code;
		if ((code != OpCodes.Brtrue && code != OpCodes.Brtrue_S)
			|| instructions[guard].Operand is not int target)
			return false;
		int resume = instructions.ToList().FindIndex(instruction => instruction.Offset == target);
		return resume > guard && resume <= staged
			&& instructions.Skip(guard + 1).Take(resume - guard - 1)
				.Any(instruction => instruction.Code == OpCodes.Throw);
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
