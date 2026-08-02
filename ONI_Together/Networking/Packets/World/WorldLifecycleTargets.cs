using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Integration;

namespace ONI_Together.Networking.Packets.World
{
	internal static class WorldLifecycleTargets
	{
		internal static bool IsWireValid(SyncTargetId target)
			=> target != null
			   && target.Scope is CommandScope.Entity or CommandScope.Building
			   && target.WorldId >= 0
			   && target.NetId is > 0 and <= int.MaxValue
			   && target.LifecycleRevision is > 0 and <= long.MaxValue
			   && target.PrefabHash != 0;

		internal static void Serialize(BinaryWriter writer, SyncTargetId target)
		{
			if (!IsWireValid(target))
				throw new InvalidDataException("Invalid lifecycle target");
			writer.Write((byte)target.Scope);
			writer.Write(target.WorldId);
			writer.Write((int)target.NetId);
			writer.Write((ulong)target.LifecycleRevision);
			writer.Write(target.PrefabHash);
		}

		internal static SyncTargetId Deserialize(BinaryReader reader)
		{
			CommandScope scope = (CommandScope)reader.ReadByte();
			int worldId = reader.ReadInt32();
			int netId = reader.ReadInt32();
			ulong revision = reader.ReadUInt64();
			int stablePrefabHash = reader.ReadInt32();
			if (revision == 0 || revision > long.MaxValue)
				throw new InvalidDataException("Invalid lifecycle revision");
			try
			{
				SyncTargetId target = scope == CommandScope.Building
					? SyncTargetId.Building(worldId, netId, (long)revision, stablePrefabHash)
					: scope == CommandScope.Entity
						? SyncTargetId.Entity(worldId, netId, (long)revision, stablePrefabHash)
						: null;
				if (!IsWireValid(target))
					throw new InvalidDataException("Invalid lifecycle target");
				return target;
			}
			catch (ArgumentException exception)
			{
				throw new InvalidDataException("Invalid lifecycle target", exception);
			}
		}

		internal static void SerializeOptional(BinaryWriter writer, SyncTargetId target)
		{
			writer.Write(target != null);
			if (target != null)
				Serialize(writer, target);
		}

		internal static SyncTargetId DeserializeOptional(BinaryReader reader)
			=> reader.ReadBoolean() ? Deserialize(reader) : null;
	}
}
