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

        /// <summary>
        /// Whether Steam itself gates entry to this lobby, rather than a
        /// password. A private lobby admits only people the host invited or
        /// befriended, which Steam decides before any hello is ever sent.
        /// </summary>
        /// <remarks>
        /// The two are alternatives, never layers, and the constructor refuses
        /// the combination rather than leaving it to each caller. A password on
        /// a private lobby would be asking someone the host personally invited
        /// to independently prove what the invitation already asserted -- and
        /// it is the reason an accepted invite used to stall on a password
        /// prompt. Making it unrepresentable here means no admission exemption
        /// has to exist: an invited joiner offers the empty password, and the
        /// host's proof comparison accepts it like any other, on the one path
        /// every joiner takes.
        /// </remarks>
        public bool IsPrivateLobby { get; }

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
            : this(bindAddress, port, transport, lobbyPassword, false) { }

        public HostActivationRequest(
            string bindAddress,
            ushort port,
            SessionTransportKind transport,
            LobbySessionPassword lobbyPassword,
            bool isPrivateLobby)
        {
            if (string.IsNullOrWhiteSpace(bindAddress))
                throw new ArgumentException("Bind address is required.", nameof(bindAddress));
            if (port == 0)
                throw new ArgumentOutOfRangeException(nameof(port));
            if (!Enum.IsDefined(typeof(SessionTransportKind), transport))
                throw new ArgumentOutOfRangeException(nameof(transport));
            if (lobbyPassword == null)
                throw new ArgumentNullException(nameof(lobbyPassword));
            if (isPrivateLobby && lobbyPassword.IsRequired)
                throw new ArgumentException(
                    "A private lobby is gated by Steam and may not also carry a "
                    + "password; pass LobbySessionPassword.Open.",
                    nameof(lobbyPassword));
            BindAddress = bindAddress.Trim();
            Port = port;
            Transport = transport;
            LobbyPassword = lobbyPassword;
            IsPrivateLobby = isPrivateLobby;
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

        /// <summary>
        /// Whether a host or join attempt is under way, from the first request
        /// through the running session.
        /// </summary>
        /// <remarks>
        /// Wider than "holds the world" on purpose. Its one consumer decides
        /// whether a new sim-scheduler registration takes the canonical
        /// first-step offset, and the host reaches HostLoading before it asks
        /// for the world while the client reaches ClientLoading around the
        /// call that starts its load. Opening one state early costs nothing --
        /// the world those registrations belong to is discarded by the load
        /// that follows -- whereas opening one state late would let GameClock
        /// register with this process's own offset, which is the whole defect.
        /// Idle and Terminated are excluded: no attempt is running in either,
        /// and Terminated waits out a world unload that ends the session.
        /// </remarks>
        public bool IsSessionUnderway => StateIsSessionUnderway(State);

        internal static bool StateIsSessionUnderway(SessionState state)
            => state is not (SessionState.Idle or SessionState.Terminated);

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

        /// <summary>
        /// Why the most recent host or join attempt ended unsuccessfully, or
        /// null when the last thing that happened was not a failure.
        /// </summary>
        /// <remarks>
        /// Stated, not inferred from the state. A refused attempt that never
        /// took the world hands the port straight back to Idle so the next
        /// attempt is not poisoned by the last one, which means the state alone
        /// no longer distinguishes "nothing has happened" from "the host said
        /// no". A reader that inferred failure from a terminal state name would
        /// have waited out its own timeout instead. It survives until the next
        /// attempt begins or the session is deliberately stopped.
        /// </remarks>
        public string LastFailure { get; }

        internal SessionActivationStatus(
            SessionState state,
            SessionTransportKind? transport,
            string detail,
            bool? lobbyPasswordRequired,
            string lastFailure)
        {
            if (transport.HasValue
                && !Enum.IsDefined(typeof(SessionTransportKind), transport.Value))
                throw new ArgumentOutOfRangeException(nameof(transport));
            State = state;
            Transport = transport;
            Detail = detail ?? string.Empty;
            LobbyPasswordRequired = lobbyPasswordRequired;
            LastFailure = string.IsNullOrWhiteSpace(lastFailure)
                ? null
                : lastFailure;
        }
    }

    /// <summary>
    /// The half of a canonical join point the session owner drives: the host's
    /// own reload of the artifact the control plane just armed one for.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="ISessionActivationPort"/> on purpose. That port
    /// is the player-facing surface -- host, join, terminate, read -- and every
    /// implementation of it owes all four. This is one internal seam between
    /// two objects that already know about each other, and widening the public
    /// port for it would oblige every stand-in in the tests to grow a method
    /// none of them can meaningfully answer.
    /// </remarks>
    internal interface IHostJoinPointReloadOwner
    {
        /// <summary>
        /// Reloads the host's own world from the named artifact. Returns an
        /// empty string on success and the reason otherwise.
        /// </summary>
        string BeginHostJoinPointReload(SealedCanonicalArtifact artifact);
    }

    public interface ISessionActivationPort
    {
        SessionActivationOutcome TryBeginHost(HostActivationRequest request);
        SessionActivationOutcome TryBeginClient(ClientActivationRequest request);
        SessionActivationOutcome TryTerminate();
        SessionActivationStatus Read();

        /// <summary>
        /// Retires the previous attempt's verdict because a new attempt has
        /// started -- before anything asynchronous runs, not after.
        /// </summary>
        /// <remarks>
        /// <see cref="TryBeginClient"/> already clears
        /// <see cref="SessionActivationStatus.LastFailure"/>, and for LAN that
        /// is enough because the caller invokes it directly. Steam does not:
        /// the caller starts a lobby join or creation and
        /// <c>TryBeginClient</c> only runs from Steam's callback, seconds
        /// later. For that whole window the port still reports the previous
        /// attempt's failure with the state back at Idle -- which is exactly
        /// the signal both readers use to mean "this attempt was refused".
        ///
        /// Measured, not theorised: joining a password-protected lobby with
        /// the wrong password and then immediately with the right one made
        /// the host log <c>hello admitted: Applied</c> while the joiner was
        /// still being told <c>the lobby password does not match</c>. The CLI
        /// abandoned a join that went on to reach ClientLive, and the host sat
        /// in <c>join-hold</c> holding its ticks for a peer nobody was still
        /// waiting for. In the lobby dialog the same read makes
        /// <c>SettlePendingInvite</c> re-prompt for the password and call
        /// <c>LeaveLobby</c>, which cancels the corrected join in flight.
        /// </remarks>
        void NoteAttemptStarting();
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
