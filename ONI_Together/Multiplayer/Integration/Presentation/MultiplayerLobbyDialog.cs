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
    /// prefab, and laid out as one page instead of swappable modes.
    /// </summary>
    /// <remarks>
    /// The controls are built in code and inherit ONI's fonts and button
    /// styling. Idle sessions show host and join together; an active or
    /// connecting session shows its players and connection state.
    /// </remarks>
    internal sealed partial class MultiplayerLobbyDialog
    {
        private const string DialogName = "ONI_TogetherLobby";
        private const string CloseKey = "close";
        private const string DefaultBindAddress = "0.0.0.0";
        private const string DefaultJoinAddress = "127.0.0.1";
        private const int DefaultPort = 7778;

        private static MultiplayerLobbyDialog _open;

        private string _bindAddress = DefaultBindAddress;
        private string _bindPort = DefaultPort.ToString(CultureInfo.InvariantCulture);
        private string _joinAddress = DefaultJoinAddress;
        private string _joinPort = DefaultPort.ToString(CultureInfo.InvariantCulture);
        // A session input, never saved: the field starts empty every time the
        // page opens, which is the same open lobby the empty password names.
        private string _hostPassword = string.Empty;
        private string _joinPassword = string.Empty;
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
        private readonly List<SaveArtifactSummary> _artifacts =
            new List<SaveArtifactSummary>();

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
        }

        private static void HandleSteamLobbyReadyFromAnywhere(ulong hostPlatformId)
        {
            // Show the page the join is about to report into, then hand it the
            // callback. Open() is idempotent for a live dialog.
            Open();
            _open?.HandleSteamLobbyReady(hostPlatformId);
        }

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
                Size = new Vector2(600.0f, 0.0f),
                MaxSize = new Vector2(600.0f, 900.0f),
                SortKey = 200.0f,
                DialogClosed = _ => HandleClosed(),
            };
            dialog.AddOnRealize(AttachRefreshDriver);
            dialog.AddButton(CloseKey, "CLOSE", null, PUITuning.Colors.ButtonBlueStyle);
            dialog.Body.Direction = PanelDirection.Vertical;
            dialog.Body.Alignment = TextAnchor.UpperLeft;
            dialog.Body.Spacing = 8;
            dialog.Body.Margin = new RectOffset(18, 18, 14, 14);
            dialog.Body.AddChild(BuildStatusPanel());
            if (sessionBound)
                dialog.Body.AddChild(BuildSessionSummary());
            else
                dialog.Body
                    .AddChild(BuildHostSection())
                    .AddChild(BuildJoinSection());
            dialog.Show();
        }

        private IUIComponent BuildHostSection()
            => BuildSection(
                "HOST A COLONY",
                "Pick a local colony, then open it on the LAN or through Steam.",
                LobbyTheme.Icon("icon_category_rocketry", "icon_rocket", "rocket"),
                new PPanel("HostBody")
                {
                    Direction = PanelDirection.Vertical,
                    Alignment = TextAnchor.UpperLeft,
                    Spacing = 6,
                    FlexSize = Vector2.right,
                }
                .AddChild(BuildSaveList())
                .AddChild(new PButton("AdvancedSettingsToggle")
                {
                    Text = "ADVANCED SETTINGS",
                    Color = LobbyTheme.Quiet,
                    OnClick = _ => ToggleAdvancedSettings(),
                    Margin = new RectOffset(14, 18, 5, 5),
                })
                .AddChild(BuildAdvancedSettings())
                .AddChild(BuildActions(
                    "HOST", () => StartHosting(steam: false),
                    "HOST VIA STEAM", () => StartHosting(steam: true),
                    LobbyTheme.Icon("icon_steam", "steam")))
                .AddChild(BuildInviteFriendsButton(
                    "InviteFriendsAfterHost", remember: true)));

        private IUIComponent BuildJoinSection()
            => BuildSection(
                "JOIN A COLONY",
                "Enter the host's address to join their colony.",
                LobbyTheme.Icon("icon_world", "icon_category_planets", "world"),
                new PPanel("JoinBody")
                {
                    Direction = PanelDirection.Vertical,
                    Alignment = TextAnchor.UpperLeft,
                    Spacing = 6,
                    FlexSize = Vector2.right,
                }
                .AddChild(new PPanel("JoinFields")
                {
                    Direction = PanelDirection.Horizontal,
                    Alignment = TextAnchor.MiddleLeft,
                    Spacing = 10,
                    FlexSize = Vector2.right,
                }
                .AddChild(BuildField(
                    "Address", _joinAddress, 240, PTextField.FieldType.Text,
                    text => _joinAddress = text, flex: true))
                .AddChild(BuildField(
                    "Port", _joinPort, 80, PTextField.FieldType.Integer,
                    text => _joinPort = text, flex: false))
                .AddChild(BuildField(
                    "Password", _joinPassword, 140, PTextField.FieldType.Text,
                    text => _joinPassword = text, flex: false)))
                .AddChild(BuildActions(
                    "JOIN", JoinLan,
                    "JOIN STEAM LOBBY", JoinSteam,
                    LobbyTheme.Icon("icon_steam", "steam")))
                .AddChild(new PButton("SteamFriends")
                {
                    Text = "STEAM FRIENDS",
                    Sprite = LobbyTheme.Icon("icon_steam", "steam"),
                    Color = LobbyTheme.Quiet,
                    OnClick = _ => OpenSteamFriends(),
                    Margin = new RectOffset(14, 18, 6, 6),
                }));

        private IUIComponent BuildSaveList()
        {
            var list = new PPanel("SaveList")
            {
                Direction = PanelDirection.Vertical,
                Alignment = TextAnchor.UpperLeft,
                Spacing = 0,
                FlexSize = Vector2.right,
            };
            if (_artifacts.Count == 0)
            {
                list.AddChild(new PLabel("NoSaves")
                {
                    Text = "No colonies were found to host.",
                    TextStyle = PUITuning.Fonts.TextLightStyle,
                    TextAlignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(10, 10, 8, 8),
                    FlexSize = Vector2.right,
                });
            }
            foreach (SaveArtifactSummary artifact in _artifacts)
                list.AddChild(BuildSaveRow(artifact));
            return new PScrollPane("SaveScroll")
            {
                Child = list,
                ScrollVertical = true,
                AlwaysShowVertical = _artifacts.Count > 5,
                BackColor = LobbyTheme.Inset,
                TrackSize = 10.0f,
                FlexSize = Vector2.right,
            }.AddOnRealize(realized =>
            {
                var layout = realized.GetComponent<UnityEngine.UI.LayoutElement>()
                    ?? realized.AddComponent<UnityEngine.UI.LayoutElement>();
                layout.minHeight = SaveListViewportHeight;
                layout.preferredHeight = SaveListViewportHeight;
                layout.flexibleHeight = 0.0f;
            });
        }

        /// <summary>
        /// What a live session replaces host and join with: who you are, what
        /// you are in, and the one action that gets you out.
        /// </summary>
        private IUIComponent BuildSessionSummary()
        {
            RuntimeSessionStatus status = _currentStatus;
            bool host = status != null
                && status.Role == MultiplayerRuntimeRole.Host;
            bool live = status != null && status.IsLive;
            var players = new PPanel("PlayerList")
            {
                Direction = PanelDirection.Vertical,
                Alignment = TextAnchor.UpperLeft,
                Spacing = 3,
                FlexSize = Vector2.right,
            };
            if (status != null)
            {
                foreach (RuntimeSessionPlayerStatus player in status.Players)
                    players.AddChild(BuildPlayerRow(player));
            }
            int playerCount = status?.Players.Count ?? 0;
            return BuildSection(
                live ? (host ? "HOSTING" : "CONNECTED") : "CONNECTING",
                live
                    ? "The colony is running in multiplayer."
                    : "Waiting for the multiplayer session to become ready.",
                LobbyTheme.Icon("icon_world", "icon_category_planets", "world"),
                new PPanel("SessionBody")
                {
                    Direction = PanelDirection.Vertical,
                    Alignment = TextAnchor.UpperLeft,
                    Spacing = 6,
                    FlexSize = Vector2.right,
                }
                .AddChild(new PLabel("PlayerCount")
                {
                    Text = playerCount + (playerCount == 1 ? " player" : " players"),
                    TextStyle = PUITuning.Fonts.TextLightStyle,
                    TextAlignment = TextAnchor.MiddleLeft,
                    Margin = new RectOffset(4, 4, 0, 2),
                    FlexSize = Vector2.right,
                })
                .AddChild(players)
                .AddChild(BuildLobbyCode(host))
                .AddChild(BuildSessionActions(host)));
        }

        /// <summary>
        /// The host's own lobby code. JOIN A COLONY asks a joiner for exactly
        /// this number, and until now nothing ever showed it: the host could
        /// invite through Steam or not at all.
        /// </summary>
        private IUIComponent BuildLobbyCode(bool host)
        {
            if (!host || !SteamLobby.InLobby)
                return new PPanel("NoLobbyCode") { FlexSize = Vector2.right };
            return new PPanel("LobbyCode")
            {
                Direction = PanelDirection.Horizontal,
                Alignment = TextAnchor.MiddleLeft,
                Spacing = 6,
                Margin = new RectOffset(4, 4, 2, 2),
                FlexSize = Vector2.right,
            }
            .AddChild(new PLabel("LobbyCodeLabel")
            {
                Text = "Lobby code",
                TextStyle = PUITuning.Fonts.TextLightStyle,
                TextAlignment = TextAnchor.MiddleLeft,
                FlexSize = Vector2.right,
            })
            .AddChild(new PLabel("LobbyCodeValue")
            {
                Text = SteamLobby.CurrentLobby.m_SteamID.ToString(
                    CultureInfo.InvariantCulture),
                TextStyle = PUITuning.Fonts.TextLightStyle,
                TextAlignment = TextAnchor.MiddleRight,
            });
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
                        : picked.DisplayName + " " + picked.HostBlockReason + ".");
                return;
            }
            _selectedArtifactId = artifactId;
            // The star moves; it does not accumulate. Every row is restamped,
            // including the one being selected, so repeated clicks are inert.
            foreach (KeyValuePair<string, GameObject> star in _stars)
            {
                bool chosen = string.Equals(
                    star.Key, artifactId, StringComparison.Ordinal);
                SetLabel(star.Value, chosen ? "\u2605" : "\u2606");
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
                ? artifact.DisplayName + " \u2014 cycle " + artifact.Cycle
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

        private void StartHosting(bool steam)
        {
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
                        : chosen.DisplayName + " " + chosen.HostBlockReason + ".");
                return;
            }
            if (!TryReadPort(_bindPort, out ushort port))
            {
                SetStatus("That port will not work.", "Use a number from 1 to 65535.");
                return;
            }
            if (!TryReadLobbyPassword(
                    _hostPassword, out LobbySessionPassword lobbyPassword))
                return;
            var request = new HostActivationRequest(
                _bindAddress,
                port,
                steam ? SessionTransportKind.Steam : SessionTransportKind.Lan,
                lobbyPassword);
            if (steam)
            {
                StartSteamLobby(request);
                return;
            }
            StartHostActivation(request);
        }

        private void StartSteamLobby(HostActivationRequest request)
        {
            SteamLobby.Initialize();
            SetStatus("Creating Steam lobby…", "Waiting for Steam.");
            SteamLobby.CreateLobby(
                virtualPort: request.Port,
                requiresPassword: request.LobbyPassword.IsRequired,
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
            if (!ulong.TryParse(_joinAddress, out ulong lobbyId) || lobbyId == 0)
            {
                SetStatus(
                    "That is not a Steam lobby id.",
                    "Put the numeric lobby id in the address field to join by id.");
                return;
            }
            SteamLobby.Initialize();
            SetStatus("Joining Steam lobby…", "Waiting for Steam lobby metadata.");
            if (!SteamLobby.TryJoinLobby(
                    new CSteamID(lobbyId), null, HandleSteamLobbyFailure))
            {
                SetStatus("Steam lobby join did not start.", string.Empty);
            }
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
                SteamLobby.LeaveLobby();
            RefreshSessionView();
        }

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
            if (!MultiplayerRuntimeBootstrap.TryReadSaveArtifactCatalog(
                    out ISaveArtifactCatalogPort catalog))
                return;
            foreach (SaveArtifactSummary artifact in catalog.ListHostableArtifacts())
                _artifacts.Add(artifact);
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
                    _status = "Connected as " + status.Role + ".";
                    _hint = "The colony is running in multiplayer.";
                }
                else
                {
                    _status = "Connecting as " + status.Role + "…";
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
            SetLabel(_statusLabel, _status);
            SetLabel(_hintLabel, _hint);
            SetDot(_status.StartsWith("Connected", StringComparison.Ordinal));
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
                    "Use at most " + LobbySessionPassword.MaximumLength
                        + " characters.");
                return false;
            }
            lobbyPassword = new LobbySessionPassword(secret);
            return true;
        }
    }
}
