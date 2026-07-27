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
	/// Patches for player-controlled toggle switches using the side screen.
	/// Uses ToggleRequested property to detect if toggle came from a paused request.
	/// </summary>
	[HarmonyPatch(typeof(PlayerControlledToggleSideScreen), "RequestToggle")]
	public static class PlayerControlledToggleSideScreen_RequestToggle_Patch
	{
		public static bool Prefix(PlayerControlledToggleSideScreen __instance)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;
			if (__instance.target == null) return false;

			try
			{
				var selectable = __instance.target.GetSelectable();
				if (selectable == null) return false;

				var go = selectable.gameObject;
				var identity = go.AddOrGet<NetworkIdentity>();
				identity.RegisterIdentity();

				// When game is paused and player clicks toggle, sync the TARGET state (opposite of current)
				bool currentState = __instance.target.ToggledOn();
				bool targetState = !currentState;

				var packet = new BuildingConfigPacket
				{
					NetId = identity.NetId,
					Cell = Grid.PosToCell(go),
					ConfigHash = NetworkingHash.ForConfigKey("LogicSwitchState"),
					Value = targetState ? 1f : 0f,
					ConfigType = BuildingConfigType.Boolean
				};

				BuildingConfigPacket.SubmitCommand(packet);

				DebugConsole.Log($"[RequestToggle_Patch] Scheduled target={targetState} on {go.name}");
				return false;
			}
			catch (System.Exception ex)
			{
				DebugConsole.Log($"[RequestToggle_Patch] ERROR: {ex.Message}");
				return false;
			}
		}
	}

	[HarmonyPatch(typeof(PlayerControlledToggleSideScreen), "Toggle")]
	public static class PlayerControlledToggleSideScreen_Toggle_Patch
	{
		public static bool Prefix(PlayerControlledToggleSideScreen __instance)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;
			if (__instance.target == null) return false;

			try
			{
				var selectable = __instance.target.GetSelectable();
				if (selectable == null) return false;

				var go = selectable.gameObject;
				var identity = go.GetComponent<NetworkIdentity>();
				if (identity == null) identity = go.AddOrGet<NetworkIdentity>();
				identity.RegisterIdentity();

				bool targetState = !__instance.target.ToggledOn();

				var packet = new BuildingConfigPacket
				{
					NetId = identity.NetId,
					Cell = Grid.PosToCell(go),
					ConfigHash = NetworkingHash.ForConfigKey("LogicSwitchState"),
					Value = targetState ? 1f : 0f,
					ConfigType = BuildingConfigType.Boolean
				};

				BuildingConfigPacket.SubmitCommand(packet);

				DebugConsole.Log($"[Toggle_Prefix] Scheduled state={targetState} on {go.name}");
				return false;
			}
			catch (System.Exception ex)
			{
				DebugConsole.Log($"[Toggle_Prefix] ERROR: {ex.Message}");
				return false;
			}
		}
	}
}
