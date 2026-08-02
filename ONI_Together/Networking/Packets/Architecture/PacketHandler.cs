using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Networking.Packets.Architecture
{
    internal enum DispatchTransportKind
    {
        Unknown,
        Steamworks,
        Riptide
    }

    public readonly struct DispatchContext
    {
        public ulong SenderId { get; }
        public bool SenderIsHost { get; }
        public long ConnectionGeneration { get; }
        public long SessionEpoch { get; }
        internal DispatchTransportKind TransportKind { get; }

        public DispatchContext(ulong senderId, bool senderIsHost)
            : this(senderId, senderIsHost, 0, 0, DispatchTransportKind.Unknown)
        {
        }

        public DispatchContext(
            ulong senderId,
            bool senderIsHost,
            long connectionGeneration)
            : this(
                senderId,
                senderIsHost,
                connectionGeneration,
                0,
                DispatchTransportKind.Unknown)
        {
        }

        public DispatchContext(
            ulong senderId,
            bool senderIsHost,
            long connectionGeneration,
            long sessionEpoch)
            : this(
                senderId,
                senderIsHost,
                connectionGeneration,
                sessionEpoch,
                DispatchTransportKind.Unknown)
        {
        }

        private DispatchContext(
            ulong senderId,
            bool senderIsHost,
            long connectionGeneration,
            long sessionEpoch,
            DispatchTransportKind transportKind)
        {
            SenderId = senderId;
            SenderIsHost = senderIsHost;
            ConnectionGeneration = connectionGeneration;
            SessionEpoch = sessionEpoch;
            TransportKind = transportKind;
        }

        internal static DispatchContext FromSteamworks(
            ulong senderId,
            bool senderIsHost,
            long connectionGeneration)
            => new DispatchContext(
                senderId,
                senderIsHost,
                connectionGeneration,
                0,
                DispatchTransportKind.Steamworks);

        internal static DispatchContext FromRiptide(
            ulong senderId,
            bool senderIsHost,
            long connectionGeneration,
            long sessionEpoch)
            => new DispatchContext(
                senderId,
                senderIsHost,
                connectionGeneration,
                sessionEpoch,
                DispatchTransportKind.Riptide);
    }

    public static class PacketHandler
    {
        public const int MaxPacketSize = MultiplayerPersistentRoot.MaximumWireBytes;

        public static void HandleIncoming(byte[] data, DispatchContext context)
            => TryHandleIncoming(data, context);

        internal static bool TryHandleIncoming(
            byte[] data,
            DispatchContext context)
        {
            if (data == null
                || data.Length < sizeof(int)
                || data.Length > MaxPacketSize
                || context.SenderId == 0
                || context.ConnectionGeneration <= 0
                || context.SessionEpoch < 0)
                return false;

            var source = new TrustedTransportIdentity(
                context.SenderId,
                context.SenderIsHost,
                context.ConnectionGeneration,
                context.SessionEpoch);
            return MultiplayerRuntimeBootstrap.TryReceive(
                data, source, out PersistentIngressStatus status)
                && status == PersistentIngressStatus.Applied;
        }
    }
}
