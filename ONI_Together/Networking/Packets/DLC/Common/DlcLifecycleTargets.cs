using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Networking.Packets.DLC.Common
{
	internal static class DlcLifecycleTargets
	{
		internal static bool IsWireValid(SyncTargetId target)
			=> target != null
			   && (target.Scope == CommandScope.Entity
			       || target.Scope == CommandScope.Building)
			   && target.WorldId >= 0
			   && target.NetId > 0
			   && target.NetId <= int.MaxValue
			   && target.LifecycleRevision > 0
			   && target.LifecycleRevision <= long.MaxValue
			   && target.PrefabHash != 0;

		internal static void Serialize(BinaryWriter writer, SyncTargetId target)
		{
			if (!IsWireValid(target))
				throw new InvalidDataException("Invalid DLC lifecycle target");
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
			int prefabHash = reader.ReadInt32();
			SyncTargetId target = Create(scope, worldId, netId, revision, prefabHash);
			if (!IsWireValid(target))
				throw new InvalidDataException("Invalid DLC lifecycle target");
			return target;
		}

		private static SyncTargetId Create(
			CommandScope scope,
			int worldId,
			long netId,
			ulong revision,
			int prefabHash)
		{
			if (worldId < 0 || netId <= 0 || netId > int.MaxValue
			    || revision == 0 || revision > long.MaxValue || prefabHash == 0)
				return null;
			return scope switch
			{
				CommandScope.Entity => SyncTargetId.Entity(
					worldId, netId, (long)revision, prefabHash),
				CommandScope.Building => SyncTargetId.Building(
					worldId, netId, (long)revision, prefabHash),
				_ => null
			};
		}
	}
}
