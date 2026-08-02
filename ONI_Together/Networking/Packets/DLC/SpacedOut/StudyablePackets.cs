using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.DLC.Common;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.DLC.SpacedOut;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.SpacedOut
{
	public sealed class StudyableRequestPacket : IPacket, IClientRelayable
	{
		public SyncTargetId TargetReference;
		public bool ExpectedMarked;
		public bool DesiredMarked;

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid studyable request");
			DlcLifecycleTargets.Serialize(writer, TargetReference);
			writer.Write(ExpectedMarked);
			writer.Write(DesiredMarked);
		}

		public void Deserialize(BinaryReader reader)
		{
			TargetReference = DlcLifecycleTargets.Deserialize(reader);
			ExpectedMarked = reader.ReadBoolean();
			DesiredMarked = reader.ReadBoolean();
			if (!IsWireValid())
				throw new InvalidDataException("Invalid studyable request");
		}

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy DLC packets must enter through the named proposal decoder.");

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;

		private bool IsWireValid()
			=> DlcLifecycleTargets.IsWireValid(TargetReference)
			   && TargetReference.Scope == CommandScope.Entity
			   && ExpectedMarked != DesiredMarked;
	}

}
