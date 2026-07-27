using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.GamePatches
{
	internal static class ManagedDeliverScope
	{
		internal static void Begin(out bool active)
		{
			active = DeterministicSimulation.Active
			         || MultiplayerSession.InSession
			         && MultiplayerSession.IsTransportHost;
			if (active)
				NetworkIdentity.BeginManagedSpawn();
		}

		internal static System.Exception End(System.Exception exception, bool active)
		{
			if (active)
				NetworkIdentity.EndManagedSpawn();
			return exception;
		}

		internal static ulong EnsureLifecycle(NetworkIdentity identity)
		{
			if (identity.NetId == 0)
				identity.RegisterIdentity();
			if (identity.NetId == 0)
				return 0;
			ulong revision = identity.LifecycleRevision;
			if (revision == 0)
			{
				revision = NetworkIdentityRegistry.BeginLifecycle(identity.NetId);
				identity.LifecycleRevision = revision;
			}
			return revision;
		}
	}

	[HarmonyPatch(typeof(MinionStartingStats), nameof(MinionStartingStats.Deliver))]
	public static class MinionDeliverPatch
	{
		public static void Prefix(out bool __state) => ManagedDeliverScope.Begin(out __state);

		public static void Postfix(MinionStartingStats __instance, Vector3 location, ref GameObject __result)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InSession) return;
			if (__result == null) return;

			try
			{
				// Get or add NetworkIdentity
				var identity = __result.AddOrGet<NetworkIdentity>();

				ulong revision = ManagedDeliverScope.EnsureLifecycle(identity);
				if (identity.NetId == 0 || revision == 0)
					return;
				DebugConsole.Log(
					$"[MinionDeliverPatch] Registered lifecycle for {__instance.Name} " +
					$"(NetId: {identity.NetId}, Revision: {revision})");
			}
			catch (System.Exception ex)
			{
				DebugConsole.LogError($"[MinionDeliverPatch] Error: {ex.Message}");
			}
		}

		public static System.Exception Finalizer(System.Exception __exception, bool __state)
			=> ManagedDeliverScope.End(__exception, __state);
	}

	[HarmonyPatch(typeof(CarePackageInfo), nameof(CarePackageInfo.Deliver))]
	public static class CarePackageDeliverPatch
	{
		public static void Prefix(out bool __state) => ManagedDeliverScope.Begin(out __state);

		public static void Postfix(CarePackageInfo __instance, Vector3 location, ref GameObject __result)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InSession) return;
			if (__result == null) return;

			try
			{
				// Get or add NetworkIdentity
				var identity = __result.AddOrGet<NetworkIdentity>();

				ulong revision = ManagedDeliverScope.EnsureLifecycle(identity);
				if (identity.NetId == 0 || revision == 0)
					return;
				DebugConsole.Log(
					$"[CarePackageDeliverPatch] Registered lifecycle for {__instance.id} " +
					$"x{__instance.quantity} (NetId: {identity.NetId}, Revision: {revision})");
			}
			catch (System.Exception ex)
			{
				DebugConsole.LogError($"[CarePackageDeliverPatch] Error: {ex.Message}");
			}
		}

		public static System.Exception Finalizer(System.Exception __exception, bool __state)
			=> ManagedDeliverScope.End(__exception, __state);
	}
}
