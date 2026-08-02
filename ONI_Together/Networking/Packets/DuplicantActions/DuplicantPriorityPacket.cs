using ONI_Together.Diagnostics;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Architecture;
using System.IO;
using HarmonyLib;
using Shared.Profiling;
using Shared.Interfaces.Networking;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Integration;

namespace ONI_Together.Networking.Packets.DuplicantActions
{
	public class DuplicantPriorityPacket : IPacket
	{
		internal const int MaxChoreGroupIdChars = 128;
		public int WorldId;
		public long NetId;
		public long LifecycleRevision;
		public int StablePrefabHash;
		public string ChoreGroupId;
		public int Priority;

		public SyncTargetId ProposalTarget => SyncTargetId.Entity(
			WorldId, NetId, LifecycleRevision, StablePrefabHash);

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			if (!IsValidRequest(ProposalTarget, ChoreGroupId, Priority))
				throw new InvalidDataException("Invalid duplicant priority request");

			writer.Write(WorldId);
			writer.Write(NetId);
			writer.Write(LifecycleRevision);
			writer.Write(StablePrefabHash);
			writer.Write(ChoreGroupId ?? string.Empty);
			writer.Write(Priority);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();

			WorldId = reader.ReadInt32();
			NetId = reader.ReadInt64();
			LifecycleRevision = reader.ReadInt64();
			StablePrefabHash = reader.ReadInt32();
			ChoreGroupId = reader.ReadString();
			Priority = reader.ReadInt32();
			if (!IsValidRequest(ProposalTarget, ChoreGroupId, Priority))
				throw new InvalidDataException("Invalid duplicant priority request");
		}

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy priority packets must enter through the named proposal decoder.");

		internal static bool IsValidRequest(
			SyncTargetId target, string choreGroupId, int priority)
			=> target != null && target.Scope == CommandScope.Entity
			   && !string.IsNullOrEmpty(choreGroupId)
			   && choreGroupId.Length <= MaxChoreGroupIdChars
			   && priority >= 0 && priority <= 5;

	}
}
