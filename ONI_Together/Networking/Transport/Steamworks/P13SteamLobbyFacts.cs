using System;
using Steamworks;

namespace ONI_Together.Networking.Transport.Steamworks
{
    public enum P13SteamLobbyFactKind
    {
        HostLobbyCreated = 1,
        ClientLobbyEntered = 2,
        LobbyLeft = 3,
        LobbyOperationFailed = 4
    }

    public sealed class P13SteamLobbyFactContext
    {
        public long CallbackGeneration { get; }
        public CSteamID LobbyId { get; }
        public ulong HostPlatformId { get; }

        public P13SteamLobbyFactContext(
            long callbackGeneration,
            CSteamID lobbyId,
            ulong hostPlatformId)
        {
            if (callbackGeneration <= 0)
                throw new ArgumentOutOfRangeException(nameof(callbackGeneration));
            CallbackGeneration = callbackGeneration;
            LobbyId = lobbyId;
            HostPlatformId = hostPlatformId;
        }
    }

    public sealed class P13SteamLobbyFact
    {
        public P13SteamLobbyFactKind Kind { get; }
        public P13SteamLobbyFactContext Context { get; }
        public string Reason { get; }

        public P13SteamLobbyFact(
            P13SteamLobbyFactKind kind,
            P13SteamLobbyFactContext context,
            string reason)
        {
            if (!Enum.IsDefined(typeof(P13SteamLobbyFactKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            Kind = kind;
            Context = context ?? throw new ArgumentNullException(nameof(context));
            Reason = reason ?? string.Empty;
        }
    }

    public interface IP13SteamLobbyFactSink
    {
        void Publish(P13SteamLobbyFact fact);
    }
}
