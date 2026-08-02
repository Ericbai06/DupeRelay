using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Tools.Move
{
    public sealed class MoveToLocationPacket : IPacket
    {
        public int WorldId;
        public long TargetNetId;
        public long TargetLifecycleRevision;
        public int TargetStablePrefabHash;
        public int DestinationWorldId;
        public int Cell;

        public SyncTargetId ProposalTarget => SyncTargetId.Entity(
            WorldId, TargetNetId, TargetLifecycleRevision,
            TargetStablePrefabHash);

        public static bool TryCreateLocal(
            NetworkIdentity identity, int destinationCell,
            out MoveToLocationPacket packet)
        {
            packet = null;
            if (identity?.gameObject == null || identity.NetId <= 0
                || !Grid.IsValidCell(destinationCell))
                return false;
            long revision = identity.LifecycleRevision;
            int prefabHash = DeterministicEntityRegistry.StablePrefabHash(
                identity.gameObject);
            int worldId = identity.gameObject.GetMyWorldId();
            int destinationWorldId = ClusterManager.Instance?.activeWorldId ?? -1;
            if (revision <= 0
                || prefabHash == 0 || worldId < 0
                || destinationWorldId != worldId)
                return false;
            packet = new MoveToLocationPacket
            {
                WorldId = worldId,
                TargetNetId = identity.NetId,
                TargetLifecycleRevision = revision,
                TargetStablePrefabHash = prefabHash,
                DestinationWorldId = destinationWorldId,
                Cell = destinationCell,
            };
            return true;
        }

        public void Serialize(BinaryWriter writer)
        {
            using var _ = Profiler.Scope();
            ValidateWire();
            writer.Write(WorldId);
            writer.Write(TargetNetId);
            writer.Write(TargetLifecycleRevision);
            writer.Write(TargetStablePrefabHash);
            writer.Write(DestinationWorldId);
            writer.Write(Cell);
        }

        public void Deserialize(BinaryReader reader)
        {
            using var _ = Profiler.Scope();
            WorldId = reader.ReadInt32();
            TargetNetId = reader.ReadInt64();
            TargetLifecycleRevision = reader.ReadInt64();
            TargetStablePrefabHash = reader.ReadInt32();
            DestinationWorldId = reader.ReadInt32();
            Cell = reader.ReadInt32();
            ValidateWire();
        }

        public void OnDispatched()
            => throw new InvalidOperationException(
                "MoveToLocationPacket is a decoder-only legacy proposal packet.");

        private void ValidateWire()
        {
            if (WorldId < 0 || TargetNetId <= 0 || TargetLifecycleRevision <= 0
                || TargetStablePrefabHash == 0
                || DestinationWorldId < 0 || DestinationWorldId != WorldId
                || !Grid.IsValidCell(Cell))
                throw new InvalidDataException("Invalid move-to-location request");
        }
    }
}
