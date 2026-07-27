using ONI_Together.Networking.Packets.Architecture;

namespace ONI_Together.Networking.Packets.World
{
	internal static class ResearchSyncCoordinator
	{
		internal static bool TryScheduleHostRequest(string techId)
		{
			if (!MultiplayerSession.IsTransportHost
			    || !Determinism.DeterministicSimulation.Active
			    || !IsKnownTech(techId))
				return false;
			return Determinism.DeterministicSimulation.ScheduleHostCommand(
				new ResearchRequestPacket { TechId = techId });
		}

		internal static bool TrySendRequest(string techId)
		{
			if (!MultiplayerSession.IsClient
			    || !Determinism.DeterministicSimulation.Active
			    || !IsKnownTech(techId))
				return false;
			return PacketSender.SendToHost(
				new ResearchRequestPacket { TechId = techId },
				PacketSendMode.ReliableImmediate);
		}

		internal static void HandleRequest(ResearchRequestPacket packet)
		{
			DispatchContext context = PacketHandler.CurrentContext;
			if (!context.IsDeterministicCommand || !context.SenderIsHost)
				return;
			ApplyDeterministicRequest(packet.TechId);
		}

		private static void ApplyDeterministicRequest(string techId)
		{
			if (Research.Instance == null)
				return;
			Tech tech = Db.Get().Techs.TryGet(techId);
			TechInstance instance = tech == null ? null : Research.Instance.Get(tech);
			if (instance != null && !instance.IsComplete())
				Research.Instance.SetActiveResearch(tech, true);
		}

		private static bool IsKnownTech(string techId)
			=> !string.IsNullOrEmpty(techId) && techId.Length <= ResearchSyncProtocol.MaxTechIdLength
			   && Db.Get()?.Techs?.TryGet(techId) != null;
	}
}
