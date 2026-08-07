using HarmonyLib;
using ProductionLog = ONI_Together.Diagnostics.ProductionLog;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Networking;
using Shared;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for storage-related sync (CounterSideScreen, Storage, ComplexFabricator, FoodStorage)
	/// </summary>

	/// <summary>
	/// Sync signal counter max count
	/// </summary>
	[HarmonyPatch(typeof(CounterSideScreen), nameof(CounterSideScreen.SetMaxCount))]
	public static class CounterSideScreen_SetMaxCount_Patch
	{
		public static bool Prefix(CounterSideScreen __instance, int newValue)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Sync signal counter advanced mode toggle
	/// </summary>
	[HarmonyPatch(typeof(CounterSideScreen), nameof(CounterSideScreen.ToggleAdvanced))]
	public static class CounterSideScreen_ToggleAdvanced_Patch
	{
		public static bool Prefix(CounterSideScreen __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Sync signal counter reset
	/// </summary>
	[HarmonyPatch(typeof(CounterSideScreen), nameof(CounterSideScreen.ResetCounter))]
	public static class CounterSideScreen_ResetCounter_Patch
	{
		public static bool Prefix(CounterSideScreen __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Sync storage sweep-only toggle
	/// </summary>
	[HarmonyPatch(typeof(Storage), nameof(Storage.SetOnlyFetchMarkedItems))]
	public static class Storage_SetOnlyFetchMarkedItems_Patch
	{
		public static bool Prefix(Storage __instance, bool is_set)
		{
			using var _ = Profiler.Scope();

			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					__instance.gameObject, CommandScope.Building, out SyncTargetId target))
				return false;

			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("StorageSweepOnly"),
				Value = is_set ? 1f : 0f,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Boolean
			};

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.storage-sweep", target, packet);
		}
	}

	/// <summary>
	/// Sync fabricator recipe queue changes
	/// </summary>
	[HarmonyPatch(typeof(ComplexFabricator), nameof(ComplexFabricator.SetRecipeQueueCount))]
	public static class ComplexFabricator_SetRecipeQueueCount_Patch
	{
		public static bool Prefix(ComplexFabricator __instance, ComplexRecipe recipe, int count)
		{
			using var _ = Profiler.Scope();

			try
			{
				ProductionLog.Log($"[ComplexFabricator] SetRecipeQueueCount Prefix called: recipe={recipe?.id ?? "null"}, count={count}");

				if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
					return true;
				if (recipe == null) return false;

				if (!NativeWorldProposalTargetCapture.TryCapture(
						__instance.gameObject, CommandScope.Building, out SyncTargetId target))
					return false;

				// Use recipe ID hash and pack count into Value
				var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
				{
					Target = target,
					Cell = Grid.PosToCell(__instance.gameObject),
					ConfigHash = NetworkingHash.ForConfigKey(recipe.id),
					Value = count,
					ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.RecipeQueue
				};

				ProductionLog.Log($"[ComplexFabricator] Sending recipe={recipe.id}, count={count}, Hash={packet.ConfigHash}");

				return WorldProposalSubmission.SubmitBuildingConfiguration(
					"world.config.recipe-queue", target, packet);
			}
			catch (System.Exception ex)
			{
				ProductionLog.Log($"[ComplexFabricator] ERROR in Prefix: {ex.Message}");
				return false;
			}
		}
	}

	/// <summary>
	/// Sync FoodStorage SpicedFoodOnly property changes (when toggled via sidescreen)
	/// </summary>
	[HarmonyPatch(typeof(FoodStorage), "SpicedFoodOnly", MethodType.Setter)]
	public static class FoodStorage_SpicedFoodOnly_Patch
	{
		public static bool Prefix(FoodStorage __instance, bool value)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}
}
