using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    internal static class EntitySnapshotCodec
    {
        private const int MaximumEntries = 1_000_000;

        internal static ImmutablePayload EncodeAllocator(
            EntityIdAllocatorSnapshot snapshot)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(snapshot.SchemaVersion);
            writer.Write(snapshot.NextNetId);
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        internal static EntityIdAllocatorSnapshot DecodeAllocator(
            ImmutablePayload payload)
        {
            using BinaryReader reader = Open(payload);
            var snapshot = new EntityIdAllocatorSnapshot(
                reader.ReadInt32(), reader.ReadInt64());
            RequireEnd(reader);
            if (!EncodeAllocator(snapshot).Equals(payload))
                throw new InvalidDataException(
                    "Entity allocator snapshot is not canonical.");
            return snapshot;
        }

        internal static ImmutablePayload EncodeLifecycle(
            LifecycleRegistrySnapshot snapshot)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(snapshot.SchemaVersion);
            writer.Write(snapshot.Entries.Count);
            foreach (LifecycleSnapshotEntry entry in snapshot.Entries)
            {
                EntityLifecycleIdentity identity = entry.Identity;
                writer.Write(identity.NetId);
                writer.Write(identity.Revision);
                writer.Write((int)identity.Descriptor.Family);
                writer.Write(identity.Descriptor.PrefabHash);
                writer.Write(identity.Descriptor.WorldId);
                writer.Write((int)entry.State);
            }
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        internal static LifecycleRegistrySnapshot DecodeLifecycle(
            ImmutablePayload payload,
            EntityIdAllocatorSnapshot allocator)
        {
            if (allocator == null)
                throw new ArgumentNullException(nameof(allocator));
            using BinaryReader reader = Open(payload);
            int schemaVersion = reader.ReadInt32();
            int count = reader.ReadInt32();
            if (count < 0 || count > MaximumEntries)
                throw new InvalidDataException(
                    "Lifecycle snapshot entry count is invalid.");
            var entries = new List<LifecycleSnapshotEntry>(count);
            for (int index = 0; index < count; index++)
            {
                long netId = reader.ReadInt64();
                long revision = reader.ReadInt64();
                var descriptor = new EntityAllocationDescriptor(
                    (EntityFamily)reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32());
                var identity = new EntityLifecycleIdentity(
                    netId, revision, descriptor);
                entries.Add(new LifecycleSnapshotEntry(
                    identity,
                    (LifecycleState)reader.ReadInt32(),
                    new ExpectedBindingDescriptor(identity)));
            }
            RequireEnd(reader);
            var snapshot = new LifecycleRegistrySnapshot(
                schemaVersion, allocator, entries);
            if (!EncodeLifecycle(snapshot).Equals(payload))
                throw new InvalidDataException(
                    "Lifecycle snapshot is not canonical.");
            return snapshot;
        }

        private static BinaryReader Open(ImmutablePayload payload)
        {
            if (payload == null || payload.Length == 0)
                throw new InvalidDataException(
                    "Entity snapshot payload is required.");
            return new BinaryReader(
                new MemoryStream(payload.ToArray(), writable: false),
                Encoding.UTF8,
                false);
        }

        private static void RequireEnd(BinaryReader reader)
        {
            if (reader.BaseStream.Position != reader.BaseStream.Length)
                throw new InvalidDataException(
                    "Entity snapshot payload has trailing bytes.");
        }
    }
}
