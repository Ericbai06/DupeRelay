using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.DLC.Common;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.DLC.SpacedOut;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.SpacedOut
{
	public sealed class TemporalTearRequestPacket : IPacket, IClientRelayable
	{
		public SyncTargetId OpenerReference;

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid temporal tear opener");
			DlcLifecycleTargets.Serialize(writer, OpenerReference);
		}

		public void Deserialize(BinaryReader reader)
		{
			OpenerReference = DlcLifecycleTargets.Deserialize(reader);
			if (!IsWireValid())
				throw new InvalidDataException("Invalid temporal tear opener");
		}

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy DLC packets must enter through the named proposal decoder.");

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;

		private bool IsWireValid()
			=> DlcLifecycleTargets.IsWireValid(OpenerReference)
			   && OpenerReference.Scope == CommandScope.Entity;
	}

}
