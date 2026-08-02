using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.DLC.Common;
using ONI_Together.Patches.DLC.Bionic;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.Bionic
{
	public sealed class RemoteWorkerDockSelectionRequestPacket : IPacket, IClientRelayable
	{
		public SyncTargetId TerminalReference;
		public SyncTargetId ExpectedDockReference;
		public SyncTargetId DesiredDockReference;

		public SyncTargetId ProposalTarget => TerminalReference;

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid remote worker dock selection request");
			DlcLifecycleTargets.Serialize(writer, TerminalReference);
			SerializeOptional(writer, ExpectedDockReference);
			SerializeOptional(writer, DesiredDockReference);
		}

		public void Deserialize(BinaryReader reader)
		{
			TerminalReference = DlcLifecycleTargets.Deserialize(reader);
			ExpectedDockReference = DeserializeOptional(reader);
			DesiredDockReference = DeserializeOptional(reader);
			if (!IsWireValid())
				throw new InvalidDataException("Invalid remote worker dock selection request");
		}

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy DLC packets must enter through the named proposal decoder.");

		internal bool IsWireValid()
			=> DlcLifecycleTargets.IsWireValid(TerminalReference)
			   && TerminalReference.Scope == CommandScope.Entity
			   && IsOptionalDockValid(ExpectedDockReference)
			   && IsOptionalDockValid(DesiredDockReference)
			   && !Equals(ExpectedDockReference, DesiredDockReference)
			   && !Equals(TerminalReference, ExpectedDockReference)
			   && !Equals(TerminalReference, DesiredDockReference);

		private static bool IsOptionalDockValid(SyncTargetId target)
			=> target == null
			   || DlcLifecycleTargets.IsWireValid(target)
			   && target.Scope == CommandScope.Building;

		private static void SerializeOptional(BinaryWriter writer, SyncTargetId target)
		{
			writer.Write(target != null);
			if (target != null)
				DlcLifecycleTargets.Serialize(writer, target);
		}

		private static SyncTargetId DeserializeOptional(BinaryReader reader)
			=> reader.ReadBoolean() ? DlcLifecycleTargets.Deserialize(reader) : null;

		internal static bool ShouldAccept(DispatchContext context, bool protocolVerified)
			=> context.IsDeterministicCommand && protocolVerified;
	}
}
