using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests;

public static class ImmigrationPresentationLifecycleContractTests
{
	[UnitTest(
		name: "Immigration: restored character activation suppresses vanilla OnCmpEnable RNG path",
		category: "StaticContract")]
	public static UnitTestResult RestoredCharacterActivationIsIntercepted()
	{
		MethodInfo target = AccessTools.Method(typeof(CharacterContainer), "OnCmpEnable");
		MethodInfo prefix = Method(typeof(ImmigrantCharacterEnablePatch), "Prefix");
		MethodInfo handler = Method(typeof(ImmigrantOfferState), "TryHandleContainerEnable",
			typeof(CharacterContainer));
		bool valid = target != null && prefix?.ReturnType == typeof(bool)
			&& typeof(ImmigrantCharacterEnablePatch)
				.GetCustomAttributes(typeof(HarmonyPatch), false).Any()
			&& ReflectionExecutionGraph.Reaches(prefix, handler);
		return valid
			? UnitTestResult.Pass("Preinitialized character activation is intercepted before vanilla OnCmpEnable")
			: UnitTestResult.Fail("Character OnCmpEnable prefix no longer routes restored containers to the deterministic handler");
	}

	[UnitTest(
		name: "Immigration: restored activation configures deterministic animation offsets",
		category: "StaticContract")]
	public static UnitTestResult RestoredActivationAvoidsRandomAnimationOffsets()
	{
		MethodInfo handler = Method(typeof(ImmigrantOfferState), "TryHandleContainerEnable",
			typeof(CharacterContainer));
		MethodInfo offsets = Method(typeof(ImmigrantOfferState), "SetDeterministicAnimationOffsets");
		MethodInfo vanillaAnimator = AccessTools.Method(typeof(CharacterContainer), "SetAnimator");
		bool valid = handler != null && offsets != null
			&& ReflectionExecutionGraph.Reaches(handler, offsets)
			&& !ReflectionExecutionGraph.Reaches(handler, vanillaAnimator);
		return valid
			? UnitTestResult.Pass("Restored activation avoids CharacterContainer.SetAnimator and fixes loop offsets")
			: UnitTestResult.Fail("Restored activation can re-enter the vanilla random animation path");
	}

	[UnitTest(
		name: "Immigration: selected snapshot materializes duplicant without generator or deck mutation",
		category: "StaticContract")]
	public static UnitTestResult SnapshotDeliveryAvoidsRandomStatGeneration()
	{
		MethodInfo delivery = Method(typeof(ImmigrantOptionEntry), "ToGameDeliverable");
		MethodInfo factory = Method(typeof(ImmigrantOfferState), "TryCreateDuplicantStats",
			typeof(ImmigrantOptionEntry), typeof(MinionStartingStats).MakeByRefType());
		bool factoryRoute = ReflectionExecutionGraph.Reaches(delivery, factory);
		bool constructorFree = !ReflectionExecutionGraph.ReachesConstructor(
			delivery, typeof(MinionStartingStats));
		bool noGenerator = !typeof(MinionStartingStats).GetMethods(AllMethods)
			.Where(method => method.Name is "GenerateStats" or "GenerateTraits")
			.Any(method => ReflectionExecutionGraph.Reaches(delivery, method));
		return factoryRoute && constructorFree && noGenerator
			? UnitTestResult.Pass("Committed snapshot delivery uses the constructor-free restored stats factory")
			: UnitTestResult.Fail("Selected snapshot delivery can regenerate duplicant stats or mutate active decks");
	}

	[UnitTest(
		name: "Immigration: restored containers use normal controller and outfit-selector setup",
		category: "StaticContract")]
	public static UnitTestResult RestoredContainersUseControllerAndSelectorContracts()
	{
		MethodInfo rehydrate = Method(typeof(ImmigrantOfferState), "TryCreateRestoredDuplicant");
		MethodInfo bind = Method(typeof(ImmigrantOfferState), "BindRestoredController",
			typeof(ImmigrantScreen), typeof(CharacterContainer));
		MethodInfo preview = Method(typeof(ImmigrantOfferState), "BindRestoredDuplicantPreview");
		MethodInfo selector = Method(typeof(ImmigrantOfferState), "InitializeRestoredOutfitSelector");
		MethodInfo controller = AccessTools.Method(typeof(CharacterContainer), "SetController");
		bool valid = ReflectionExecutionGraph.Reaches(rehydrate, bind)
			&& ReflectionExecutionGraph.Reaches(rehydrate, preview)
			&& ReflectionExecutionGraph.Reaches(bind, controller)
			&& ReflectionExecutionGraph.Reaches(preview, selector);
		return valid
			? UnitTestResult.Pass("Restored containers retain controller subscriptions and normal outfit selector setup")
			: UnitTestResult.Fail("Restored container bypasses controller or outfit selector initialization");
	}

	private const BindingFlags AllMethods = BindingFlags.Public
		| BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

	private static MethodInfo Method(Type type, string name, params Type[] parameters)
		=> parameters.Length == 0
			? type.GetMethods(AllMethods).SingleOrDefault(method => method.Name == name)
			: AccessTools.Method(type, name, parameters);
}
