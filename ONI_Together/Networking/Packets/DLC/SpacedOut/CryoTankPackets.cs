using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.DLC.Common;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.SpacedOut
{
	public sealed class CryoTankActivationRequestPacket : IPacket, IClientRelayable
	{
		public SyncTargetId TargetReference;
		public SyncTargetId ProposalTarget => TargetReference;

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid cryo tank request");
			DlcLifecycleTargets.Serialize(writer, TargetReference);
		}

		public void Deserialize(BinaryReader reader)
		{
			TargetReference = DlcLifecycleTargets.Deserialize(reader);
			if (!IsWireValid())
				throw new InvalidDataException("Invalid cryo tank request");
		}

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy DLC packets must enter through the named proposal decoder.");

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;

		internal bool IsWireValid()
			=> DlcLifecycleTargets.IsWireValid(TargetReference)
			   && TargetReference.Scope == CommandScope.Entity;
	}
}
