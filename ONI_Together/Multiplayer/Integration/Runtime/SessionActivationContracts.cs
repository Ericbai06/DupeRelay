using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public enum SessionState
    {
        Idle = 0,
        HostArming = 1,
        HostLoading = 2,
        HostLive = 3,
        ClientJoining = 4,
        ClientLoading = 5,
        ClientLive = 6,
        Terminated = 7
    }

    internal enum SessionCellKind
    {
        Accept = 1,
        Reject = 2,
        Reset = 3
    }

    public enum SessionTransportKind
    {
        Lan = 1,
        Steam = 2
    }

    public sealed class HostActivationRequest
    {
        public string BindAddress { get; }
        public ushort Port { get; }
        public SessionTransportKind Transport { get; }

        /// <summary>
        /// The password this lobby will require. Stated on every host request,
        /// with no overload that omits it: a caller that has not decided is a
        /// caller about to open a lobby whose access it has not decided.
        /// </summary>
        public LobbySessionPassword LobbyPassword { get; }

        public HostActivationRequest(
            string bindAddress,
            ushort port,
            LobbySessionPassword lobbyPassword)
            : this(bindAddress, port, SessionTransportKind.Lan, lobbyPassword) { }

        public HostActivationRequest(
            string bindAddress,
            ushort port,
            SessionTransportKind transport,
            LobbySessionPassword lobbyPassword)
        {
            if (string.IsNullOrWhiteSpace(bindAddress))
                throw new ArgumentException("Bind address is required.", nameof(bindAddress));
            if (port == 0)
                throw new ArgumentOutOfRangeException(nameof(port));
            if (!Enum.IsDefined(typeof(SessionTransportKind), transport))
                throw new ArgumentOutOfRangeException(nameof(transport));
            BindAddress = bindAddress.Trim();
            Port = port;
            Transport = transport;
            LobbyPassword = lobbyPassword
                ?? throw new ArgumentNullException(nameof(lobbyPassword));
        }
    }

    public sealed class ClientActivationRequest
    {
        public string HostAddress { get; }
        public ushort Port { get; }
        public ulong SteamHostPlatformId { get; }
        public SessionTransportKind Transport { get; }

        /// <summary>
        /// The password this joiner offers. Stated on every join request; a
        /// joiner that named none offers <see cref="LobbySessionPassword.Open"/>,
        /// which a protected host refuses like any other wrong password.
        /// </summary>
        public LobbySessionPassword LobbyPassword { get; }

        public ClientActivationRequest(
            string hostAddress,
            ushort port,
            LobbySessionPassword lobbyPassword)
            : this(hostAddress, port, SessionTransportKind.Lan, 0, lobbyPassword) { }

        public ClientActivationRequest(
            ulong steamHostPlatformId,
            LobbySessionPassword lobbyPassword)
            : this(string.Empty, 0, SessionTransportKind.Steam, steamHostPlatformId,
                lobbyPassword) { }

        private ClientActivationRequest(
            string hostAddress,
            ushort port,
            SessionTransportKind transport,
            ulong steamHostPlatformId,
            LobbySessionPassword lobbyPassword)
        {
            if (!Enum.IsDefined(typeof(SessionTransportKind), transport))
                throw new ArgumentOutOfRangeException(nameof(transport));
            if (transport == SessionTransportKind.Lan
                && string.IsNullOrWhiteSpace(hostAddress))
                throw new ArgumentException("Host address is required.", nameof(hostAddress));
            if (transport == SessionTransportKind.Lan && port == 0)
                throw new ArgumentOutOfRangeException(nameof(port));
            if (transport == SessionTransportKind.Steam
                && steamHostPlatformId == 0)
                throw new ArgumentOutOfRangeException(nameof(steamHostPlatformId));
            HostAddress = hostAddress.Trim();
            Port = port;
            SteamHostPlatformId = steamHostPlatformId;
            Transport = transport;
            LobbyPassword = lobbyPassword
                ?? throw new ArgumentNullException(nameof(lobbyPassword));
        }
    }

    public enum SessionActivationOutcomeCode
    {
        Applied = 1,
        AwaitingNativeSpawn = 2,
        AwaitingClientMaterial = 3,
        AlreadyActive = 4,
        Rejected = 5,
        Terminated = 6,
        AwaitingSteamLobby = 7
    }

    public sealed class SessionActivationOutcome
    {
        public SessionActivationOutcomeCode Code { get; }
        public SessionState State { get; }
        public string Detail { get; }

        internal SessionActivationOutcome(
            SessionActivationOutcomeCode code,
            SessionState state,
            string detail)
        {
            Code = code;
            State = state;
            Detail = detail ?? string.Empty;
        }
    }

    public sealed class SessionActivationStatus
    {
        public SessionState State { get; }
        public SessionTransportKind? Transport { get; }
        public string Detail { get; }

        /// <summary>
        /// Whether this session's lobby password is non-empty. Null outside a
        /// session, where there is no lobby to describe.
        /// </summary>
        /// <remarks>
        /// The read side, such as it is without a lobby browser: a host can
        /// confirm the lobby it opened is the protected one it meant to open,
        /// and a joiner can see whether it offered a password at all. It says
        /// nothing about what the password is.
        /// </remarks>
        public bool? LobbyPasswordRequired { get; }

        internal SessionActivationStatus(
            SessionState state,
            SessionTransportKind? transport,
            string detail,
            bool? lobbyPasswordRequired)
        {
            if (transport.HasValue
                && !Enum.IsDefined(typeof(SessionTransportKind), transport.Value))
                throw new ArgumentOutOfRangeException(nameof(transport));
            State = state;
            Transport = transport;
            Detail = detail ?? string.Empty;
            LobbyPasswordRequired = lobbyPasswordRequired;
        }
    }

    public interface ISessionActivationPort
    {
        SessionActivationOutcome TryBeginHost(HostActivationRequest request);
        SessionActivationOutcome TryBeginClient(ClientActivationRequest request);
        SessionActivationOutcome TryTerminate();
        SessionActivationStatus Read();
    }

    internal interface IHostSaveLoadPort
    {
        bool IsHostSaveLoadPending { get; }
        SessionActivationOutcome TryLoadHostSave(
            string artifactId,
            HostActivationRequest request);
    }

    internal interface IClientSessionActivationObserver
    {
        void OnClientTransportFault(TransportPumpOutcome outcome);
        void OnClientReadyCommitted();
    }

    internal interface IWorldUnloadSessionResetObserver
    {
        void ResetAfterWorldUnload();
    }
}
