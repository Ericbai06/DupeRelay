using System.IO;
using ONI_Together.Networking.Packets.Architecture;

namespace ONI_Together.Networking.Packets.World;

public class DespawnEntityPacket : IPacket, Shared.Interfaces.Networking.IHostOnlyPacket
{
    public int NetId;
    public ulong Revision;

    public DespawnEntityPacket() { }

    public DespawnEntityPacket(int netId)
    {
        NetId = netId;
        Revision = NetworkIdentityRegistry.EndLifecycle(netId);
    }

    public void Serialize(BinaryWriter writer)
    {
        writer.Write(NetId);
        writer.Write(Revision);
    }

    public void Deserialize(BinaryReader reader)
    {
        NetId = reader.ReadInt32();
        Revision = reader.ReadUInt64();
		if (NetId == 0 || Revision == 0)
			throw new InvalidDataException("Invalid despawn lifecycle metadata");
    }

    public void OnDispatched()
    {
    }
}
