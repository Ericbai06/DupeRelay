using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.Frosty
{
	public sealed class GeothermalControllerRequestPacket :
		IPacket,
		IClientRelayable,
		IDeterministicGameCommand
	{
		public int TargetNetId;
		public GeothermalController.ProgressState ExpectedProgress;
		public GeothermalController.ProgressState DesiredProgress;

		public GeothermalControllerRequestPacket()
		{
		}

		internal GeothermalControllerRequestPacket(
			int targetNetId,
			GeothermalController.ProgressState expectedProgress,
			GeothermalController.ProgressState desiredProgress)
		{
			TargetNetId = targetNetId;
			ExpectedProgress = expectedProgress;
			DesiredProgress = desiredProgress;
		}

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid geothermal controller target");
			writer.Write(TargetNetId);
			writer.Write((byte)ExpectedProgress);
			writer.Write((byte)DesiredProgress);
		}

		public void Deserialize(BinaryReader reader)
		{
			TargetNetId = reader.ReadInt32();
			ExpectedProgress = (GeothermalController.ProgressState)reader.ReadByte();
			DesiredProgress = (GeothermalController.ProgressState)reader.ReadByte();
			if (!IsWireValid())
				throw new InvalidDataException("Invalid geothermal controller target");
		}

		public void OnDispatched()
		{
			DispatchContext context = PacketHandler.CurrentContext;
			if (!ShouldAccept(context, PacketHandler.IsVerifiedCommandSender(context)) ||
			    !NetworkIdentityRegistry.TryGetComponent(TargetNetId, out GeothermalController controller) ||
			    controller?.smi == null || controller.State != ExpectedProgress)
				return;

			ISidescreenButtonControl control = controller.smi;
			if (control.SidescreenEnabled() && control.SidescreenButtonInteractable())
				control.OnSidescreenButtonPressed();
		}

		internal bool IsWireValid()
			=> TargetNetId != 0 && IsValidTransition(ExpectedProgress, DesiredProgress);

		internal static bool IsValidTransition(
			GeothermalController.ProgressState expected,
			GeothermalController.ProgressState desired)
			=> (expected == GeothermalController.ProgressState.NOT_STARTED &&
			    desired == GeothermalController.ProgressState.FETCHING_STEEL) ||
			   ((expected == GeothermalController.ProgressState.FETCHING_STEEL ||
			     expected == GeothermalController.ProgressState.RECONNECTING_PIPES) &&
			    desired == GeothermalController.ProgressState.NOT_STARTED) ||
			   (expected == GeothermalController.ProgressState.AT_CAPACITY &&
			    desired == GeothermalController.ProgressState.COMPLETE);

		internal static bool ShouldAccept(DispatchContext context, bool protocolVerified)
			=> context.IsDeterministicCommand && protocolVerified;
	}
}
