using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.DLC.Common;
using ONI_Together.Patches.Bionics;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.Bionic
{
	public sealed class BionicAssignmentData
	{
		public SyncTargetId UpgradeReference;
		public bool HasAssignee;
		public SyncTargetId AssigneeReference;

		public SyncTargetId ProposalTarget => UpgradeReference;

		internal bool IsWireValid()
			=> DlcLifecycleTargets.IsWireValid(UpgradeReference)
			   && UpgradeReference.Scope == CommandScope.Entity
			   && (HasAssignee
				   ? DlcLifecycleTargets.IsWireValid(AssigneeReference)
				     && AssigneeReference.Scope == CommandScope.Entity
				   : AssigneeReference == null);

		internal void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid bionic assignment");
			DlcLifecycleTargets.Serialize(writer, UpgradeReference);
			writer.Write(HasAssignee);
			if (HasAssignee)
				DlcLifecycleTargets.Serialize(writer, AssigneeReference);
		}

		internal static BionicAssignmentData Deserialize(BinaryReader reader)
		{
			var data = new BionicAssignmentData
			{
				UpgradeReference = DlcLifecycleTargets.Deserialize(reader),
				HasAssignee = reader.ReadBoolean(),
				AssigneeReference = null
			};
			if (data.HasAssignee)
				data.AssigneeReference = DlcLifecycleTargets.Deserialize(reader);
			if (!data.IsWireValid())
				throw new InvalidDataException("Invalid bionic assignment");
			return data;
		}
	}

	public sealed class BionicAssignmentRequestPacket : IPacket, IClientRelayable
	{
		public BionicAssignmentData Data = new();
		public SyncTargetId ProposalTarget => Data.ProposalTarget;
		public SyncTargetId AssigneeReference => Data.AssigneeReference;

		public BionicAssignmentRequestPacket()
		{
		}

		internal BionicAssignmentRequestPacket(BionicAssignmentData data) => Data = data;

		public void Serialize(BinaryWriter writer) => Data.Serialize(writer);
		public void Deserialize(BinaryReader reader) => Data = BionicAssignmentData.Deserialize(reader);

		public void OnDispatched() => throw new InvalidOperationException(
			"Legacy DLC packets must enter through the named proposal decoder.");

		internal static bool ShouldAccept(DispatchContext context, bool protocolVerified)
			=> context.IsDeterministicCommand && protocolVerified;
	}

}
