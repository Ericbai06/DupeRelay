using System;

namespace ONI_Together.Multiplayer.Common.Protocol
{
    public sealed class SyncTargetId : IEquatable<SyncTargetId>
    {
        public CommandScope Scope { get; }
        public int WorldId { get; }
        public long NetId { get; }
        public long LifecycleRevision { get; }
        public int PrefabHash { get; }
        public int CellStart { get; }
        public int CellEnd { get; }

        public SyncTargetId(
            CommandScope scope,
            int worldId,
            long netId,
            long lifecycleRevision,
            int prefabHash,
            int cellStart,
            int cellEnd)
        {
            Validate(scope, worldId, netId, lifecycleRevision, prefabHash, cellStart, cellEnd);
            Scope = scope;
            WorldId = worldId;
            NetId = netId;
            LifecycleRevision = lifecycleRevision;
            PrefabHash = prefabHash;
            CellStart = cellStart;
            CellEnd = cellEnd;
        }

        public static SyncTargetId Global()
            => new SyncTargetId(CommandScope.Global, -1, 0, 0, 0, -1, -1);

        public static SyncTargetId World(int worldId)
            => new SyncTargetId(CommandScope.World, worldId, 0, 0, 0, -1, -1);

        public static SyncTargetId Entity(
            int worldId,
            long netId,
            long lifecycleRevision,
            int prefabHash)
            => new SyncTargetId(
                CommandScope.Entity,
                worldId,
                netId,
                lifecycleRevision,
                prefabHash,
                -1,
                -1);

        public static SyncTargetId Building(
            int worldId,
            long netId,
            long lifecycleRevision,
            int prefabHash)
            => new SyncTargetId(
                CommandScope.Building,
                worldId,
                netId,
                lifecycleRevision,
                prefabHash,
                -1,
                -1);

        public static SyncTargetId Cells(int worldId, int cellStart, int cellEnd)
            => new SyncTargetId(CommandScope.CellRange, worldId, 0, 0, 0, cellStart, cellEnd);

        public bool Equals(SyncTargetId other)
        {
            return other != null
                && Scope == other.Scope
                && WorldId == other.WorldId
                && NetId == other.NetId
                && LifecycleRevision == other.LifecycleRevision
                && PrefabHash == other.PrefabHash
                && CellStart == other.CellStart
                && CellEnd == other.CellEnd;
        }

        public override bool Equals(object obj) => Equals(obj as SyncTargetId);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Scope;
                hash = (hash * 397) ^ WorldId;
                hash = (hash * 397) ^ NetId.GetHashCode();
                hash = (hash * 397) ^ LifecycleRevision.GetHashCode();
                hash = (hash * 397) ^ PrefabHash;
                hash = (hash * 397) ^ CellStart;
                return (hash * 397) ^ CellEnd;
            }
        }

        private static void Validate(
            CommandScope scope,
            int worldId,
            long netId,
            long lifecycleRevision,
            int prefabHash,
            int cellStart,
            int cellEnd)
        {
            bool emptyEntity = netId == 0 && lifecycleRevision == 0 && prefabHash == 0;
            bool emptyCells = cellStart == -1 && cellEnd == -1;

            if (scope == CommandScope.Global && worldId == -1 && emptyEntity && emptyCells)
                return;
            if (scope == CommandScope.World && worldId >= 0 && emptyEntity && emptyCells)
                return;
            if ((scope == CommandScope.Entity || scope == CommandScope.Building)
                && worldId >= 0 && netId > 0 && lifecycleRevision > 0
                && prefabHash != 0 && emptyCells)
                return;
            if (scope == CommandScope.CellRange && worldId >= 0 && emptyEntity
                && cellStart >= 0 && cellEnd >= cellStart)
                return;

            throw new ArgumentException("Target fields do not match the declared command scope.");
        }
    }
}
