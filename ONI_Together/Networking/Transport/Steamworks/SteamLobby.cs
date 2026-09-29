using System;
using System.Collections.Generic;
using System.Globalization;
using ONI_Together.Diagnostics;
using Steamworks;

namespace ONI_Together.Multiplayer.Integration.Transport.Steamworks
{
    public static partial class SteamLobby
    {
        private static Callback<LobbyCreated_t> _lobbyCreated;
        private static Callback<GameLobbyJoinRequested_t> _lobbyJoinRequested;
        private static Callback<LobbyChatUpdate_t> _lobbyChatUpdate;
        private static System.Action _onLobbyCreatedSuccess;
        private static System.Action<string> _onLobbyCreatedError;
        private static Func<bool> _canStartPendingLobby;
        private static long _nextJoinGeneration;
        private static long _nextCreateGeneration;
        private static long _pendingCreateGeneration;
        private static long _activeLobbyGeneration;
        private static ulong _activeLobbyHostId;
        private static ushort _pendingVirtualPort;
        private static bool _pendingRequiresPassword;
        private static bool _pendingIsPrivate;
        private static bool _activeIsPrivate;
        private static bool _activeRequiresPassword;
        private static ushort _activeVirtualPort;
        private static LobbyJoinAttempt _pendingJoin;
        private static bool _initialized;
        private static bool _launchInviteChecked;
        private static Action<ulong> _lobbyReadyHandler;
        private static SteamInviteReceivedHandler _inviteReceivedHandler;

        /// <summary>
        /// How an accepted invite reaches the UI: the lobby, whether its host
        /// requires a password, and the names to show while asking.
        /// </summary>
        public delegate void SteamInviteReceivedHandler(
            ulong lobbyId,
            bool requiresPassword,
            string lobbyName,
            string hostName);

        public static readonly List<CSteamID> LobbyMembers = new List<CSteamID>();
        public static CSteamID CurrentLobby { get; private set; } = CSteamID.Nil;
        public static bool InLobby => CurrentLobby.IsValid();
        public static ulong CurrentHostPlatformId => _activeLobbyHostId;
        public static ushort CurrentVirtualPort => _activeVirtualPort;
        public static int MaxLobbySize { get; private set; }

        internal static void SetLobbyReadyHandler(Action<ulong> handler)
            => _lobbyReadyHandler = handler;

        internal static void SetInviteReceivedHandler(
            SteamInviteReceivedHandler handler)
            => _inviteReceivedHandler = handler;

        /// <summary>
        /// The invite path for a game that was not running: Steam launches it
        /// with "+connect_lobby &lt;id&gt;" instead of firing the join-requested
        /// callback. Checked once per process, after Steam is up.
        /// </summary>
        public static void CheckLaunchInvite()
        {
            if (_launchInviteChecked || !SteamManager.Initialized) return;
            _launchInviteChecked = true;
            string[] arguments = Environment.GetCommandLineArgs();
            for (int index = 0; index < arguments.Length - 1; index++)
            {
                if (!string.Equals(
                        arguments[index], "+connect_lobby",
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!ulong.TryParse(arguments[index + 1], out ulong lobbyId)
                    || lobbyId == 0)
                    return;
                ProductionLog.Log(
                    "[SteamLobby] Launch invite: lobby=" + lobbyId + ".");
                RequestLobbyMetadata(
                    new CSteamID(lobbyId), HandleInvitedLobbyMetadata);
                return;
            }
        }

        private sealed class LobbyJoinAttempt
        {
            internal readonly long Generation;
            internal readonly CSteamID LobbyId;
            internal readonly System.Action<CSteamID> OnJoined;
            internal readonly System.Action<string> OnError;
            internal CallResult<LobbyEnter_t> Result;

            internal LobbyJoinAttempt(
                long generation,
                CSteamID lobbyId,
                System.Action<CSteamID> onJoined,
                System.Action<string> onError)
            {
                Generation = generation;
                LobbyId = lobbyId;
                OnJoined = onJoined;
                OnError = onError;
            }
        }

        public static void Initialize()
        {
            if (!SteamManager.Initialized || _initialized) return;
            _initialized = true;
            _lobbyCreated = Callback<LobbyCreated_t>.Create(OnLobbyCreated);
            _lobbyJoinRequested = Callback<GameLobbyJoinRequested_t>.Create(OnLobbyJoinRequested);
            _lobbyChatUpdate = Callback<LobbyChatUpdate_t>.Create(OnLobbyChatUpdate);
            InitializeLobbyDataCallback();
        }

        /// <summary>
        /// Opens a Steam lobby for one session.
        /// </summary>
        /// <remarks>
        /// <paramref name="requiresPassword"/> and <paramref name="isPrivate"/>
        /// are stated by the caller rather than read from the saved
        /// configuration: both are session inputs, and the metadata this writes
        /// has to describe the session actually being opened. The password is
        /// advertising only -- what enforces it is the host's admission of each
        /// hello -- so a joiner cannot get in by lying about having read it.
        ///
        /// <paramref name="isPrivate"/> is the other kind of gate, and Steam
        /// rather than this mod enforces it: a friends-only lobby is not
        /// enterable by someone the host did not invite or befriend. It
        /// replaces a <c>lobbyType</c> parameter that every caller passed and
        /// nothing ever read -- the type was recomputed from configuration
        /// two lines down, so the argument was decoration.
        /// </remarks>
        public static void CreateLobby(
            ushort virtualPort,
            bool requiresPassword,
            bool isPrivate,
            System.Action onSuccess = null,
            System.Action<string> onError = null,
            Func<bool> canStart = null)
        {
            if (virtualPort == 0)
            {
                onError?.Invoke("Steam virtual port is unavailable.");
                return;
            }
            if (!SteamManager.Initialized)
            {
                onError?.Invoke("Steam is not initialized.");
                return;
            }
            if (InLobby)
            {
                onError?.Invoke("Cannot create a Steam lobby while already in one.");
                return;
            }
            if (_pendingCreateGeneration > 0)
            {
                onError?.Invoke("A Steam lobby creation callback is already pending.");
                return;
            }
            MaxLobbySize = Configuration.GetHostProperty<int>("MaxLobbySize");
            _onLobbyCreatedSuccess = onSuccess;
            _onLobbyCreatedError = onError;
            _canStartPendingLobby = canStart;
            _pendingVirtualPort = virtualPort;
            _pendingRequiresPassword = requiresPassword;
            _pendingIsPrivate = isPrivate;
            _pendingCreateGeneration = ++_nextCreateGeneration;
            SteamMatchmaking.CreateLobby(
                isPrivate
                    ? ELobbyType.k_ELobbyTypeFriendsOnly
                    : ELobbyType.k_ELobbyTypePublic,
                MaxLobbySize);
        }

        public static void LeaveLobby()
        {
            CancelPendingJoin();
            ClearPendingLobbyCreation();
            TryLeaveLobby(CurrentLobby, "leave request");
            ClearLobbyState();
            SteamRichPresence.Clear();
        }

        private static void OnLobbyCreated(LobbyCreated_t callback)
        {
            if (_pendingCreateGeneration <= 0 || !CanStartPendingLobby())
            {
                TryLeaveLobby(new CSteamID(callback.m_ulSteamIDLobby), "stale create callback");
                ClearPendingLobbyCreation();
                return;
            }
            if (callback.m_eResult != EResult.k_EResultOK)
            {
                FailPendingLobbyCreation(
                    "Steam lobby creation failed: " + callback.m_eResult + ".");
                return;
            }
            CurrentLobby = new CSteamID(callback.m_ulSteamIDLobby);
            _activeLobbyGeneration = _pendingCreateGeneration;
            _activeLobbyHostId = SteamUser.GetSteamID().m_SteamID;
            _activeVirtualPort = _pendingVirtualPort;
            _activeRequiresPassword = _pendingRequiresPassword;
            _activeIsPrivate = _pendingIsPrivate;
            WriteHostLobbyMetadata(_activeVirtualPort);
            SteamRichPresence.SetLobbyInfo(CurrentLobby, "Multiplayer - Hosting Lobby");
            RefreshLobbyMembers();
            System.Action success = _onLobbyCreatedSuccess;
            ClearPendingLobbyCreation();
            success?.Invoke();
        }

        private static void WriteHostLobbyMetadata(ushort virtualPort)
        {
            SteamMatchmaking.SetLobbyData(CurrentLobby, "name", SteamFriends.GetPersonaName() + "'s Lobby");
            SteamMatchmaking.SetLobbyData(CurrentLobby, "host", SteamUser.GetSteamID().m_SteamID.ToString());
            SteamMatchmaking.SetLobbyData(CurrentLobby, "hostname", SteamFriends.GetPersonaName());
            SteamMatchmaking.SetLobbyData(CurrentLobby, "relay", "steam");
            SteamMatchmaking.SetLobbyData(
                CurrentLobby,
                "virtual_port",
                virtualPort.ToString(CultureInfo.InvariantCulture));
            // The session's visibility, not the saved setting: this used to be
            // read from configuration a second time, so a setting changed
            // between opening the lobby and writing its metadata advertised a
            // gate the lobby did not have.
            SteamMatchmaking.SetLobbyData(
                CurrentLobby, "visibility", _activeIsPrivate ? "private" : "public");
            SteamMatchmaking.SetLobbyData(CurrentLobby, "is_spacedout", DlcManager.IsExpansion1Active() ? "1" : "0");
            // The session's own password, not a saved setting: a lobby that
            // advertised the last launch's configuration would be telling
            // joiners something the host is not enforcing.
            SteamMatchmaking.SetLobbyData(
                CurrentLobby, "has_password", _activeRequiresPassword ? "1" : "0");
            SteamMatchmaking.SetLobbyData(CurrentLobby, "region", GetLocalRegion());
            SteamMatchmaking.SetLobbyData(CurrentLobby, "game_id", "oni_multiplayer");
        }

        private static bool CanStartPendingLobby()
        {
            try { return _canStartPendingLobby?.Invoke() ?? true; }
            catch (Exception exception)
            {
                ProductionLog.LogWarning("[SteamLobby] Create guard failed: " + exception.Message);
                return false;
            }
        }

        private static void FailPendingLobbyCreation(string reason)
        {
            System.Action<string> failure = _onLobbyCreatedError;
            ClearPendingLobbyCreation();
            LeaveLobby();
            ProductionLog.LogError("[SteamLobby] " + reason);
            failure?.Invoke(reason);
        }

        private static void ClearPendingLobbyCreation()
        {
            _onLobbyCreatedSuccess = null;
            _onLobbyCreatedError = null;
            _canStartPendingLobby = null;
            _pendingVirtualPort = 0;
            _pendingRequiresPassword = false;
            _pendingIsPrivate = false;
            _pendingCreateGeneration = 0;
        }

        public static void JoinLobby(
            CSteamID lobbyId,
            System.Action<CSteamID> onJoinedLobby = null)
            => TryJoinLobby(lobbyId, onJoinedLobby, null);

        /// <summary>
        /// Enters a Steam lobby. It takes no password.
        /// </summary>
        /// <remarks>
        /// It used to, and did nothing with it that any host ever read. Entering
        /// the lobby is not being admitted to the session: the joiner's password
        /// travels in its hello and the host decides there. Leaving a password
        /// parameter here would suggest a second place the decision is made.
        /// </remarks>
        internal static bool TryJoinLobby(
            CSteamID lobbyId,
            System.Action<CSteamID> onJoinedLobby,
            System.Action<string> onError)
        {
            if (!SteamManager.Initialized || !lobbyId.IsValid())
            {
                ReportLobbyJoinFailure(onError, "Steam lobby ID is unavailable.");
                return false;
            }
            if (InLobby) LeaveLobby();
            CancelPendingJoin();
            long generation = ++_nextJoinGeneration;
            var attempt = new LobbyJoinAttempt(generation, lobbyId, onJoinedLobby, onError);
            _pendingJoin = attempt;
            attempt.Result = CallResult<LobbyEnter_t>.Create(
                (callback, ioFailure) => OnLobbyEntered(generation, callback, ioFailure));
            attempt.Result.Set(SteamMatchmaking.JoinLobby(lobbyId));
            return true;
        }

        private static void OnLobbyEntered(
            long generation,
            LobbyEnter_t callback,
            bool ioFailure)
        {
            CSteamID lobbyId = new CSteamID(callback.m_ulSteamIDLobby);
            LobbyJoinAttempt attempt = _pendingJoin;
            if (attempt == null || attempt.Generation != generation
                || attempt.LobbyId != lobbyId)
            {
                if (Succeeded(ioFailure, callback)) TryLeaveLobby(lobbyId, "stale join callback");
                return;
            }
            if (!Succeeded(ioFailure, callback))
            {
                var response = (EChatRoomEnterResponse)callback.m_EChatRoomEnterResponse;
                ProductionLog.LogWarning("[SteamLobby] Entry response=" + response
                    + " code=" + callback.m_EChatRoomEnterResponse + " ioFailure=" + ioFailure);
                FailPendingLobbyJoin(generation, DescribeEntryFailure(ioFailure, response), lobbyId);
                return;
            }
            string host = SteamMatchmaking.GetLobbyData(lobbyId, "host");
            if (!ulong.TryParse(host, out ulong hostId) || hostId == 0)
            {
                FailPendingLobbyJoin(generation, "Steam lobby host metadata is invalid.", lobbyId);
                return;
            }
            string virtualPortText = SteamMatchmaking.GetLobbyData(
                lobbyId, "virtual_port");
            if (!ushort.TryParse(
                    virtualPortText,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out ushort virtualPort)
                || virtualPort == 0)
            {
                FailPendingLobbyJoin(
                    generation,
                    "Steam lobby virtual port metadata is invalid.",
                    lobbyId);
                return;
            }
            CurrentLobby = lobbyId;
            _activeLobbyGeneration = generation;
            _activeLobbyHostId = hostId;
            _activeVirtualPort = virtualPort;
            SteamRichPresence.SetLobbyInfo(CurrentLobby, "Multiplayer - In Lobby");
            RefreshLobbyMembers();
            System.Action<CSteamID> success = attempt.OnJoined;
            CompletePendingJoin(generation);
            success?.Invoke(CurrentLobby);
            // One owner per lobby entry. The ambient handler is the owner of
            // entries nobody in this process asked for -- an accepted invite --
            // and of entries whose initiator deliberately left the session to
            // it. An attempt that brought its own continuation has already
            // begun the join by the line above, so calling the ambient handler
            // as well begins a second one, which the activation state machine
            // answers "join is not accepted in this state". That refusal was
            // logged on every Steam join, immediately before the join that did
            // work: a guaranteed rejection followed by a recovery, which reads
            // as a defect every time anyone looks at the log.
            if (success == null) _lobbyReadyHandler?.Invoke(hostId);
        }

        private static bool Succeeded(bool ioFailure, LobbyEnter_t callback)
            => !ioFailure && (EChatRoomEnterResponse)callback.m_EChatRoomEnterResponse
                == EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess;

        internal static string DescribeEntryFailure(bool ioFailure, EChatRoomEnterResponse response)
        {
            if (ioFailure)
                return "Steam could not reach this lobby. Check your connection and try again.";
            return response switch
            {
                EChatRoomEnterResponse.k_EChatRoomEnterResponseDoesntExist =>
                    "This Steam lobby has closed. Ask the host for a new lobby code.",
                EChatRoomEnterResponse.k_EChatRoomEnterResponseFull =>
                    "This Steam lobby is full. Ask the host to make room.",
                EChatRoomEnterResponse.k_EChatRoomEnterResponseNotAllowed =>
                    "Steam has not granted access to this lobby. Ask the host for an invitation.",
                EChatRoomEnterResponse.k_EChatRoomEnterResponseRatelimitExceeded =>
                    "Steam is limiting repeated join attempts. Wait a moment before trying again.",
                EChatRoomEnterResponse.k_EChatRoomEnterResponseMemberBlockedYou =>
                    "A member of this lobby has blocked your Steam account.",
                EChatRoomEnterResponse.k_EChatRoomEnterResponseYouBlockedMember =>
                    "You have blocked a member of this Steam lobby.",
                EChatRoomEnterResponse.k_EChatRoomEnterResponseBanned =>
                    "Your Steam account is banned from this lobby.",
                EChatRoomEnterResponse.k_EChatRoomEnterResponseLimited or
                    EChatRoomEnterResponse.k_EChatRoomEnterResponseCommunityBan =>
                    "Steam account restrictions prevent joining this lobby.",
                _ => "Steam could not enter this lobby. Try again or ask the host to reopen it.",
            };
        }

        private static void FailPendingLobbyJoin(
            long generation,
            string reason,
            CSteamID lobbyId)
        {
            LobbyJoinAttempt attempt = _pendingJoin;
            if (attempt == null || attempt.Generation != generation) return;
            System.Action<string> failure = attempt.OnError;
            attempt.Result?.Cancel();
            _pendingJoin = null;
            TryLeaveLobby(lobbyId, "failed join");
            ClearLobbyState();
            ProductionLog.LogError("[SteamLobby] " + reason);
            failure?.Invoke(reason);
        }

        private static void CompletePendingJoin(long generation)
        {
            if (_pendingJoin?.Generation != generation) return;
            _pendingJoin.Result = null;
            _pendingJoin = null;
        }

        private static void ReportLobbyJoinFailure(System.Action<string> observer, string reason)
        {
            ProductionLog.LogError("[SteamLobby] " + reason);
            observer?.Invoke(reason);
        }

        internal static bool HasPendingJoin => _pendingJoin != null;

        internal static void CancelPendingJoin()
        {
            LobbyJoinAttempt attempt = _pendingJoin;
            _pendingJoin = null;
            attempt?.Result?.Cancel();
            if (attempt != null) TryLeaveLobby(attempt.LobbyId, "cancelled join");
        }

        private static void OnLobbyChatUpdate(LobbyChatUpdate_t callback)
        {
            if (!InLobby || callback.m_ulSteamIDLobby != CurrentLobby.m_SteamID) return;
            RefreshLobbyMembers();
        }

        private static void RefreshLobbyMembers()
        {
            LobbyMembers.Clear();
            if (!InLobby) return;
            int count = SteamMatchmaking.GetNumLobbyMembers(CurrentLobby);
            for (int index = 0; index < count; index++)
            {
                LobbyMembers.Add(
                    SteamMatchmaking.GetLobbyMemberByIndex(CurrentLobby, index));
            }
        }

        public static List<CSteamID> GetAllLobbyMembers()
            => InLobby ? new List<CSteamID>(LobbyMembers) : new List<CSteamID>();

        public static bool LobbyRequiresPassword(CSteamID lobbyId)
            => TryGetLobbyPasswordRequirement(lobbyId, out bool required) && required;

        public static string GetLocalRegion()
        {
            string region = Configuration.Instance.Host.Lobby.Region;
            return string.IsNullOrWhiteSpace(region) ? "AUTO" : region;
        }

        private static bool IsLocalLobbyOwner()
            => InLobby && SteamMatchmaking.GetLobbyOwner(CurrentLobby) == SteamUser.GetSteamID();

        private static void TryLeaveLobby(CSteamID lobby, string context)
        {
            if (!SteamManager.Initialized || !lobby.IsValid()) return;
            try { SteamMatchmaking.LeaveLobby(lobby); }
            catch (Exception exception)
            {
                ProductionLog.LogWarning(
                    "[SteamLobby] Could not leave " + context + ": " + exception.Message);
            }
        }

        private static void ClearLobbyState()
        {
            _hostWorldReady = false;
            CurrentLobby = CSteamID.Nil;
            MaxLobbySize = 0;
            _activeRequiresPassword = false;
            _activeIsPrivate = false;
            _activeLobbyGeneration = 0;
            _activeLobbyHostId = 0;
            _activeVirtualPort = 0;
            LobbyMembers.Clear();
        }
    }
}
