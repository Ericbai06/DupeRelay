using System;
using System.Collections.Generic;
using System.Linq;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public enum LifecycleEventKind
    {
        Allocated = 1,
        Admitted = 2,
        Bound = 3,
        Retired = 4,
        Tombstoned = 5,
        Reset = 6
    }

    public sealed class LifecycleEvent
    {
        public LifecycleEventKind Kind { get; }
        public EntityLifecycleIdentity Identity { get; }

        public LifecycleEvent(LifecycleEventKind kind, EntityLifecycleIdentity identity)
        {
            if (!Enum.IsDefined(typeof(LifecycleEventKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (kind != LifecycleEventKind.Reset && identity == null)
                throw new ArgumentNullException(nameof(identity));
            Kind = kind;
            Identity = identity;
        }
    }

    public interface ILifecycleEventSink
    {
        void Record(LifecycleEvent lifecycleEvent);
    }

    public sealed class LifecycleSnapshotEntry
    {
        public EntityLifecycleIdentity Identity { get; }
        public LifecycleState State { get; }
        public ExpectedBindingDescriptor ExpectedBinding { get; }

        public LifecycleSnapshotEntry(
            EntityLifecycleIdentity identity,
            LifecycleState state,
            ExpectedBindingDescriptor expectedBinding)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            if (!Enum.IsDefined(typeof(LifecycleState), state))
                throw new ArgumentOutOfRangeException(nameof(state));
            ExpectedBinding = expectedBinding
                ?? throw new ArgumentNullException(nameof(expectedBinding));
            if (!ExpectedBinding.Matches(Identity))
                throw new ArgumentException(
                    "Expected binding must exactly identify the lifecycle entry.",
                    nameof(expectedBinding));
            State = state;
        }
    }

    public sealed class LifecycleRegistrySnapshot
    {
        public const int CurrentSchemaVersion = 2;
        private readonly LifecycleSnapshotEntry[] _entries;

        public int SchemaVersion { get; }
        public EntityIdAllocatorSnapshot Allocator { get; }
        public IReadOnlyList<LifecycleSnapshotEntry> Entries
            => Array.AsReadOnly(_entries);

        public LifecycleRegistrySnapshot(
            int schemaVersion,
            EntityIdAllocatorSnapshot allocator,
            IEnumerable<LifecycleSnapshotEntry> entries)
        {
            if (schemaVersion != CurrentSchemaVersion)
                throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            Allocator = allocator ?? throw new ArgumentNullException(nameof(allocator));
            if (entries == null)
                throw new ArgumentNullException(nameof(entries));
            LifecycleSnapshotEntry[] copied = entries.ToArray();
            if (copied.Any(entry => entry == null))
                throw new ArgumentException(
                    "Lifecycle snapshot entries cannot contain null.", nameof(entries));
            _entries = copied.OrderBy(entry => entry.Identity.NetId).ToArray();
            if (_entries.Select(entry => entry.Identity.NetId).Distinct().Count()
                    != _entries.Length)
                throw new ArgumentException(
                    "Lifecycle snapshot entries must have unique entity ids.",
                    nameof(entries));
            if (_entries.Length > 0
                && _entries[_entries.Length - 1].Identity.NetId >= Allocator.NextNetId)
                throw new ArgumentException(
                    "Allocator state must advance beyond every lifecycle entity id.",
                    nameof(allocator));
            SchemaVersion = schemaVersion;
        }
    }
}
