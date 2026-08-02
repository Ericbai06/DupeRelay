using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.DLC.Common;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.Common
{
	public enum PoiTechRequestKind : byte
	{
		SetPendingChore,
		AcknowledgeNotification
	}

	public sealed class PoiTechRequestPacket : IPacket, IClientRelayable
	{
		public SyncTargetId TargetReference;
		public PoiTechRequestKind Kind;
		public bool ExpectedValue;
		public bool DesiredValue;

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid POI tech request");
			DlcLifecycleTargets.Serialize(writer, TargetReference);
			writer.Write((byte)Kind);
			writer.Write(ExpectedValue);
			writer.Write(DesiredValue);
		}

		public void Deserialize(BinaryReader reader)
		{
			TargetReference = DlcLifecycleTargets.Deserialize(reader);
			Kind = (PoiTechRequestKind)reader.ReadByte();
			ExpectedValue = reader.ReadBoolean();
			DesiredValue = reader.ReadBoolean();
			if (!IsWireValid())
				throw new InvalidDataException("Invalid POI tech request");
		}

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy DLC packets must enter through the named proposal decoder.");

		internal bool IsWireValid()
			=> DlcLifecycleTargets.IsWireValid(TargetReference)
			   && TargetReference.Scope == CommandScope.Entity
			   && Kind <= PoiTechRequestKind.AcknowledgeNotification &&
			   ExpectedValue != DesiredValue &&
			   (Kind != PoiTechRequestKind.AcknowledgeNotification ||
			    (!ExpectedValue && DesiredValue));

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;
	}
}
