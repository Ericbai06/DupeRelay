using System;
using System.Collections.Generic;
using System.Globalization;
using ONI_Together.Diagnostics;
using ONI_Together.Misc;
using Steamworks;

namespace ONI_Together.Multiplayer.Integration.Transport.Steamworks
{
    public static partial class SteamLobby
    {
        private static readonly object FactGate = new object();
        private static Callback<LobbyCreated_t> _lobbyCreated;
        private static Callback<GameLobbyJoinRequested_t> _lobbyJoinRequested;
        private static Callback<LobbyChatUpdate_t> _lobbyChatUpdate;
        private static ISteamLobbyFactSink _factSink;
        private static System.Action _onLobbyCreatedSuccess;
        private static System.Action<string> _onLobbyCreatedError;
        private static Func<bool> _canStartPendingLobby;
        private static long _nextJoinGeneration;
        private static long _nextCreateGeneration;
        private static long _pendingCreateGeneration;
        private static long _activeLobbyGeneration;
        private static ulong _activeLobbyHostId;
        private static ushort _pendingVirtualPort;
        private static ushort _activeVirtualPort;
        private static LobbyJoinAttempt _pendingJoin;
        private static string _pendingPasswordHash = string.Empty;
        private static bool _initialized;
        private static Action<ulong> _lobbyReadyHandler;

        public static readonly List<CSteamID> LobbyMembers = new List<CSteamID>();
        public static CSteamID CurrentLobby { get; private set; } = CSteamID.Nil;
        public static bool InLobby => CurrentLobby.IsValid();
        public static ulong CurrentHostPlatformId => _activeLobbyHostId;
        public static ushort CurrentVirtualPort => _activeVirtualPort;
        public static int MaxLobbySize { get; private set; }

        public static event System.Action<CSteamID> OnLobbyMembersRefreshed;
        public static event System.Action<ulong> OnLobbyReadyForSession;

        internal static void SetLobbyReadyHandler(Action<ulong> handler)
            => _lobbyReadyHandler = handler;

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

        public static void BindLobbyFactSink(ISteamLobbyFactSink sink)
        {
            if (sink == null) throw new ArgumentNullException(nameof(sink));
            lock (FactGate)
            {
                if (_factSink != null)
                    throw new InvalidOperationException(
                        "The Steam  lobby-fact sink is already bound.");
                _factSink = sink;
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

        public static void CreateLobby(
            ushort virtualPort,
            ELobbyType lobbyType = ELobbyType.k_ELobbyTypePublic,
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
            _pendingCreateGeneration = ++_nextCreateGeneration;
            ELobbyType configured = Configuration.Instance.Host.Lobby.IsPrivate
                ? ELobbyType.k_ELobbyTypeFriendsOnly
                : ELobbyType.k_ELobbyTypePublic;
            SteamMatchmaking.CreateLobby(configured, MaxLobbySize);
        }

        public static void LeaveLobby()
        {
            CancelPendingJoin();
            ClearPendingLobbyCreation();
            PublishLobbyFact(
                SteamLobbyFactKind.LobbyLeft,
                LobbyFactContext(
                    _activeLobbyGeneration, CurrentLobby, _activeLobbyHostId),
                "leave request");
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
            WriteHostLobbyMetadata(_activeVirtualPort);
            PublishLobbyFact(
                SteamLobbyFactKind.HostLobbyCreated,
                LobbyFactContext(
                    _activeLobbyGeneration, CurrentLobby, _activeLobbyHostId),
                string.Empty);
            SteamRichPresence.SetLobbyInfo(CurrentLobby, "Multiplayer - Hosting Lobby");
            RefreshLobbyMembers();
            System.Action success = _onLobbyCreatedSuccess;
            ClearPendingLobbyCreation();
            success?.Invoke();
            UpdateGameInfo();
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
            bool privateLobby = Configuration.Instance.Host.Lobby.IsPrivate;
            SteamMatchmaking.SetLobbyData(CurrentLobby, "visibility", privateLobby ? "private" : "public");
            SteamMatchmaking.SetLobbyData(CurrentLobby, "is_spacedout", DlcManager.IsExpansion1Active() ? "1" : "0");
            LobbySettings settings = Configuration.Instance.Host.Lobby;
            SteamMatchmaking.SetLobbyData(CurrentLobby, "password_hash", string.Empty);
            SteamMatchmaking.SetLobbyData(CurrentLobby, "auth_challenge", PasswordHelper.CreateChallenge());
            SteamMatchmaking.SetLobbyData(
                CurrentLobby, "has_password", HasConfiguredPassword(settings) ? "1" : "0");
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
            PublishLobbyFact(
                SteamLobbyFactKind.LobbyOperationFailed,
                LobbyFactContext(_pendingCreateGeneration, CurrentLobby, 0),
                reason);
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
            _pendingCreateGeneration = 0;
        }

        public static void JoinLobby(
            CSteamID lobbyId,
            System.Action<CSteamID> onJoinedLobby = null,
            string password = null)
            => TryJoinLobby(lobbyId, onJoinedLobby, password, null);

        internal static bool TryJoinLobby(
            CSteamID lobbyId,
            System.Action<CSteamID> onJoinedLobby,
            string password,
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
            _pendingPasswordHash = string.IsNullOrEmpty(password)
                ? string.Empty : PasswordHelper.HashPassword(password);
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
                FailPendingLobbyJoin(generation, "Steam lobby entry was rejected.", lobbyId);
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
            PublishLobbyFact(
                SteamLobbyFactKind.ClientLobbyEntered,
                LobbyFactContext(generation, lobbyId, hostId),
                string.Empty);
            SteamRichPresence.SetLobbyInfo(CurrentLobby, "Multiplayer - In Lobby");
            RefreshLobbyMembers();
            System.Action<CSteamID> success = attempt.OnJoined;
            CompletePendingJoin(generation);
            success?.Invoke(CurrentLobby);
            OnLobbyReadyForSession?.Invoke(hostId);
            _lobbyReadyHandler?.Invoke(hostId);
        }

        private static bool Succeeded(bool ioFailure, LobbyEnter_t callback)
            => !ioFailure && (EChatRoomEnterResponse)callback.m_EChatRoomEnterResponse
                == EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess;

        private static void FailPendingLobbyJoin(
            long generation,
            string reason,
            CSteamID lobbyId)
        {
            LobbyJoinAttempt attempt = _pendingJoin;
            if (attempt == null || attempt.Generation != generation) return;
            System.Action<string> failure = attempt.OnError;
            PublishLobbyFact(
                SteamLobbyFactKind.LobbyOperationFailed,
                LobbyFactContext(generation, lobbyId, 0),
                reason);
            attempt.Result?.Cancel();
            _pendingJoin = null;
            _pendingPasswordHash = string.Empty;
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
            _pendingPasswordHash = string.Empty;
            attempt?.Result?.Cancel();
            if (attempt != null) TryLeaveLobby(attempt.LobbyId, "cancelled join");
        }

        private static void OnLobbyChatUpdate(LobbyChatUpdate_t callback)
        {
            if (!InLobby || callback.m_ulSteamIDLobby != CurrentLobby.m_SteamID) return;
            RefreshLobbyMembers();
        }

        internal static bool RemoveLobbyMemberIfTransportClosed(ulong userId)
        {
            int index = LobbyMembers.FindIndex(member => member.m_SteamID == userId);
            if (index < 0) return false;
            LobbyMembers.RemoveAt(index);
            return true;
        }

        private static void RefreshLobbyMembers()
        {
            LobbyMembers.Clear();
            if (!InLobby) return;
            int count = SteamMatchmaking.GetNumLobbyMembers(CurrentLobby);
            for (int index = 0; index < count; index++)
            {
                CSteamID member = SteamMatchmaking.GetLobbyMemberByIndex(CurrentLobby, index);
                LobbyMembers.Add(member);
                OnLobbyMembersRefreshed?.Invoke(member);
            }
        }

        public static List<CSteamID> GetAllLobbyMembers()
            => InLobby ? new List<CSteamID>(LobbyMembers) : new List<CSteamID>();

        public static bool IsCurrentLobbyMember(ulong clientId)
        {
            if (!InLobby || clientId == 0) return false;
            return LobbyMembers.Exists(member => member.m_SteamID == clientId);
        }

        public static bool LobbyRequiresPassword(CSteamID lobbyId)
            => TryGetLobbyPasswordRequirement(lobbyId, out bool required) && required;

        public static byte[] CreateCurrentLobbyAccessProof(ulong clientId)
        {
            if (!InLobby || clientId == 0 || !LobbyRequiresPassword(CurrentLobby))
                return Array.Empty<byte>();
            string challenge = SteamMatchmaking.GetLobbyData(CurrentLobby, "auth_challenge");
            return PasswordHelper.CreateAccessProof(
                _pendingPasswordHash, challenge, CurrentLobby.m_SteamID, clientId);
        }

        public static bool ValidateCurrentLobbyAccess(ulong clientId, byte[] proof)
        {
            if (!IsCurrentLobbyMember(clientId)) return false;
            LobbySettings settings = Configuration.Instance.Host.Lobby;
            if (!HasConfiguredPassword(settings))
                return proof == null || proof.Length == 0;
            return PasswordHelper.VerifyAccessProof(
                settings.PasswordHash,
                SteamMatchmaking.GetLobbyData(CurrentLobby, "auth_challenge"),
                CurrentLobby.m_SteamID,
                clientId,
                proof);
        }

        public static void SetLobbyPassword(string password)
        {
            if (!IsLocalLobbyOwner()) return;
            string hash = string.IsNullOrEmpty(password) ? string.Empty : PasswordHelper.HashPassword(password);
            SteamMatchmaking.SetLobbyData(CurrentLobby, "password_hash", string.Empty);
            SteamMatchmaking.SetLobbyData(CurrentLobby, "auth_challenge", PasswordHelper.CreateChallenge());
            SteamMatchmaking.SetLobbyData(CurrentLobby, "has_password", string.IsNullOrEmpty(hash) ? "0" : "1");
            Configuration.Instance.Host.Lobby.PasswordHash = hash;
            Configuration.Instance.Host.Lobby.RequirePassword = !string.IsNullOrEmpty(hash);
            Configuration.Instance.Save();
        }

        public static void SetLobbyVisibility(bool isPrivate)
        {
            if (!IsLocalLobbyOwner()) return;
            SteamMatchmaking.SetLobbyType(CurrentLobby,
                isPrivate ? ELobbyType.k_ELobbyTypeFriendsOnly : ELobbyType.k_ELobbyTypePublic);
            SteamMatchmaking.SetLobbyData(CurrentLobby, "visibility", isPrivate ? "private" : "public");
            Configuration.Instance.Host.Lobby.IsPrivate = isPrivate;
            Configuration.Instance.Save();
        }

        public static string GetLocalRegion()
        {
            string region = Configuration.Instance.Host.Lobby.Region;
            return string.IsNullOrWhiteSpace(region) ? "AUTO" : region;
        }

        private static bool IsLocalLobbyOwner()
            => InLobby && SteamMatchmaking.GetLobbyOwner(CurrentLobby) == SteamUser.GetSteamID();

        private static void PublishLobbyFact(
            SteamLobbyFactKind kind,
            SteamLobbyFactContext context,
            string reason)
        {
            if (context == null) return;
            ISteamLobbyFactSink sink;
            lock (FactGate) sink = _factSink;
            sink?.Publish(new SteamLobbyFact(
                kind, context, reason));
        }

        private static SteamLobbyFactContext LobbyFactContext(
            long generation,
            CSteamID lobbyId,
            ulong hostId)
            => generation > 0
                ? new SteamLobbyFactContext(generation, lobbyId, hostId)
                : null;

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
            CurrentLobby = CSteamID.Nil;
            MaxLobbySize = 0;
            _pendingPasswordHash = string.Empty;
            _activeLobbyGeneration = 0;
            _activeLobbyHostId = 0;
            _activeVirtualPort = 0;
            LobbyMembers.Clear();
        }
    }
}
