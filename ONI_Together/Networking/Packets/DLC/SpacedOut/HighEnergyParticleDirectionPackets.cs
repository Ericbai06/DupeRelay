using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.DLC.Common;
using ONI_Together.Patches.DLC.SpacedOut;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.SpacedOut
{
	public sealed class HighEnergyParticleDirectionRequestPacket : IPacket, IClientRelayable
	{
		public SyncTargetId TargetReference;
		public EightDirection ExpectedDirection;
		public EightDirection DesiredDirection;

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid HEP direction request");
			DlcLifecycleTargets.Serialize(writer, TargetReference);
			writer.Write((byte)ExpectedDirection);
			writer.Write((byte)DesiredDirection);
		}

		public void Deserialize(BinaryReader reader)
		{
			TargetReference = DlcLifecycleTargets.Deserialize(reader);
			ExpectedDirection = (EightDirection)reader.ReadByte();
			DesiredDirection = (EightDirection)reader.ReadByte();
			if (!IsWireValid())
				throw new InvalidDataException("Invalid HEP direction request");
		}

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy DLC packets must enter through the named proposal decoder.");

		internal bool IsWireValid()
			=> DlcLifecycleTargets.IsWireValid(TargetReference)
			   && TargetReference.Scope == CommandScope.Entity
			   && ExpectedDirection != DesiredDirection &&
			   HighEnergyParticleDirectionSync.IsDirectionValid(ExpectedDirection) &&
			   HighEnergyParticleDirectionSync.IsDirectionValid(DesiredDirection);

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;
	}

}
