using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.DLC.Bionic;
using UnityEngine;

namespace ONI_Together.Patches.DLC.Bionic
{
	internal static class RemoteWorkerDockSelectionSync
	{
		private static int _applyDepth;
		internal static bool IsApplying => _applyDepth > 0;

		internal static bool TryApplyRequest(RemoteWorkerDockSelectionRequestPacket request)
		{
			if (request == null || !request.IsWireValid() ||
			    !NetworkIdentityRegistry.TryGetComponent(request.TerminalNetId, out RemoteWorkTerminal terminal))
				return false;
			if (GetNetId(terminal.FutureDock) != request.ExpectedDockNetId ||
			    !TryResolveDock(request.DesiredDockNetId, terminal.GetMyWorldId(), out RemoteWorkerDock desired))
				return false;
			_applyDepth++;
			try
			{
				terminal.FutureDock = desired;
			}
			finally
			{
				_applyDepth--;
			}
			return true;
		}

		internal static void SendRequest(RemoteWorkTerminal terminal, RemoteWorkerDock desired)
		{
			var request = new RemoteWorkerDockSelectionRequestPacket
			{
				TerminalNetId = GetNetId(terminal),
				ExpectedDockNetId = GetNetId(terminal?.FutureDock),
				DesiredDockNetId = GetNetId(desired)
			};
			if (!request.IsWireValid())
				return;
			if (MultiplayerSession.IsTransportHost)
				DeterministicSimulation.ScheduleHostCommand(request);
			else
				PacketSender.SendToAllOtherPeers(request);
		}

		private static bool TryResolveDock(int netId, int worldId, out RemoteWorkerDock dock)
		{
			dock = null;
			return netId == 0 || NetworkIdentityRegistry.TryGetComponent(netId, out dock) &&
			       dock.GetMyWorldId() == worldId;
		}

		private static int GetNetId(Component component)
		{
			if (component == null)
				return 0;
			var identity = component.gameObject.AddOrGet<Networking.Components.NetworkIdentity>();
			identity.RegisterIdentity();
			return identity.NetId;
		}
	}
}
