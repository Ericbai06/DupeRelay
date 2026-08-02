using System.IO;
using ProductionLog = ONI_Together.Diagnostics.ProductionLog;
using ONI_Together.Misc;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.World.Buildings;
using Shared.Interfaces.Networking;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.World.Buildings
{
	internal sealed class UserNameableChangePacket : IPacket
	{
		public SyncTargetId TargetReference;
		public SyncTargetId ProposalTarget => TargetReference;
		public string NewName = string.Empty;

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			TargetReference = WorldLifecycleTargets.Deserialize(reader);
			NewName = reader.ReadString();
			if (NewName == null)
				throw new InvalidDataException("Invalid user-nameable name");
		}

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			if (NewName == null || TargetReference?.Scope != CommandScope.Entity)
				throw new InvalidDataException("Invalid user-nameable command");
			WorldLifecycleTargets.Serialize(writer, TargetReference);
			writer.Write(NewName);
		}

		public void OnDispatched()
			=> throw new InvalidDataException(
				"User-name packet is named legacy proposal ingress only.");
	}
}
