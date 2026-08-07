using System;
using Steamworks;

namespace ONI_Together.Multiplayer.Integration.Transport.Steamworks
{
    public enum SteamLobbyFactKind
    {
        HostLobbyCreated = 1,
        ClientLobbyEntered = 2,
        LobbyLeft = 3,
        LobbyOperationFailed = 4
    }

    public sealed class SteamLobbyFactContext
    {
        public long CallbackGeneration { get; }
        public CSteamID LobbyId { get; }
        public ulong HostPlatformId { get; }

        public SteamLobbyFactContext(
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

    public sealed class SteamLobbyFact
    {
        public SteamLobbyFactKind Kind { get; }
        public SteamLobbyFactContext Context { get; }
        public string Reason { get; }

        public SteamLobbyFact(
            SteamLobbyFactKind kind,
            SteamLobbyFactContext context,
            string reason)
        {
            if (!Enum.IsDefined(typeof(SteamLobbyFactKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            Kind = kind;
            Context = context ?? throw new ArgumentNullException(nameof(context));
            Reason = reason ?? string.Empty;
        }
    }

    public interface ISteamLobbyFactSink
    {
        void Publish(SteamLobbyFact fact);
    }
}
