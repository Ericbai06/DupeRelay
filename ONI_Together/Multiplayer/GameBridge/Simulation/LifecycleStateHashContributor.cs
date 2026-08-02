using System;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.Simulation
{
    public sealed class LifecycleStateHashContributor
        : IReadOnlyStateHashContributor
    {
        public const string StateHashContributorId = "entity.lifecycle/v1";

        private readonly LifecycleRegistry _lifecycles;

        public string ContributorId => StateHashContributorId;

        public LifecycleStateHashContributor(LifecycleRegistry lifecycles)
        {
            _lifecycles = lifecycles
                ?? throw new ArgumentNullException(nameof(lifecycles));
        }

        public ImmutablePayload CaptureCanonicalState()
        {
            LifecycleRegistrySnapshot snapshot = _lifecycles.CaptureSnapshot();
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(snapshot.SchemaVersion);
            writer.Write(snapshot.Allocator.SchemaVersion);
            writer.Write(snapshot.Allocator.NextNetId);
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
                writer.Write(entry.ExpectedBinding.NetId);
                writer.Write(entry.ExpectedBinding.Revision);
                writer.Write(entry.ExpectedBinding.WorldId);
                writer.Write(entry.ExpectedBinding.PrefabHash);
                writer.Write((int)entry.ExpectedBinding.Family);
            }
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }
    }
}
