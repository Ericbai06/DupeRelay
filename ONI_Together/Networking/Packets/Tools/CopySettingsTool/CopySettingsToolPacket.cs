using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Tools.CopySettingsTool;

public sealed class CopySettingsToolPacket : IPacket
{
    public int WorldId;
    public long NetId;
    public long LifecycleRevision;
    public int StablePrefabHash;
    public int SourceWorldId;
    public long SourceNetId;
    public long SourceLifecycleRevision;
    public int SourceStablePrefabHash;

    public SyncTargetId ProposalTarget => SyncTargetId.Building(
        WorldId, NetId, LifecycleRevision, StablePrefabHash);
    public SyncTargetId SourceTarget => SyncTargetId.Building(
        SourceWorldId, SourceNetId, SourceLifecycleRevision,
        SourceStablePrefabHash);

    public CopySettingsToolPacket() { }

    public CopySettingsToolPacket(NetworkIdentity destination, NetworkIdentity source)
    {
        using var _ = Profiler.Scope();
        Capture(destination, out WorldId, out NetId, out LifecycleRevision,
            out StablePrefabHash);
        Capture(source, out SourceWorldId, out SourceNetId, out SourceLifecycleRevision,
            out SourceStablePrefabHash);
    }

    public static bool TryCreateLocal(
        NetworkIdentity destination, NetworkIdentity source,
        out CopySettingsToolPacket packet)
    {
        packet = new CopySettingsToolPacket(destination, source);
        if (!IsCurrent(destination, packet.WorldId, packet.NetId,
                packet.LifecycleRevision, packet.StablePrefabHash)
            || !IsCurrent(source, packet.SourceWorldId, packet.SourceNetId,
                packet.SourceLifecycleRevision, packet.SourceStablePrefabHash))
        {
            packet = null;
            return false;
        }
        return true;
    }

    public void Serialize(BinaryWriter writer)
    {
        using var _ = Profiler.Scope();
        ValidateWire();
        WriteBuildingRef(writer, WorldId, NetId, LifecycleRevision, StablePrefabHash);
        WriteBuildingRef(writer, SourceWorldId, SourceNetId, SourceLifecycleRevision,
            SourceStablePrefabHash);
    }

    public void Deserialize(BinaryReader reader)
    {
        using var _ = Profiler.Scope();
        ReadBuildingRef(reader, out WorldId, out NetId, out LifecycleRevision,
            out StablePrefabHash);
        ReadBuildingRef(reader, out SourceWorldId, out SourceNetId,
            out SourceLifecycleRevision, out SourceStablePrefabHash);
        ValidateWire();
    }

    public void OnDispatched()
        => throw new InvalidOperationException(
            "CopySettingsToolPacket is a decoder-only legacy proposal packet.");

    private static void Capture(
        NetworkIdentity identity, out int worldId, out long netId,
        out long lifecycleRevision, out int stablePrefabHash)
    {
        worldId = identity?.gameObject?.GetMyWorldId() ?? -1;
        netId = identity?.NetId ?? 0;
        lifecycleRevision = identity?.LifecycleRevision ?? 0;
        stablePrefabHash = identity?.gameObject == null
            ? 0 : DeterministicEntityRegistry.StablePrefabHash(identity.gameObject);
    }

    private static bool IsCurrent(
        NetworkIdentity identity, int worldId, long netId,
        long lifecycleRevision, int prefabHash)
        => identity != null
            && identity.gameObject != null
            && worldId >= 0
            && identity.gameObject.GetMyWorldId() == worldId
            && netId > 0
            && identity.NetId == netId
            && lifecycleRevision > 0
            && identity.LifecycleRevision == lifecycleRevision
            && prefabHash != 0
            && DeterministicEntityRegistry.StablePrefabHash(identity.gameObject)
                == prefabHash;

    private static void WriteBuildingRef(
        BinaryWriter writer, int worldId, long netId, long revision, int prefabHash)
    {
        writer.Write(worldId);
        writer.Write(netId);
        writer.Write(revision);
        writer.Write(prefabHash);
    }

    private static void ReadBuildingRef(
        BinaryReader reader, out int worldId, out long netId,
        out long revision, out int prefabHash)
    {
        worldId = reader.ReadInt32();
        netId = reader.ReadInt64();
        revision = reader.ReadInt64();
        prefabHash = reader.ReadInt32();
    }

    private void ValidateWire()
    {
        ValidateBuildingRef(WorldId, NetId, LifecycleRevision, StablePrefabHash);
        ValidateBuildingRef(SourceWorldId, SourceNetId, SourceLifecycleRevision,
            SourceStablePrefabHash);
    }

    private static void ValidateBuildingRef(
        int worldId, long netId, long revision, int prefabHash)
    {
        if (worldId < 0 || netId <= 0 || revision <= 0
            || prefabHash == 0)
            throw new InvalidDataException("Invalid copy-settings building reference");
    }
}
