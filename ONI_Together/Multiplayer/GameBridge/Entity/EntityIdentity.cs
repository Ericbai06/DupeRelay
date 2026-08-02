using System;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public enum EntityFamily
    {
        Building = 1,
        GenericPrefab = 2,
        ElementResource = 3,
        Minion = 4,
        Creature = 5
    }

    public sealed class EntityAllocationDescriptor
    {
        public EntityFamily Family { get; }
        public int PrefabHash { get; }
        public int WorldId { get; }

        public EntityAllocationDescriptor(EntityFamily family, int prefabHash, int worldId)
        {
            if (!Enum.IsDefined(typeof(EntityFamily), family))
                throw new ArgumentOutOfRangeException(nameof(family));
            if (prefabHash == 0)
                throw new ArgumentOutOfRangeException(
                    nameof(prefabHash), "Stable prefab hash must be nonzero.");
            if (worldId < 0)
                throw new ArgumentOutOfRangeException(nameof(worldId));
            Family = family;
            PrefabHash = prefabHash;
            WorldId = worldId;
        }
    }

    public sealed class EntityLifecycleIdentity : IEquatable<EntityLifecycleIdentity>
    {
        public long NetId { get; }
        public long Revision { get; }
        public EntityAllocationDescriptor Descriptor { get; }

        public EntityLifecycleIdentity(
            long netId,
            long revision,
            EntityAllocationDescriptor descriptor)
        {
            if (netId <= 0)
                throw new ArgumentOutOfRangeException(nameof(netId));
            if (revision <= 0)
                throw new ArgumentOutOfRangeException(nameof(revision));
            NetId = netId;
            Revision = revision;
            Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
        }

        public SyncTargetId ToTarget(CommandScope scope = CommandScope.Entity)
            => scope == CommandScope.Building
                ? SyncTargetId.Building(
                    Descriptor.WorldId, NetId, Revision, Descriptor.PrefabHash)
                : SyncTargetId.Entity(
                    Descriptor.WorldId, NetId, Revision, Descriptor.PrefabHash);

        public bool Equals(EntityLifecycleIdentity other)
            => other != null && NetId == other.NetId && Revision == other.Revision
                && Descriptor.Family == other.Descriptor.Family
                && Descriptor.WorldId == other.Descriptor.WorldId
                && Descriptor.PrefabHash == other.Descriptor.PrefabHash;

        public override bool Equals(object obj) => Equals(obj as EntityLifecycleIdentity);
        public override int GetHashCode() => HashCode.Combine(NetId, Revision);
    }

    public sealed class ExpectedBindingDescriptor : IEquatable<ExpectedBindingDescriptor>
    {
        public long NetId { get; }
        public long Revision { get; }
        public int WorldId { get; }
        public int PrefabHash { get; }
        public EntityFamily Family { get; }

        public ExpectedBindingDescriptor(EntityLifecycleIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            NetId = identity.NetId;
            Revision = identity.Revision;
            WorldId = identity.Descriptor.WorldId;
            PrefabHash = identity.Descriptor.PrefabHash;
            Family = identity.Descriptor.Family;
        }

        public bool Matches(EntityLifecycleIdentity identity)
            => identity != null && NetId == identity.NetId
                && Revision == identity.Revision
                && WorldId == identity.Descriptor.WorldId
                && PrefabHash == identity.Descriptor.PrefabHash
                && Family == identity.Descriptor.Family;

        public bool Equals(ExpectedBindingDescriptor other)
            => other != null && NetId == other.NetId && Revision == other.Revision
                && WorldId == other.WorldId && PrefabHash == other.PrefabHash
                && Family == other.Family;

        public override bool Equals(object obj)
            => Equals(obj as ExpectedBindingDescriptor);

        public override int GetHashCode()
            => HashCode.Combine(NetId, Revision, WorldId, PrefabHash, Family);
    }
}
