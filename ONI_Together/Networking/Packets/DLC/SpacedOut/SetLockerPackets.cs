using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.DLC.Common;
using ONI_Together.Patches.DLC.SpacedOut;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.SpacedOut
{
	public sealed class SetLockerRequestPacket : IPacket, IClientRelayable
	{
		public SyncTargetId TargetReference;
		public bool ExpectedPending;
		public bool DesiredPending;

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid set locker request");
			DlcLifecycleTargets.Serialize(writer, TargetReference);
			writer.Write(ExpectedPending);
			writer.Write(DesiredPending);
		}

		public void Deserialize(BinaryReader reader)
		{
			TargetReference = DlcLifecycleTargets.Deserialize(reader);
			ExpectedPending = reader.ReadBoolean();
			DesiredPending = reader.ReadBoolean();
			if (!IsWireValid())
				throw new InvalidDataException("Invalid set locker request");
		}

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy DLC packets must enter through the named proposal decoder.");

		internal bool IsWireValid()
			=> DlcLifecycleTargets.IsWireValid(TargetReference)
			   && TargetReference.Scope == CommandScope.Entity
			   && ExpectedPending != DesiredPending;

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;
	}

}
