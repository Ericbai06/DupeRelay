using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
using Shared;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for EggIncubator and IncubatorSideScreen synchronization
	/// </summary>

	[HarmonyPatch(typeof(IncubatorSideScreen), nameof(IncubatorSideScreen.SetTarget))]
	public static class IncubatorSideScreen_SetTarget_Patch
	{
		public static void Postfix(IncubatorSideScreen __instance, GameObject target)
		{
			using var _ = Profiler.Scope();

			if (target == null) return;

			var incubator = target.GetComponent<EggIncubator>();
			if (incubator == null) return;

			var originalOnClick = __instance.continuousToggle.onClick;

			__instance.continuousToggle.onClick = delegate
			{
				if (!MultiplayerSession.InSession)
				{
					originalOnClick?.Invoke();
					return;
				}

				var identity = incubator.gameObject.AddOrGet<NetworkIdentity>();
				identity.RegisterIdentity();

				var packet = new BuildingConfigPacket
				{
					NetId = identity.NetId,
					Cell = Grid.PosToCell(incubator.gameObject),
					ConfigHash = NetworkingHash.ForConfigKey("IncubatorAutoReplace"),
					Value = incubator.autoReplaceEntity ? 0f : 1f,
					ConfigType = BuildingConfigType.Boolean
				};

				BuildingConfigPacket.SubmitCommand(packet);

				DebugConsole.Log($"[IncubatorSideScreen] Scheduled autoReplaceEntity={packet.Value > 0.5f}");
			};
		}
	}
}
