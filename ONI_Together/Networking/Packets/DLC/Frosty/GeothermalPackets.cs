using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.DLC.Common;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.Frosty
{
	public sealed class GeothermalControllerRequestPacket :
		IPacket,
		IClientRelayable
	{
		public SyncTargetId TargetReference;
		public GeothermalController.ProgressState ExpectedProgress;
		public GeothermalController.ProgressState DesiredProgress;

		public GeothermalControllerRequestPacket()
		{
		}

		internal GeothermalControllerRequestPacket(
			SyncTargetId targetReference,
			GeothermalController.ProgressState expectedProgress,
			GeothermalController.ProgressState desiredProgress)
		{
			TargetReference = targetReference;
			ExpectedProgress = expectedProgress;
			DesiredProgress = desiredProgress;
		}

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid geothermal controller target");
			DlcLifecycleTargets.Serialize(writer, TargetReference);
			writer.Write((byte)ExpectedProgress);
			writer.Write((byte)DesiredProgress);
		}

		public void Deserialize(BinaryReader reader)
		{
			TargetReference = DlcLifecycleTargets.Deserialize(reader);
			ExpectedProgress = (GeothermalController.ProgressState)reader.ReadByte();
			DesiredProgress = (GeothermalController.ProgressState)reader.ReadByte();
			if (!IsWireValid())
				throw new InvalidDataException("Invalid geothermal controller target");
		}

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy DLC packets must enter through the named proposal decoder.");

		internal bool IsWireValid()
			=> DlcLifecycleTargets.IsWireValid(TargetReference)
			   && TargetReference.Scope == CommandScope.Entity
			   && IsValidTransition(ExpectedProgress, DesiredProgress);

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
