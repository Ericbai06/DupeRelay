using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Tools
{
	public enum BuildingActionKind : byte
	{
		QueueDeconstruct = 1,
		CancelDeconstruct = 2,
		CancelConstruct = 3,
	}

	public sealed class BuildingActionPacket : IPacket
	{
		public ulong SenderId;
		public int WorldId;
		public long NetId;
		public long LifecycleRevision;
		public int StablePrefabHash;
		public BuildingActionKind Action;

		public SyncTargetId ProposalTarget => SyncTargetId.Building(
			WorldId, NetId, LifecycleRevision, StablePrefabHash);

		public static BuildingActionPacket CreateLocal(
			long netId, BuildingActionKind action)
			=> throw new InvalidOperationException(
				"BuildingActionPacket is decoder-only; capture a typed proposal instead.");

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			ValidateWire();
			writer.Write(SenderId);
			writer.Write(WorldId);
			writer.Write(NetId);
			writer.Write(LifecycleRevision);
			writer.Write(StablePrefabHash);
			writer.Write((byte)Action);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			SenderId = reader.ReadUInt64();
			WorldId = reader.ReadInt32();
			NetId = reader.ReadInt64();
			LifecycleRevision = reader.ReadInt64();
			StablePrefabHash = reader.ReadInt32();
			Action = (BuildingActionKind)reader.ReadByte();
			ValidateWire();
		}

		public void OnDispatched()
			=> throw new InvalidOperationException(
				"BuildingActionPacket is a decoder-only legacy proposal packet.");

		private void ValidateWire()
		{
			if (SenderId == 0 || WorldId < 0 || NetId <= 0 || LifecycleRevision <= 0
				|| StablePrefabHash == 0
				|| Action < BuildingActionKind.QueueDeconstruct
				|| Action > BuildingActionKind.CancelConstruct)
				throw new InvalidDataException("Invalid building action metadata");
		}

		internal static string CanonicalState(long netId, BuildingActionKind action)
			=> netId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + action;
	}
}
