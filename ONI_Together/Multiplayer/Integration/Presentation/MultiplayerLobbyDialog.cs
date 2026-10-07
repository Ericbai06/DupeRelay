using System;
using System.Collections.Generic;
using System.Globalization;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport.Steamworks;
using PeterHan.PLib.UI;
using Steamworks;
using UnityEngine;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>
    /// The multiplayer entry point, built from PLib controls rather than a
    /// prefab. Idle sessions show one of two pages -- host or join -- behind a
    /// tab bar; an active or connecting session shows its players, its invite
    /// channels, and the one action that ends it.
    /// </summary>
    /// <remarks>
    /// Every way in is independent of the others: hosting opens on LAN or
    /// through Steam; joining takes a browsed lobby, a lobby code, a direct
    /// address, or an accepted Steam invite, and none of them share an input
    /// with another. The old page multiplexed the address box between LAN
    /// addresses and Steam lobby ids, which is how the two paths kept
    /// breaking each other.
    /// </remarks>
    internal sealed partial class MultiplayerLobbyDialog
    {
        private const string DialogName = "ONI_TogetherLobby";
        private const string CloseKey = "close";
        private const string DefaultBindAddress = "0.0.0.0";
        private const int DefaultPort = 7778;

        private enum LobbyTab
        {
            Host,
            Join,
        }

        /// <summary>
        /// How a host opens the colony. One choice rather than a visibility
        /// setting crossed with a transport button: of that grid's four cells
        /// one was nonsense -- a friends-only LAN session, which has neither
        /// Steam's gate nor a password -- and picking it silently opened an
        /// ungated session.
        /// </summary>
        private enum HostMode
        {
            /// <summary>Steam, friends-only. Steam is the gate; no password.</summary>
            InviteOnly,

            /// <summary>Steam, listed publicly. A password is the gate.</summary>
            Public,

            /// <summary>LAN or a direct address. A password is the gate.</summary>
            Lan,
        }

        /// <summary>
        /// An accepted Steam invite that has not become a session yet. Static
        /// because the invite outlives any one dialog copy: it can arrive with
        /// no dialog open, and the page rebuilds itself around it.
        /// </summary>
        private sealed class PendingSteamInvite
        {
            internal readonly ulong LobbyId;
            internal readonly bool RequiresPassword;
            internal readonly string LobbyName;
            internal readonly string HostName;

            internal PendingSteamInvite(
                ulong lobbyId,
                bool requiresPassword,
                string lobbyName,
                string hostName)
            {
                LobbyId = lobbyId;
                RequiresPassword = requiresPassword;
                LobbyName = lobbyName ?? string.Empty;
                HostName = hostName ?? string.Empty;
            }

            internal string Describe()
                => !string.IsNullOrWhiteSpace(LobbyName)
                    ? LobbyName
                    : (string.IsNullOrWhiteSpace(HostName)
                        ? MultiplayerText.Format("a Steam lobby", "一个 Steam 房间")
                        : MultiplayerText.Format("{0}'s lobby", "{0} 的房间", HostName));

            /// <summary>
            /// Names the inviting player and the destination colony so the
            /// password prompt can be matched to the invitation in Steam.
            /// </summary>
            internal string DescribeInvitation()
                => string.IsNullOrWhiteSpace(HostName)
                    ? MultiplayerText.Format("You have been invited to {0}.", "你受邀加入 {0}。", Describe())
                    : MultiplayerText.Format("{0} invited you to join {1}.", "{0} 邀请你加入 {1}。", HostName, Describe());
        }

        private static MultiplayerLobbyDialog _open;
        // Which idle page is showing. Static so a rebuild -- session change,
        // invite arrival, tab switch -- reopens where the player was.
        private static LobbyTab _activeTab = LobbyTab.Host;
        private static PendingSteamInvite _pendingInvite;
        // Set while an invited join that answered a password prompt is in
        // flight, so the host's refusal can be turned back into the prompt
        // rather than a status line the player cannot act on.
        private static bool _awaitingInvitedJoin;

        private string _bindAddress = DefaultBindAddress;
        private string _bindPort = DefaultPort.ToString(CultureInfo.InvariantCulture);
        private string _joinAddress = string.Empty;
        private string _joinPort = DefaultPort.ToString(CultureInfo.InvariantCulture);
        private string _joinLobbyCode = string.Empty;
        // A session input, never saved: the field starts empty every time the
        // page opens, which is the same open lobby the empty password names.
        private string _hostPassword = string.Empty;
        private string _joinPassword = string.Empty;
        // Invite-only by default, which is what makes an invite frictionless:
        // Steam gates the lobby, so there is no password for the invited
        // player to be asked for. The other two modes are the deliberate
        // choice to be reachable by someone the host did not invite, and that
        // is the case a password is for.
        private HostMode _hostMode = HostMode.InviteOnly;
        private readonly GameObject[] _hostModeButtons = new GameObject[3];
        private GameObject _hostPasswordRow;
        private GameObject _hostModeHintLabel;
        private string _selectedArtifactId;
        private string _status = "Not connected.";
        private string _hint = "Choose how you want to play together.";

        private GameObject _statusLabel;
        private GameObject _hintLabel;
        private GameObject _statusDot;
        private GameObject _inviteFriendsButton;
        private GameObject _advancedSettingsPanel;
        private bool _advancedSettingsExpanded;
        private GameObject _dialogRoot;
        private RuntimeSessionStatus _currentStatus;
        private string _viewSignature;
        private readonly Dictionary<string, GameObject> _rows =
            new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, GameObject> _stars =
            new Dictionary<string, GameObject>(StringComparer.Ordinal);
        /// <summary>
        /// Artifact id to the qualifier its row carries. Computed once per
        /// listing because the answer depends on the other saves, not on the
        /// save being drawn.
        /// </summary>
        private readonly Dictionary<string, string> _saveQualifiers =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private readonly List<SaveArtifactSummary> _artifacts =
            new List<SaveArtifactSummary>();

        private const int BrowserSlotCount = 6;
        private readonly List<LobbyListEntry> _browserEntries =
            new List<LobbyListEntry>();
        private readonly GameObject[] _browserSlots =
            new GameObject[BrowserSlotCount];
        private readonly GameObject[] _browserSlotNames =
            new GameObject[BrowserSlotCount];
        private readonly GameObject[] _browserSlotInfos =
            new GameObject[BrowserSlotCount];
        private GameObject _browserStatusLabel;

        private GameObject _hostTabButton;
        private GameObject _joinTabButton;
        private GameObject _hostSectionPanel;
        private GameObject _joinSectionPanel;

        internal static void OpenFromMainMenu() => Open();

        /// <summary>
        /// Registers the Steam callbacks a friend's "Join Game" arrives on, for
        /// the life of the process.
        /// </summary>
        /// <remarks>
        /// These used to be installed only while this dialog was open, and the
        /// ready handler was torn down with it. A player sitting on the main
        /// menu -- which is exactly where an invite is accepted from -- had the
        /// join silently dropped: Steam entered the lobby and nothing else
        /// happened.
        /// </remarks>
        internal static void InstallSteamJoinListener()
        {
            SteamLobby.Initialize();
            SteamLobby.SetLobbyReadyHandler(HandleSteamLobbyReadyFromAnywhere);
            SteamLobby.SetInviteReceivedHandler(HandleSteamInviteFromAnywhere);
        }

        private static void HandleSteamLobbyReadyFromAnywhere(ulong hostPlatformId)
        {
            // Show the page the join is about to report into, then hand it the
            // callback. Open() is idempotent for a live dialog.
            Open();
            _open?.HandleSteamLobbyReady(hostPlatformId);
        }

        /// <summary>
        /// Where every accepted Steam invite lands: overlay "Join Game" while
        /// the game runs, and the "+connect_lobby" launch when it did not.
        /// The invite becomes a visible pending state on the join page; an
        /// open lobby is then entered without further questions, a protected
        /// one waits for its password.
        /// </summary>
        private static void HandleSteamInviteFromAnywhere(
            ulong lobbyId,
            bool requiresPassword,
            string lobbyName,
            string hostName)
        {
            _pendingInvite = new PendingSteamInvite(
                lobbyId, requiresPassword, lobbyName, hostName);
            _activeTab = LobbyTab.Join;
            ProductionLog.Log(
                "[lobby] Steam invite received: lobby=" + lobbyId
                + " password=" + requiresPassword + ".");
            if (requiresPassword)
            {
                // One question on a page of its own. Opening the full join
                // page instead would ask the player to find the password box
                // among three join channels that do not apply to them.
                PromptForInvitePassword(string.Empty);
                return;
            }
            // A prompt still standing for an earlier invite is now answering
            // the wrong question. Only the protected path replaces it on its
            // own, by showing the next one.
            SteamInvitePromptDialog.Close();
            Reopen();
            _open?.AcceptPendingInvite();
        }

        /// <summary>
        /// Puts the invite's password question in front of the player, with
        /// the previous refusal above it when this is a retry.
        /// </summary>
        private static void PromptForInvitePassword(string failure)
        {
            PendingSteamInvite invite = _pendingInvite;
            if (invite == null) return;
            SteamInvitePromptDialog.Show(
                invite.DescribeInvitation(),
                failure,
                password =>
                {
                    Open();
                    _open?.AcceptInviteWithPassword(password);
                },
                DiscardPendingInvite);
        }

        /// <summary>
        /// Declining the prompt. The lobby is left as well as forgotten: Steam
        /// put this process in it the moment the invite was accepted, and a
        /// lobby nobody is going to join still counts the player as present
        /// against the host's member limit.
        /// </summary>
        private static void DiscardPendingInvite()
        {
            _pendingInvite = null;
            _awaitingInvitedJoin = false;
            if (SteamLobby.InLobby) SteamLobby.LeaveLobby();
            ProductionLog.Log("[lobby] Steam invite declined at the password prompt.");
        }

        /// <summary>
        /// Answers the prompt: the typed password becomes the one this join
        /// offers, then the invite is accepted exactly as an open one is.
        /// </summary>
        internal void AcceptInviteWithPassword(string password)
        {
            _joinPassword = password ?? string.Empty;
            _awaitingInvitedJoin = true;
            AcceptPendingInvite();
        }

#if DEBUG
        /// <summary>
        /// Drives the invite path without a second Steam account, so the
        /// prompt and its stacking over the lobby page can be looked at.
        /// </summary>
        /// <remarks>
        /// It enters at the same place a real invite does, so what appears is
        /// what an invited player sees. With
        /// <paramref name="requiresPassword"/> set nothing touches Steam: the
        /// prompt is shown and the lobby is only entered if its JOIN is
        /// pressed, which for a fabricated lobby id then fails the way any
        /// dead lobby does.
        /// </remarks>
        internal static void DebugSimulateInvite(
            ulong lobbyId,
            bool requiresPassword,
            string lobbyName,
            string hostName)
            => HandleSteamInviteFromAnywhere(
                lobbyId, requiresPassword, lobbyName, hostName);
#endif

        internal static void OpenFromPauseScreen()
        {
            PauseScreen.Instance?.Show(false);
            Open();
        }

        private static void Open()
        {
            // One at a time: two live copies would race on the same session
            // activation, and the second would silently win.
            //
            // A dialog whose realized root is gone is not a live copy. Hosting
            // loads a world, and the scene load destroys the dialog without
            // ever running PDialog's close callback; treating that corpse as
            // live left both entry points silently dead -- no invite, no
            // status, no way to stop hosting -- for the rest of the process.
            if (_open != null && _open.IsRealized) return;
            _open?.Retire();
            _open = new MultiplayerLobbyDialog();
            _open.Show();
        }

        /// <summary>
        /// Rebuilds the page around state that changed underneath it -- an
        /// invite arriving, an invite dismissed. Opens it if it was closed.
        /// </summary>
        private static void Reopen()
        {
            MultiplayerLobbyDialog current = _open;
            if (current != null && current.IsRealized)
            {
                KScreen screen = current._dialogRoot.GetComponent<KScreen>();
                current._dialogRoot = null;
                screen?.Deactivate();
            }
            Open();
        }

        private bool IsRealized => _dialogRoot != null;

        private void Show()
        {
            SteamLobby.Initialize();
            LoadArtifacts();
            bool sessionBound = ReadStatus();
            _viewSignature = BuildViewSignature(_currentStatus);
            var dialog = new PDialog(DialogName)
            {
                Title = "ONI ONLINE",
                Size = new Vector2(620.0f, 0.0f),
                MaxSize = new Vector2(620.0f, 920.0f),
                SortKey = 200.0f,
                DialogClosed = _ => HandleClosed(),
            };
            dialog.AddOnRealize(AttachRefreshDriver);
            dialog.AddButton(CloseKey, MultiplayerText.Get("CLOSE"), null, PUITuning.Colors.ButtonBlueStyle);
            dialog.Body.Direction = PanelDirection.Vertical;
            dialog.Body.Alignment = TextAnchor.UpperLeft;
            dialog.Body.Spacing = 10;
            dialog.Body.Margin = new RectOffset(20, 20, 14, 14);
            dialog.Body.AddChild(BuildStatusPanel());
            if (sessionBound)
            {
                dialog.Body.AddChild(BuildSessionSummary());
            }
            else
            {
                dialog.Body
                    .AddChild(BuildTabBar())
                    .AddChild(BuildHostSection())
                    .AddChild(BuildJoinSection());
            }
            dialog.Show();
            if (!sessionBound && _activeTab == LobbyTab.Join)
                RefreshLobbyBrowser();
        }

        private void SwitchTab(LobbyTab tab)
        {
            if (_activeTab == tab) return;
            _activeTab = tab;
            ApplyActiveTab();
            if (tab == LobbyTab.Join && _browserEntries.Count == 0)
                RefreshLobbyBrowser();
        }

        private void ApplyActiveTab()
        {
            bool host = _activeTab == LobbyTab.Host;
            if (_hostSectionPanel != null) _hostSectionPanel.SetActive(host);
            if (_joinSectionPanel != null) _joinSectionPanel.SetActive(!host);
            StyleTabButton(_hostTabButton, host);
            StyleTabButton(_joinTabButton, !host);
            if (_dialogRoot != null)
                PUIUtils.ForceLayoutRebuild(_dialogRoot);
        }

        /// <summary>
        /// Picks which gate the colony gets. Steam's own gate and a password
        /// are alternatives, so choosing the former takes the password row off
        /// the page rather than leaving a box whose value would be ignored.
        /// </summary>
        private void SetHostMode(HostMode mode)
        {
            _hostMode = mode;
            for (int index = 0; index < _hostModeButtons.Length; index++)
                StyleTabButton(_hostModeButtons[index], index == (int)mode);
            if (_hostPasswordRow != null)
                _hostPasswordRow.SetActive(mode != HostMode.InviteOnly);
            SetLabel(_hostModeHintLabel, MultiplayerText.Get(DescribeHostMode(mode)));
            if (_dialogRoot != null)
                PUIUtils.ForceLayoutRebuild(_dialogRoot);
        }

        private static string DescribeHostMode(HostMode mode)
        {
            switch (mode)
            {
                case HostMode.InviteOnly:
                    return "Only friends you invite through Steam can get in, "
                        + "so they are never asked for a password.";
                case HostMode.Public:
                    return "Your lobby is listed for anyone to find. "
                        + "A password keeps strangers out.";
                default:
                    return "Friends connect to your address directly. "
                        + "A password keeps strangers out.";
            }
        }

        private static void StyleTabButton(GameObject button, bool selected)
        {
            if (button == null) return;
            var image = button.GetComponent<KImage>();
            if (image == null) return;
            image.colorStyleSetting = selected
                ? PUITuning.Colors.ButtonPinkStyle
                : LobbyTheme.Quiet;
            image.ApplyColorStyleSetting();
        }

        private void SelectArtifact(string artifactId)
        {
            // Blocked rows carry no click, so this is the second line of the
            // same defence rather than the first.
            if (!TryFindArtifact(artifactId, out SaveArtifactSummary picked)
                || !picked.IsHostable)
            {
                SetStatus("That colony cannot be opened right now.",
                    picked == null
                        ? "The save is no longer on disk."
                        : picked.DisplayName + " " + MultiplayerText.Get(picked.HostBlockReason) + ".");
                return;
            }
            _selectedArtifactId = artifactId;
            // The star moves; it does not accumulate. Every row is restamped,
            // including the one being selected, so repeated clicks are inert.
            foreach (KeyValuePair<string, GameObject> star in _stars)
            {
                bool chosen = string.Equals(
                    star.Key, artifactId, StringComparison.Ordinal);
                SetLabel(star.Value, chosen ? "★" : "☆");
            }
            foreach (KeyValuePair<string, GameObject> row in _rows)
            {
                var image = row.Value == null
                    ? null
                    : row.Value.GetComponent<UnityEngine.UI.Image>();
                if (image == null) continue;
                image.color = string.Equals(
                    row.Key, artifactId, StringComparison.Ordinal)
                    ? LobbyTheme.RowFillSelected
                    : LobbyTheme.RowFill;
            }
            SetStatus("Ready to host.", DescribeArtifact(artifactId));
        }

        /// <summary>
        /// The colony's name, not its artifact id. The id is a directory pair
        /// and reads as the same words twice over.
        /// </summary>
        private string DescribeArtifact(string artifactId)
            => TryFindArtifact(artifactId, out SaveArtifactSummary artifact)
                ? MultiplayerText.Format("{0} — cycle {1}", "{0} — 第 {1} 周期", artifact.DisplayName, artifact.Cycle)
                : artifactId;

        private bool TryFindArtifact(
            string artifactId,
            out SaveArtifactSummary artifact)
        {
            foreach (SaveArtifactSummary candidate in _artifacts)
            {
                if (string.Equals(
                        candidate.ArtifactId, artifactId, StringComparison.Ordinal))
                {
                    artifact = candidate;
                    return true;
                }
            }
            artifact = null;
            return false;
        }

        private void StartHosting()
        {
            bool steam = _hostMode != HostMode.Lan;
            if (string.IsNullOrWhiteSpace(_selectedArtifactId))
            {
                SetStatus("Nothing to host yet.", "Pick a colony from the list first.");
                return;
            }
            // The catalog is re-read while the page is open, so a colony that
            // was selectable a moment ago can stop being one. Nothing past
            // this point can undo loading a world the game cannot build.
            if (!TryFindArtifact(_selectedArtifactId, out SaveArtifactSummary chosen)
                || !chosen.IsHostable)
            {
                _selectedArtifactId = null;
                SetStatus("That colony cannot be opened right now.",
                    chosen == null
                        ? "The save is no longer on disk."
                        : chosen.DisplayName + " " + MultiplayerText.Get(chosen.HostBlockReason) + ".");
                return;
            }
            if (!TryReadPort(_bindPort, out ushort port))
            {
                SetStatus("That port will not work.", "Use a number from 1 to 65535.");
                return;
            }
            // An invite-only lobby carries no password at all. Steam already
            // decided who may enter it, so anything typed in the box while it
            // was hidden is not a gate the host asked for -- and carrying it
            // would make an invited friend prove what the invitation already
            // said.
            bool privateLobby = _hostMode == HostMode.InviteOnly;
            LobbySessionPassword lobbyPassword = LobbySessionPassword.Open;
            if (!privateLobby
                && !TryReadLobbyPassword(_hostPassword, out lobbyPassword))
                return;
            var request = new HostActivationRequest(
                _bindAddress,
                port,
                steam ? SessionTransportKind.Steam : SessionTransportKind.Lan,
                lobbyPassword,
                privateLobby);
            if (steam)
            {
                StartSteamLobby(request);
                return;
            }
            StartHostActivation(request);
        }

        private void StartSteamLobby(HostActivationRequest request)
        {
            MultiplayerRuntimeBootstrap.NoteSessionAttemptStarting();
            SteamLobby.Initialize();
            SetStatus("Creating Steam lobby…", "Waiting for Steam.");
            SteamLobby.CreateLobby(
                virtualPort: request.Port,
                requiresPassword: request.LobbyPassword.IsRequired,
                isPrivate: request.IsPrivateLobby,
                onSuccess: () => CompleteSteamLobbyHost(request),
                onError: HandleSteamLobbyFailure);
        }

        private void CompleteSteamLobbyHost(HostActivationRequest request)
        {
            SetInviteAvailable(true);
            // The code a joiner has to type. Log it as well as showing it: a
            // host reporting a problem can then hand over the one number that
            // identifies the session.
            ProductionLog.Log(
                "[lobby] Steam lobby created: code="
                + SteamLobby.CurrentLobby.m_SteamID + ".");
            StartHostActivation(request);
        }

        private void StartHostActivation(HostActivationRequest request)
        {
            if (!MultiplayerRuntimeBootstrap.TryLoadHostSave(
                    _selectedArtifactId, request, out SessionActivationOutcome outcome))
            {
                SetStatus("The multiplayer runtime is not ready.", string.Empty);
                LeaveSteamLobbyAfterHostFailure(request);
                return;
            }
            ProductionLog.Log(
                "[lobby] host artifact=" + _selectedArtifactId
                + " steam=" + (request.Transport == SessionTransportKind.Steam)
                + " code=" + outcome.Code
                + " detail=" + outcome.Detail);
            SetStatus(Describe(outcome.Code), outcome.Detail);
            if (outcome.Code == SessionActivationOutcomeCode.Rejected)
                LeaveSteamLobbyAfterHostFailure(request);
            RefreshSessionView();
        }

        private void JoinLan()
        {
            if (!TryReadPort(_joinPort, out ushort port))
            {
                SetStatus("That port will not work.", "Use a number from 1 to 65535.");
                return;
            }
            if (string.IsNullOrWhiteSpace(_joinAddress))
            {
                SetStatus("No address.", "Enter the host's address or hostname.");
                return;
            }
            if (!TryReadLobbyPassword(
                    _joinPassword, out LobbySessionPassword lobbyPassword))
                return;
            var request = new ClientActivationRequest(
                _joinAddress, port, lobbyPassword);
            Activate(activation => activation.TryBeginClient(request));
        }

        private void JoinSteam()
        {
            if (!ulong.TryParse(_joinLobbyCode.Trim(), out ulong lobbyId)
                || lobbyId == 0)
            {
                SetStatus(
                    "That is not a lobby code.",
                    "A lobby code is the number the host's screen shows.");
                return;
            }
            // Before the lobby join, not after: TryBeginClient runs from
            // Steam's callback, and until then the port still reports the
            // previous attempt's refusal with the state back at Idle -- which
            // is what SettlePendingInvite reads as "this attempt was refused".
            MultiplayerRuntimeBootstrap.NoteSessionAttemptStarting();
            SteamLobby.Initialize();
            SetStatus("Joining Steam lobby…", "Waiting for Steam lobby metadata.");
            if (!SteamLobby.TryJoinLobby(
                    new CSteamID(lobbyId), null, HandleSteamLobbyFailure))
            {
                SetStatus("Steam lobby join did not start.", string.Empty);
            }
        }

        /// <summary>
        /// Enters the pending invite's lobby. The password the invite needs, if
        /// any, has already been typed into the join page's password box; the
        /// host checks it when the hello arrives, exactly as for every other
        /// way in.
        /// </summary>
        private void AcceptPendingInvite()
        {
            PendingSteamInvite invite = _pendingInvite;
            if (invite == null) return;
            // Entering another lobby would first leave the current one, which
            // for a live host tears down the session everyone else is in. The
            // invite stays pending; it is offered again once the player is out.
            if (_currentStatus != null && _currentStatus.IsRoleBound)
            {
                SetStatus(
                    "You are already in a session.",
                    "Leave it first, then accept the invite from the join page.");
                return;
            }
            MultiplayerRuntimeBootstrap.NoteSessionAttemptStarting();
            SteamLobby.Initialize();
            SetStatus(
                MultiplayerText.Format("Joining {0}…", "正在加入 {0}…", invite.Describe()),
                "Waiting for Steam lobby metadata.");
            if (!SteamLobby.TryJoinLobby(
                    new CSteamID(invite.LobbyId), null, HandleSteamLobbyFailure))
            {
                SetStatus("Steam lobby join did not start.", string.Empty);
            }
        }

        private void DismissPendingInvite()
        {
            _pendingInvite = null;
            Reopen();
        }

        private void HandleSteamLobbyReady(ulong hostPlatformId)
        {
            if (!MultiplayerRuntimeBootstrap.TryReadSessionActivation(
                    out ISessionActivationPort activation))
            {
                HandleSteamLobbyFailure("The multiplayer runtime is not ready.");
                return;
            }
            ProductionLog.Log(
                "[lobby] Steam lobby ready: code="
                + SteamLobby.CurrentLobby.m_SteamID + " host=" + hostPlatformId
                + ".");
            if (!TryReadLobbyPassword(
                    _joinPassword, out LobbySessionPassword lobbyPassword))
                return;
            SessionActivationOutcome outcome = activation.TryBeginClient(
                new ClientActivationRequest(hostPlatformId, lobbyPassword));
            ProductionLog.Log(
                "[lobby] Steam join activation code=" + outcome.Code
                + " detail=" + outcome.Detail);
            SetStatus(Describe(outcome.Code), outcome.Detail);
            if (outcome.Code == SessionActivationOutcomeCode.Rejected)
            {
                SteamLobby.LeaveLobby();
                // Refused before the join even began. The host's password
                // check has not run yet, so this is not a wrong password and
                // re-prompting for one would be a lie.
                _awaitingInvitedJoin = false;
                _pendingInvite = null;
            }
            // A join that began is not a join that was admitted: the host
            // validates the password when the hello arrives, which is a round
            // trip away. The invite stays pending until a role is actually
            // bound, so a refusal still has something to re-prompt with.
            RefreshSessionView();
        }

        private void RefreshLobbyBrowser()
        {
            if (!SteamManager.Initialized)
            {
                SetBrowserStatus("Steam is not ready.");
                return;
            }
            SteamLobby.Initialize();
            SetBrowserStatus("Searching…");
            SteamLobby.RequestLobbyList(HandleLobbyList);
        }

        private void HandleLobbyList(List<LobbyListEntry> lobbies)
        {
            // The dialog this refresh was started from can be gone by the time
            // Steam answers; a dead copy repaints nothing.
            if (_dialogRoot == null) return;
            _browserEntries.Clear();
            if (lobbies != null) _browserEntries.AddRange(lobbies);
            for (int index = 0; index < BrowserSlotCount; index++)
            {
                bool used = index < _browserEntries.Count;
                if (_browserSlots[index] != null)
                    _browserSlots[index].SetActive(used);
                if (!used) continue;
                LobbyListEntry entry = _browserEntries[index];
                SetLabel(_browserSlotNames[index], DescribeLobbyEntry(entry));
                SetLabel(_browserSlotInfos[index], DescribeLobbyDetail(entry));
            }
            SetBrowserStatus(_browserEntries.Count == 0
                ? "No open lobbies found."
                : MultiplayerText.Format(_browserEntries.Count == 1
                    ? "{0} lobby found." : "{0} lobbies found.",
                    "找到 {0} 个房间。", _browserEntries.Count));
            if (_dialogRoot != null)
                PUIUtils.ForceLayoutRebuild(_dialogRoot);
        }

        private static string DescribeLobbyEntry(LobbyListEntry entry)
        {
            string name = string.IsNullOrWhiteSpace(entry.ColonyName)
                          || entry.ColonyName == "---"
                ? entry.LobbyName
                : entry.ColonyName;
            string friend = entry.IsFriend ? " ★" : string.Empty;
            return name + friend;
        }

        private static string DescribeLobbyDetail(LobbyListEntry entry)
            => MultiplayerText.Format("{0} · cycle {1} · {2}/{3}",
                "{0} · 第 {1} 周期 · {2}/{3} 人",
                entry.HostName, entry.Cycle, entry.PlayerCount, entry.MaxPlayers)
                + (entry.HasPassword ? MultiplayerText.Format(" · password", " · 需要密码") : string.Empty);

        private void JoinBrowserSlot(int index)
        {
            if (index < 0 || index >= _browserEntries.Count)
            {
                SetStatus("That lobby is gone.", "Refresh the list and try again.");
                return;
            }
            LobbyListEntry entry = _browserEntries[index];
            if (entry.HasPassword && string.IsNullOrEmpty(_joinPassword))
            {
                SetStatus(
                    "That lobby needs a password.",
                    "Type it in the password box, then pick the lobby again.");
                return;
            }
            MultiplayerRuntimeBootstrap.NoteSessionAttemptStarting();
            SteamLobby.Initialize();
            SetStatus(
                MultiplayerText.Format("Joining {0}…", "正在加入 {0}…", DescribeLobbyEntry(entry)),
                "Waiting for Steam lobby metadata.");
            if (!SteamLobby.TryJoinLobby(
                    new CSteamID(entry.LobbyId), null, HandleSteamLobbyFailure))
            {
                SetStatus("Steam lobby join did not start.", string.Empty);
            }
        }

        private void SetBrowserStatus(string text)
            => SetLabel(_browserStatusLabel, MultiplayerText.Get(text));

        private void OpenSteamFriends()
        {
            if (!SteamManager.Initialized)
            {
                SetStatus("Steam is not ready.", "Start the game through Steam.");
                return;
            }
            SteamFriends.ActivateGameOverlay("friends");
        }

        private void InviteFriends()
        {
            if (!SteamLobby.InLobby)
            {
                SetStatus("No Steam lobby yet.", "Host through Steam first.");
                return;
            }
            SteamFriends.ActivateGameOverlayInviteDialog(SteamLobby.CurrentLobby);
        }

        private void CopyLobbyCode()
        {
            if (!SteamLobby.InLobby)
            {
                SetStatus("No Steam lobby yet.", "Host through Steam first.");
                return;
            }
            string code = SteamLobby.CurrentLobby.m_SteamID.ToString(
                CultureInfo.InvariantCulture);
            GUIUtility.systemCopyBuffer = code;
            SetStatus("Lobby code copied.", code);
        }

        private void HandleSteamLobbyFailure(string detail)
        {
            SetInviteAvailable(false);
            SetStatus("Steam lobby failed.", detail);
        }

        private void LeaveSteamLobbyAfterHostFailure(
            HostActivationRequest request)
        {
            if (request.Transport != SessionTransportKind.Steam) return;
            SteamLobby.LeaveLobby();
            SetInviteAvailable(false);
        }

        private void LeaveSession()
        {
            if (SteamLobby.InLobby)
                SteamLobby.LeaveLobby();
            Activate(activation => activation.TryTerminate());
        }

        private void HandleClosed() => Retire();

        /// <summary>
        /// Hands back everything this copy owns statically. Reached both from
        /// PDialog's close callback and from the realized root's OnDestroy, so
        /// a scene load cannot strand the singleton on a destroyed dialog.
        /// </summary>
        internal void Retire()
        {
            _dialogRoot = null;
            // A rebuild retires the old copy after the new one is installed;
            // only the copy that still owns the slot may clear it.
            if (!ReferenceEquals(_open, this)) return;
            // The Steam ready handler is process-wide and installed once at the
            // main menu, not owned by this dialog. Clearing it here is what made
            // an accepted invite depend on the page happening to be open.
            _open = null;
        }

        private void SetInviteAvailable(bool available)
        {
            if (_inviteFriendsButton != null)
                PButton.SetButtonEnabled(_inviteFriendsButton, available);
        }

        private void Activate(
            Func<ISessionActivationPort, SessionActivationOutcome> action)
        {
            if (!MultiplayerRuntimeBootstrap.TryReadSessionActivation(
                    out ISessionActivationPort activation))
            {
                SetStatus("The multiplayer runtime is not ready.", string.Empty);
                return;
            }
            try
            {
                SessionActivationOutcome outcome = action(activation);
                ProductionLog.Log(
                    "[lobby] activation code=" + outcome.Code
                    + " detail=" + outcome.Detail);
                SetStatus(Describe(outcome.Code), outcome.Detail);
                RefreshSessionView();
            }
            catch (Exception error)
            {
                // This dialog is the last place a session fault is visible to
                // the player, so it reports rather than rethrowing into
                // Unity's event pump where it would become a silent log line.
                string message = error.GetBaseException().Message;
                ProductionLog.LogWarning("[lobby] activation threw: " + message);
                SetStatus("That did not work.", message);
            }
        }

        private static string Describe(SessionActivationOutcomeCode code)
        {
            switch (code)
            {
                case SessionActivationOutcomeCode.Rejected: return "Not accepted.";
                case SessionActivationOutcomeCode.Terminated: return "Session ended.";
                default: return "Working on it…";
            }
        }

        private void LoadArtifacts()
        {
            _artifacts.Clear();
            _rows.Clear();
            _stars.Clear();
            _saveQualifiers.Clear();
            if (!MultiplayerRuntimeBootstrap.TryReadSaveArtifactCatalog(
                    out ISaveArtifactCatalogPort catalog))
                return;
            foreach (SaveArtifactSummary artifact in catalog.ListHostableArtifacts())
                _artifacts.Add(artifact);
            foreach (KeyValuePair<string, string> qualifier
                in SaveRowLabels.Qualifiers(_artifacts))
                _saveQualifiers[qualifier.Key] = qualifier.Value;
        }

        /// <summary>Reads the runtime state; true while a role is bound.</summary>
        private bool ReadStatus()
        {
            if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
                    out RuntimeSessionStatus status))
            {
                _currentStatus = null;
                _status = "The multiplayer runtime is not ready.";
                _hint = string.Empty;
                return false;
            }
            _currentStatus = status;
            if (status.IsRoleBound)
            {
                if (status.IsLive)
                {
                    _status = MultiplayerText.Format("Connected as {0}.", "已连接（{0}）。", MultiplayerText.Get(status.Role.ToString()));
                    _hint = "The colony is running in multiplayer.";
                }
                else
                {
                    _status = MultiplayerText.Format("Connecting as {0}…", "正在连接（{0}）…", MultiplayerText.Get(status.Role.ToString()));
                    _hint = "Waiting for the session to come up.";
                }
                return true;
            }
            _status = "Not connected.";
            _hint = "Choose how you want to play together.";
            return false;
        }

        private void SetStatus(string status, string hint)
        {
            _status = string.IsNullOrWhiteSpace(status) ? "Not connected." : status;
            _hint = hint ?? string.Empty;
            SetLabel(_statusLabel, MultiplayerText.Get(_status));
            SetLabel(_hintLabel, MultiplayerText.Get(_hint));
            SetDot(_currentStatus != null && _currentStatus.IsLive);
        }

        private void SetDot(bool online)
        {
            if (_statusDot == null) return;
            var text = _statusDot.GetComponentInChildren<LocText>(true);
            if (text != null)
                text.color = online ? LobbyTheme.OnlineDot : LobbyTheme.OfflineDot;
        }

        private static void SetLabel(GameObject realized, string value)
        {
            if (realized == null) return;
            var text = realized.GetComponentInChildren<LocText>(true);
            if (text == null) return;
            // LocText re-applies Strings.Get(key) the first time it becomes
            // active, which would overwrite a runtime value with the key.
            text.key = string.Empty;
            text.SetText(value ?? string.Empty);
            // The label keeps the width it was built with unless the layout is
            // told to run again, so a runtime string longer than the build-time
            // one is drawn centred on the old width -- which put the lobby
            // browser's "no open lobbies" line outside the dialog's left edge
            // and staggered the two status lines against each other.
            var rect = realized.transform as RectTransform;
            if (rect != null)
                UnityEngine.UI.LayoutRebuilder.MarkLayoutForRebuild(rect);
        }

        private static bool TryReadPort(string value, out ushort port)
            => ushort.TryParse(
                   value, NumberStyles.Integer, CultureInfo.InvariantCulture, out port)
               && port != 0;

        /// <summary>
        /// Reads a password box into the value the session will carry.
        /// </summary>
        /// <remarks>
        /// An empty box is the open lobby, not a missing answer: it is the same
        /// value, checked the same way, as any other password. The only thing
        /// that can fail here is a password too long to be one.
        /// </remarks>
        private bool TryReadLobbyPassword(
            string value, out LobbySessionPassword lobbyPassword)
        {
            string secret = value ?? string.Empty;
            if (secret.Length > LobbySessionPassword.MaximumLength)
            {
                lobbyPassword = LobbySessionPassword.Open;
                SetStatus(
                    "That password is too long.",
                    MultiplayerText.Format("Use at most {0} characters.", "最多可输入 {0} 个字符。",
                        LobbySessionPassword.MaximumLength));
                return false;
            }
            lobbyPassword = new LobbySessionPassword(secret);
            return true;
        }
    }
}
