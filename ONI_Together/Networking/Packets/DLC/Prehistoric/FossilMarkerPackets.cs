using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.DLC.Common;
using ONI_Together.Patches.DLC.Prehistoric;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.Prehistoric
{
	public enum FossilMarkerTarget : byte
	{
		FossilBits,
		MinorFossilDigSite,
		MajorFossilDigSite
	}

	public sealed class FossilMarkerPacketData
	{
		public FossilMarkerTarget TargetKind;
		public SyncTargetId TargetReference;
		public bool MarkedForDig;
		public SyncTargetId ProposalTarget => TargetReference;

		internal void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid fossil marker payload");

			writer.Write((byte)TargetKind);
			DlcLifecycleTargets.Serialize(writer, TargetReference);
			writer.Write(MarkedForDig);
		}

		internal static FossilMarkerPacketData Deserialize(BinaryReader reader)
		{
			var data = new FossilMarkerPacketData
			{
				TargetKind = (FossilMarkerTarget)reader.ReadByte(),
				TargetReference = DlcLifecycleTargets.Deserialize(reader),
				MarkedForDig = reader.ReadBoolean()
			};
			if (!data.IsWireValid())
				throw new InvalidDataException("Invalid fossil marker payload");
			return data;
		}

		internal bool IsWireValid()
			=> DlcLifecycleTargets.IsWireValid(TargetReference)
			   && TargetReference.Scope == CommandScope.Entity
			   && TargetKind <= FossilMarkerTarget.MajorFossilDigSite;
	}

	public sealed class FossilMarkerRequestPacket : IPacket, IClientRelayable
	{
		public FossilMarkerPacketData Data = new();
		public SyncTargetId ProposalTarget => Data.ProposalTarget;

		public FossilMarkerRequestPacket()
		{
		}

		internal FossilMarkerRequestPacket(FossilMarkerPacketData data)
		{
			Data = data;
		}

		public void Serialize(BinaryWriter writer) => Data.Serialize(writer);

		public void Deserialize(BinaryReader reader) => Data = FossilMarkerPacketData.Deserialize(reader);

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy DLC packets must enter through the named proposal decoder.");

		internal static bool ShouldAccept(
			DispatchContext context,
			bool senderProtocolVerified)
			=> context.IsDeterministicCommand &&
			   senderProtocolVerified;
	}

}
