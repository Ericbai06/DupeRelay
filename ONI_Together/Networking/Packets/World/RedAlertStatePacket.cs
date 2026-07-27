using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;
using static ONI_Together.Patches.World.MeterScreenPatches;

namespace ONI_Together.Networking.Packets.World
{
	public class RedAlertStatePacket : IPacket, IClientRelayable,
		IDeterministicGameCommand
	{
		public int ActiveWorldID;
		public bool IsRedAlert;

		public static void SubmitLocalChange(int worldId, bool isRedAlert)
		{
			if (!MultiplayerSession.InSession || worldId < 0)
				return;
			var packet = new RedAlertStatePacket
			{
				ActiveWorldID = worldId,
				IsRedAlert = isRedAlert
			};
			PacketSender.SendToAllOtherPeers(packet);
		}

		public void Serialize(BinaryWriter writer)
		{
			writer.Write(ActiveWorldID);
			writer.Write(IsRedAlert);
		}

		public void Deserialize(BinaryReader reader)
		{
			int worldId = reader.ReadInt32();
			bool isRedAlert = reader.ReadBoolean();
			if (worldId < 0)
				throw new InvalidDataException("Invalid red-alert command");
			ActiveWorldID = worldId;
			IsRedAlert = isRedAlert;
		}

		public void OnDispatched()
		{
			DispatchContext context = PacketHandler.CurrentContext;
			if (!context.IsDeterministicCommand
			    || !PacketHandler.IsVerifiedCommandSender(context)
			    || ResolveWorld() == null)
				return;
			ApplyState();
		}

		private WorldContainer ResolveWorld()
			=> ClusterManager.Instance?.GetWorld(ActiveWorldID);

		private bool ApplyState()
		{
			WorldContainer activeWorld = ResolveWorld();
			if (activeWorld == null || MeterScreen_RedAlertPatch.IsSyncing)
				return false;
			MeterScreen_RedAlertPatch.IsSyncing = true;
			try
			{
				activeWorld.AlertManager.ToggleRedAlert(IsRedAlert);
				if (ClusterManager.Instance.activeWorldId == ActiveWorldID)
					KMonoBehaviour.PlaySound(GlobalAssets.GetSound(
						IsRedAlert ? "HUD_Click_Open" : "HUD_Click_Close"));
			}
			finally
			{
				MeterScreen_RedAlertPatch.IsSyncing = false;
			}
			return true;
		}
	}
}
