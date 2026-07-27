using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DeterministicAuthorityRemovalContractTests
	{
		[UnitTest(
			name: "Protocol 12 presentation Trigger patch targets only KMonoBehaviour.Trigger(int, object)",
			category: "Determinism")]
		public static UnitTestResult PresentationTriggerTargetsAreClosed()
		{
			// Given
			MethodInfo expected = AccessTools.Method(
				typeof(KMonoBehaviour), nameof(KMonoBehaviour.Trigger),
				new[] { typeof(int), typeof(object) });

			// When
			IReadOnlyCollection<MethodBase> actual = TargetMethods();

			// Then
			ParameterInfo[] parameters = actual.Count == 1
				? actual.Single().GetParameters()
				: Array.Empty<ParameterInfo>();
			bool valid = expected != null && actual.Count == 1
				&& new HashSet<MethodBase>(actual).SetEquals(new[] { expected })
				&& parameters.Length == 2
				&& parameters[0].ParameterType == typeof(int)
				&& parameters[1].ParameterType == typeof(object)
				&& !actual.Single().ContainsGenericParameters;
			return valid
				? UnitTestResult.Pass("Harmony receives only KMonoBehaviour.Trigger(int, object)")
				: UnitTestResult.Fail("Presentation Trigger patch did not resolve exactly one closed Trigger(int, object) seam");
		}

		[UnitTest(
			name: "Protocol 12 simulation patch uses one class-level Harmony target style",
			category: "Determinism")]
		public static UnitTestResult SimulationPatchTargetingStyleIsUnmixed()
		{
			Type patch = typeof(DeterministicSimulationPatch);
			MethodInfo[] methods = patch.GetMethods(
				BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			MethodInfo reverse = AccessTools.Method(patch, "SimEveryTickOriginal");
			bool classTarget = patch.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 1;
			bool methodTarget = methods.Any(method =>
				method.GetCustomAttributes(typeof(HarmonyPatch), false).Length != 0);
			bool dynamicTarget = methods.Any(method =>
				method.Name is "TargetMethod" or "TargetMethods"
				|| method.GetCustomAttributes(false).Any(attribute =>
					attribute is HarmonyTargetMethod || attribute is HarmonyTargetMethods));
			bool reverseOnly = reverse != null
				&& reverse.GetCustomAttributes(typeof(HarmonyReversePatch), false).Length == 1
				&& reverse.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0
				&& !reverse.GetCustomAttributes(false).Any(attribute =>
					attribute is HarmonyTargetMethod || attribute is HarmonyTargetMethods);
			return classTarget && !methodTarget && !dynamicTarget && reverseOnly
				? UnitTestResult.Pass("Simulation patch uses one class target and a reverse-only original call")
				: UnitTestResult.Fail("Simulation patch mixes class, dynamic, or method-level Harmony target styles");
		}

		[UnitTest(
			name: "Protocol 12 does not Harmony-patch UnityEngine.Time getters",
			category: "Determinism")]
		public static UnitTestResult UnityTimeGettersAreNotHarmonyTargets()
		{
			bool hasTimeGetterPatch = typeof(DeterministicSimulationPatch).Assembly
				.GetTypes()
				.SelectMany(HarmonyPatchAttributes)
				.Any(IsUnityTimeGetterPatch);
			return !hasTimeGetterPatch
				? UnitTestResult.Pass("Deterministic time advances from simulation ticks without Time getter patches")
				: UnitTestResult.Fail("A UnityEngine.Time getter is targeted by Harmony");
		}

		[UnitTest(
			name: "Protocol 12 removes legacy authoritative relay suppression and hard-sync authority settings",
			category: "Determinism")]
		public static UnitTestResult LegacyAuthoritySurfacesAreAbsent()
		{
			// Given
			var chat = new ChatMessagePacket();
			bool fannedOut = false;
			var actions = new HostBroadcastPacket.RelayDispatchActions(
				dispatch: static (_, _) => true,
				fanOut: (_, _) => fannedOut = true);

			// When
			bool dispatched = HostBroadcastPacket.DispatchVerifiedRelayAndFanOut(
				chat, new DispatchContext(17, false), actions);
			Type marker = typeof(HostBroadcastPacket).Assembly.GetType(
				"ONI_Together.Networking.Packets.Core.IHostAuthoritativeRelay",
				throwOnError: false);
			bool hardSyncConfigExists = typeof(Configuration).GetProperty(
				"HardSyncOnCycleStart") != null
				|| typeof(ServerSettings).GetProperty("HardSyncAtCycleStart") != null;

			// Then
			bool retained = typeof(DeterministicCommandTimeline) != null
				&& typeof(HostBroadcastReorder<>) != null
				&& typeof(DeterministicTickPacket) != null
				&& AccessTools.Method(
					typeof(PacketSender), "IsSyncBarrierControlForTests") != null;
			return marker == null && dispatched && fannedOut && !hardSyncConfigExists && retained
				? UnitTestResult.Pass("Only deterministic sequencing, reordering, ticks, and barriers remain authoritative")
				: UnitTestResult.Fail("Legacy host-authority marker, fan-out suppression, or hard-sync authority config remains");
		}

		private static IReadOnlyCollection<MethodBase> TargetMethods()
		{
			MethodInfo targetMethods = AccessTools.Method(
				typeof(DeterministicPresentationTriggerPatch), "TargetMethods");
			return ((IEnumerable<MethodBase>)targetMethods.Invoke(null, null)).ToArray();
		}

		private static IEnumerable<CustomAttributeData> HarmonyPatchAttributes(Type type)
		{
			foreach (CustomAttributeData attribute in type.GetCustomAttributesData())
				if (attribute.AttributeType == typeof(HarmonyPatch))
					yield return attribute;
			foreach (MethodInfo method in type.GetMethods(
				BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
				foreach (CustomAttributeData attribute in method.GetCustomAttributesData())
					if (attribute.AttributeType == typeof(HarmonyPatch))
						yield return attribute;
		}

		private static bool IsUnityTimeGetterPatch(CustomAttributeData attribute)
		{
			if (attribute == null)
				return false;
			bool targetsTime = attribute.ConstructorArguments.Any(argument =>
				argument.ArgumentType == typeof(Type) && argument.Value == typeof(UnityEngine.Time));
			bool targetsGetter = attribute.ConstructorArguments.Any(argument =>
				argument.ArgumentType == typeof(MethodType)
				&& argument.Value is int value && (MethodType)value == MethodType.Getter)
				|| attribute.ConstructorArguments.Any(argument =>
					argument.ArgumentType == typeof(string)
					&& argument.Value is string name
					&& name.StartsWith("get_", StringComparison.Ordinal));
			return targetsTime && targetsGetter;
		}
	}
}
