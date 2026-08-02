#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ProductionLog = ONI_Together.Diagnostics.ProductionLog;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;

namespace ONI_Together.Tests
{
    /// <summary>
    /// Used mainly by LAN to tell the server they're here
    /// </summary>
    public class HandshakePacket : IPacket
    {

        public ulong ClientID;

        public void Serialize(BinaryWriter writer)
        {
            using var _ = Profiler.Scope();

            writer.Write(ClientID);
        }

        public void Deserialize(BinaryReader reader)
        {
            using var _ = Profiler.Scope();

            ClientID = reader.ReadUInt64();
        }

        public void OnDispatched()
        {
            //ProductionLog.Log($"[HandshakePacket] Recieved handshake packet from: {ClientID}");
        }
    }
}
#endif
