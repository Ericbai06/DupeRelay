using System;
using System.Collections.Generic;
using System.Globalization;
using ONI_Together.Diagnostics;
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
    /// Two reasons this is not the screen it replaces.
    ///
    /// **It owns its own pixels.** The old screen drove `oni_mp_ui_assets`, an
    /// asset bundle redistributed byte for byte from another project. Building
    /// the controls in code removes that dependency outright and inherits
    /// ONI's own fonts and button styling, so the result belongs to the game
    /// rather than sitting on top of it.
    ///
    /// **It has no modes.** The old screen showed one of Host / Join / Steam
    /// by toggling groups of prefab nodes, so correctness depended on every
    /// show *and* every hide landing. When a hide silently missed -- a renamed
    /// node, and nothing logged it -- the player got two half-panels at once
    /// and a button that looked dead. Here the page is composed once from the
    /// session's current state: connected shows a session summary, idle shows
    /// host and join together. Nothing is hidden, so nothing can fail to hide.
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
        private string _selectedArtifactId;
        private string _status = "Not connected.";
        private string _hint = "Choose how you want to play together.";

        private GameObject _statusLabel;
        private GameObject _hintLabel;
        private GameObject _statusDot;
        private GameObject _inviteFriendsButton;
        private readonly Dictionary<string, GameObject> _rows =
            new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, GameObject> _stars =
            new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly List<SaveArtifactSummary> _artifacts =
            new List<SaveArtifactSummary>();

        internal static void OpenFromMainMenu() => Open();

        internal static void OpenFromPauseScreen()
        {
            PauseScreen.Instance?.Show(false);
            Open();
        }

        private static void Open()
        {
            // One at a time: two live copies would race on the same session
            // activation, and the second would silently win.
            if (_open != null) return;
            _open = new MultiplayerLobbyDialog();
            _open.Show();
        }

        private void Show()
        {
            SteamLobby.Initialize();
            SteamLobby.SetLobbyReadyHandler(HandleSteamLobbyReady);
            LoadArtifacts();
            bool live = ReadStatus();
            var dialog = new PDialog(DialogName)
            {
                Title = "ONI ONLINE",
                Size = new Vector2(600.0f, 0.0f),
                MaxSize = new Vector2(600.0f, 900.0f),
                SortKey = 200.0f,
                DialogClosed = _ => HandleClosed(),
            };
            dialog.AddButton(CloseKey, "CLOSE", null, PUITuning.Colors.ButtonBlueStyle);
            dialog.Body.Direction = PanelDirection.Vertical;
            dialog.Body.Alignment = TextAnchor.UpperLeft;
            dialog.Body.Spacing = 8;
            dialog.Body.Margin = new RectOffset(18, 18, 14, 14);
            dialog.Body.AddChild(BuildStatusPanel());
            if (live)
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
                // Bind address, not just a port. It was folded into an
                // "advanced settings" button that does not exist yet, which
                // silently pinned every host to 0.0.0.0 -- fine for a plain
                // LAN, useless for binding one interface, and impossible to
                // work around from the UI.
                .AddChild(new PPanel("HostFields")
                {
                    Direction = PanelDirection.Horizontal,
                    Alignment = TextAnchor.MiddleLeft,
                    Spacing = 10,
                    FlexSize = Vector2.right,
                }
                .AddChild(BuildField(
                    "Bind", _bindAddress, 240, PTextField.FieldType.Text,
                    text => _bindAddress = text, flex: true))
                .AddChild(BuildField(
                    "Port", _bindPort, 80, PTextField.FieldType.Integer,
                    text => _bindPort = text, flex: false)))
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
                    text => _joinPort = text, flex: false)))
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
            };
        }

        /// <summary>
        /// What a live session replaces host and join with: who you are, what
        /// you are in, and the one action that gets you out.
        /// </summary>
        private IUIComponent BuildSessionSummary()
        {
            MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
                out RuntimeSessionStatus status);
            bool host = status != null
                && status.Role == MultiplayerRuntimeRole.Host;
            return BuildSection(
                host ? "HOSTING" : "CONNECTED",
                host
                    ? "Other players can join at the address below."
                    : "You are playing on someone else's colony.",
                LobbyTheme.Icon("icon_world", "icon_category_planets", "world"),
                new PPanel("SessionBody")
                {
                    Direction = PanelDirection.Vertical,
                    Alignment = TextAnchor.UpperLeft,
                    Spacing = 6,
                    FlexSize = Vector2.right,
                }
                .AddChild(new PLabel("Endpoint")
                {
                    Text = host
                        ? "Address  " + _bindAddress + ":" + _bindPort
                        : "Host  " + _joinAddress + ":" + _joinPort,
                    TextStyle = PUITuning.Fonts.TextLightStyle,
                    TextAlignment = TextAnchor.MiddleLeft,
                    BackColor = LobbyTheme.Inset,
                    Margin = new RectOffset(12, 12, 8, 8),
                    FlexSize = Vector2.right,
                })
                .AddChild(BuildSessionActions(host)));
        }

        private void SelectArtifact(string artifactId)
        {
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
        {
            foreach (SaveArtifactSummary artifact in _artifacts)
            {
                if (string.Equals(
                        artifact.ArtifactId, artifactId, StringComparison.Ordinal))
                {
                    return artifact.DisplayName + " \u2014 cycle " + artifact.Cycle;
                }
            }
            return artifactId;
        }

        private void StartHosting(bool steam)
        {
            if (string.IsNullOrWhiteSpace(_selectedArtifactId))
            {
                SetStatus("Nothing to host yet.", "Pick a colony from the list first.");
                return;
            }
            if (!TryReadPort(_bindPort, out ushort port))
            {
                SetStatus("That port will not work.", "Use a number from 1 to 65535.");
                return;
            }
            var request = new HostActivationRequest(
                _bindAddress,
                port,
                steam ? SessionTransportKind.Steam : SessionTransportKind.Lan);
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
                onSuccess: () => CompleteSteamLobbyHost(request),
                onError: HandleSteamLobbyFailure);
        }

        private void CompleteSteamLobbyHost(HostActivationRequest request)
        {
            SetInviteAvailable(true);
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
            var request = new ClientActivationRequest(_joinAddress, port);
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
                    new CSteamID(lobbyId), null, null, HandleSteamLobbyFailure))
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
            SessionActivationOutcome outcome = activation.TryBeginClient(
                new ClientActivationRequest(hostPlatformId));
            ProductionLog.Log(
                "[lobby] Steam join activation code=" + outcome.Code
                + " detail=" + outcome.Detail);
            SetStatus(Describe(outcome.Code), outcome.Detail);
            if (outcome.Code == SessionActivationOutcomeCode.Rejected)
                SteamLobby.LeaveLobby();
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

        private void HandleClosed()
        {
            SteamLobby.SetLobbyReadyHandler(null);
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

        /// <summary>Reads the runtime's state into the banner; true if live.</summary>
        private bool ReadStatus()
        {
            if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
                    out RuntimeSessionStatus status))
            {
                _status = "The multiplayer runtime is not ready.";
                _hint = string.Empty;
                return false;
            }
            if (status.IsLive)
            {
                _status = "Connected as " + status.Role + ".";
                _hint = "The colony is running in multiplayer.";
                return true;
            }
            if (status.IsRoleBound)
            {
                _status = "Connecting as " + status.Role + "…";
                _hint = "Waiting for the session to come up.";
                return false;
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
    }
}
