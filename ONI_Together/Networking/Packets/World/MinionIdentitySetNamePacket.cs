using System.IO;
using ProductionLog = ONI_Together.Diagnostics.ProductionLog;
using ONI_Together.Misc;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.World;
using Shared.Interfaces.Networking;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.World
{
	internal sealed class MinionIdentitySetNamePacket : IPacket
	{
		public SyncTargetId MinionReference;
		public SyncTargetId ProposalTarget => MinionReference;
		public string NewName = string.Empty;

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			MinionReference = WorldLifecycleTargets.Deserialize(reader);
			NewName = reader.ReadString();
			if (NewName == null)
				throw new InvalidDataException("Invalid minion name");
		}

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			if (NewName == null || MinionReference?.Scope != CommandScope.Entity)
				throw new InvalidDataException("Invalid minion-name command");
			WorldLifecycleTargets.Serialize(writer, MinionReference);
			writer.Write(NewName);
		}

		public void OnDispatched()
			=> throw new InvalidDataException(
				"Minion-name packet is named legacy proposal ingress only.");
	}
}
