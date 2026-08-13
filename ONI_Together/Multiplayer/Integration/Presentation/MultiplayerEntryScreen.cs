using System;
using System.Collections.Generic;
using System.Globalization;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Presentation.Lib.Fui;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport.Steamworks;
using Steamworks;
using TMPro;
using UnityEngine;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    internal sealed class MultiplayerEntryScreen : FScreen
    {
        private const string DefaultHostBindAddress = "0.0.0.0";
        private const string DefaultClientHostAddress = "127.0.0.1";
        private const ushort DefaultPort = 8080;
        private const ushort InvalidPort = 0;
        private const int EmptyArtifactCount = 0;
        private const int FirstArtifactIndex = 0;
        private const string SaveArtifactLabelFormat = "{0} · Cycle {1} · {2}";
        private const float UiRefreshIntervalSeconds = 0.25f;
        private const string ClickReceivedDiagnosticLabel = "MP CLICK";
        private const string AssetsLoadedDiagnosticLabel = "MP ASSETS";
        private const string ParentResolvedDiagnosticLabel = "MP PARENT";
        private const string ScreenCreatedDiagnosticLabel = "MP SCREEN";
        private const string AssetLoadFailedDiagnosticLabel = "MP ASSET FAIL";
        private const string ParentUnavailableDiagnosticLabel = "MP PARENT FAIL";
        private const string ScreenCreationFailedDiagnosticLabel = "MP SCREEN FAIL";

        private static MultiplayerEntryScreen _instance;
        private static string _lastScene = string.Empty;

        private FButton _hostButton;
        private FButton _joinButton;
        private FButton _cancelButton;
        private FButton _closeButton;
        private FInputField _hostAddress;
        private FInputField _hostPort;
        private FInputField _clientAddress;
        private FInputField _clientPort;
        private string _selectedArtifactId;
        private float _nextUiRefreshTime;
        private bool _steamTransport;
        private bool _initialized;

        internal static void OpenFromMainMenu()
            => Open();

        internal static void OpenFromPauseScreen()
        {
            PauseScreen.Instance?.Show(false);
            Open();
        }

        private static void Open()
        {
            MainMenuEntryPoint.ShowMultiplayerButtonStatus(
                ClickReceivedDiagnosticLabel);
            if (!PresentationAssets.TryLoadOnce())
            {
                MainMenuEntryPoint.ShowMultiplayerButtonStatus(
                    AssetLoadFailedDiagnosticLabel);
                return;
            }
            MainMenuEntryPoint.ShowMultiplayerButtonStatus(
                AssetsLoadedDiagnosticLabel);

            string currentScene = App.GetCurrentSceneName();
            if (!string.Equals(currentScene, _lastScene, StringComparison.Ordinal)
                || _instance == null)
            {
                DestroyInstance();
                _lastScene = currentScene;
            }

            GameObject parent = PresentationAssets.ResolveParent();
            if (parent == null)
            {
                ProductionLog.LogWarning(
                    "Multiplayer entry screen was not opened because its parent is unavailable.");
                MainMenuEntryPoint.ShowMultiplayerButtonStatus(
                    ParentUnavailableDiagnosticLabel);
                return;
            }
            MainMenuEntryPoint.ShowMultiplayerButtonStatus(
                ParentResolvedDiagnosticLabel);

            if (_instance == null)
            {
                GameObject screen = Util.KInstantiateUI(
                    PresentationAssets.MainScreenPrefab,
                    parent,
                    true);
                if (screen == null)
                {
                    ProductionLog.LogWarning(
                        "Multiplayer entry screen prefab instantiation failed.");
                    MainMenuEntryPoint.ShowMultiplayerButtonStatus(
                        ScreenCreationFailedDiagnosticLabel);
                    return;
                }
                _instance = screen.AddOrGet<MultiplayerEntryScreen>();
                _instance.Initialize();
            }

            MainMenuEntryPoint.ShowMultiplayerButtonStatus(
                ScreenCreatedDiagnosticLabel);
            _instance.Show(true);
            _instance.transform.SetAsLastSibling();
        }

        public override void OnPrefabInit()
        {
            base.OnPrefabInit();
            Initialize();
        }

        private void Initialize()
        {
            if (_initialized)
                return;
            _initialized = true;
            // Before anything is wired: the whole contract in one line, so a
            // prefab that has drifted is named here instead of surfacing later
            // as a button that appears to do nothing.
            ReportPrefabContract();
            SteamLobby.Initialize();
            SteamLobby.SetLobbyReadyHandler(HandleSteamLobbyReady);
            HideUnsupportedControls();
            WireButtons();
            ConfigureInputs();
            ShowMainMenu();
            RefreshSaveArtifacts();
            RefreshSessionView();
        }

        private void HideUnsupportedControls()
        {
            Hide("AdditionalHostSettings");
            Hide("HostMenu/AdditionalSettings");
            Hide("HostMenu/LobbySize");
            Hide("HostMenu/SteamHosting");
            Hide("LobbyList");
            Hide("MainMenu/LobbyCodeJoin");
            SetVisible("HostMenu/HostViaButtons/Steam", true);
            SetVisible("MainMenu/JoinViaButtons/Steam", true);
        }

        private void WireButtons()
        {
            _closeButton = WireButton("TopBar/CloseButton", HandleCancel);
            WireButton("MainMenu/Cancel", HandleCancel);
            _cancelButton = WireButton("HostMenu/Buttons/Cancel", HandleCancel);
            _hostButton = WireButton("MainMenu/HostGameButton", OpenHostMenu);
            WireButton("HostMenu/HostViaButtons/LAN", SelectLanHostTransport);
            WireButton("HostMenu/HostViaButtons/Steam", SelectSteamHostTransport);
            WireButton("MainMenu/JoinViaButtons/LAN", OpenJoinMenu);
            WireButton("MainMenu/JoinViaButtons/Steam", OpenSteamJoinMenu);
            _joinButton = WireButton("MainMenu/LanJoin/JoinLANButton", BeginClient);
            WireButton("HostMenu/Buttons/StartHosting", BeginHost);
        }

        private void ConfigureInputs()
        {
            _hostAddress = WireInput(
                "HostMenu/LanHosting/IpTarget/Input",
                DefaultHostBindAddress,
                // Alphanumeric silently strips '.', '-', ':' — unusable for
                // IPs or hostnames (e.g. Tailscale MagicDNS names).
                TMP_InputField.ContentType.Standard);
            _hostPort = WireInput(
                "HostMenu/LanHosting/Port/Input",
                DefaultPort.ToString(CultureInfo.InvariantCulture),
                TMP_InputField.ContentType.IntegerNumber);
            _clientAddress = WireInput(
                "MainMenu/LanJoin/Inputs/IpInput",
                DefaultClientHostAddress,
                TMP_InputField.ContentType.Standard);
            _clientPort = WireInput(
                "MainMenu/LanJoin/Inputs/Port",
                DefaultPort.ToString(CultureInfo.InvariantCulture),
                TMP_InputField.ContentType.IntegerNumber);
        }

        private void ShowMainMenu()
        {
            _steamTransport = false;
            SetVisible("MainMenu", true);
            SetVisible("HostMenu", false);
            SetVisible("MainMenu/LanJoin", false);
            SetVisible("MainMenu/HostGameButton", true);
            SetVisible("MainMenu/JoinViaButtons", true);
        }

        private void OpenHostMenu()
        {
            RefreshSaveArtifacts();
            SetVisible("MainMenu", false);
            SetVisible("HostMenu", true);
            SetVisible("MainMenu/LanJoin", false);
            RefreshSessionView();
        }

        private void OpenJoinMenu()
        {
            _steamTransport = false;
            SetVisible("MainMenu", true);
            SetVisible("HostMenu", false);
            SetVisible("MainMenu/HostGameButton", false);
            SetVisible("MainMenu/JoinViaButtons", false);
            SetVisible("MainMenu/LanJoin", true);
            RefreshSessionView();
        }

        private void OpenSteamJoinMenu()
        {
            _steamTransport = true;
            SetVisible("MainMenu", true);
            SetVisible("HostMenu", false);
            SetVisible("MainMenu/HostGameButton", false);
            SetVisible("MainMenu/JoinViaButtons", false);
            SetVisible("MainMenu/LanJoin", true);
            SetLabel("MainMenu/LanJoin/Title", "Join Steam Lobby");
            SetLabel("MainMenu/LanJoin/Inputs/IpInput/Label", "Lobby Code");
            SetStatus("Enter a Steam lobby code or accept a friend invite.");
            SteamLobby.RequestLobbyList(
                lobbies => SetStatus("Steam lobby discovery returned "
                    + lobbies.Count + " lobby entries."));
            RefreshSessionView();
        }

        private void SelectLanHostTransport()
        {
            _steamTransport = false;
            SetStatus("LAN transport selected.");
        }

        private void SelectSteamHostTransport()
        {
            _steamTransport = true;
            SetStatus("Steam transport selected.");
        }

        private void BeginHost()
        {
            if (!TryReadHostRequest(out HostActivationRequest request))
                return;
            if (string.IsNullOrWhiteSpace(_selectedArtifactId))
            {
                SetStatus("Select a save to host.");
                return;
            }
            if (_steamTransport)
            {
                SetStatus("Creating Steam lobby...");
                SteamLobby.CreateLobby(
                    virtualPort: request.Port,
                    onSuccess: () => BeginHostActivation(request),
                    onError: SetStatus);
                return;
            }
            BeginHostActivation(request);
        }

        private void BeginHostActivation(HostActivationRequest request)
        {
            if (!MultiplayerRuntimeBootstrap.TryLoadHostSave(
                    _selectedArtifactId, request, out SessionActivationOutcome outcome))
            {
                SetStatus("The multiplayer runtime is not ready.");
                return;
            }
            // The screen's decision only ever reached the on-screen status
            // line, so a crash that followed a host click left no record of
            // whether the activation was rejected or actually started.
            ProductionLog.Log(
                "[entry-screen] host activation artifact=" + _selectedArtifactId
                + " code=" + outcome.Code + " detail=" + outcome.Detail);
            SetStatus(outcome.Detail);
            RefreshSessionView();
        }

        private void BeginClient()
        {
            if (_steamTransport)
            {
                BeginSteamClientJoin();
                return;
            }
            if (!TryReadClientRequest(out ClientActivationRequest request))
                return;
            if (!MultiplayerRuntimeBootstrap.TryReadSessionActivation(
                    out ISessionActivationPort activation))
            {
                SetStatus("The multiplayer runtime is not ready.");
                return;
            }
            SessionActivationOutcome outcome = activation.TryBeginClient(request);
            SetStatus(outcome.Detail);
            RefreshSessionView();
        }

        private void BeginSteamClientJoin()
        {
            string value = _clientAddress?.Value?.Trim();
            if (!ulong.TryParse(value, NumberStyles.None,
                    CultureInfo.InvariantCulture, out ulong lobbyId)
                || lobbyId == 0)
            {
                SetStatus("Steam lobby code must be a positive integer.");
                return;
            }
            SetStatus("Joining Steam lobby...");
            if (!SteamLobby.TryJoinLobby(new CSteamID(lobbyId), null, null, SetStatus))
                SetStatus("Steam lobby join did not start.");
        }

        private void HandleSteamLobbyReady(ulong hostPlatformId)
        {
            if (!MultiplayerRuntimeBootstrap.TryReadSessionActivation(
                    out ISessionActivationPort activation))
            {
                SetStatus("The multiplayer runtime is not ready.");
                return;
            }
            if (activation.Read().State != SessionState.Idle)
                return;
            SessionActivationOutcome outcome = activation.TryBeginClient(
                new ClientActivationRequest(hostPlatformId));
            SetStatus(outcome.Detail);
            RefreshSessionView();
        }

        private bool TryReadHostRequest(out HostActivationRequest request)
        {
            request = null;
            if (!TryReadPort(_hostPort, out ushort port))
                return false;
            string bindAddress = _hostAddress?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(bindAddress))
            {
                SetStatus("Enter a host bind address.");
                return false;
            }
            request = new HostActivationRequest(
                bindAddress,
                port,
                _steamTransport
                    ? SessionTransportKind.Steam
                    : SessionTransportKind.Lan);
            return true;
        }

        private bool TryReadClientRequest(out ClientActivationRequest request)
        {
            request = null;
            if (!TryReadPort(_clientPort, out ushort port))
                return false;
            string hostAddress = _clientAddress?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(hostAddress))
            {
                SetStatus("Enter the host address.");
                return false;
            }
            request = new ClientActivationRequest(hostAddress, port);
            return true;
        }

        private bool TryReadPort(FInputField field, out ushort port)
        {
            port = InvalidPort;
            if (field == null || !ushort.TryParse(
                    field.Value,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out port)
                || port == InvalidPort)
            {
                SetStatus("Port must be an integer from 1 to 65535.");
                return false;
            }
            return true;
        }

        // Mirrors upstream's StartHostingGame: there is no in-dialog save
        // picker. The most recent hostable save is selected automatically
        // and named in the title; Start Hosting always acts on it.
        private void RefreshSaveArtifacts()
        {
            if (!MultiplayerRuntimeBootstrap.TryReadSaveArtifactCatalog(
                    out ISaveArtifactCatalogPort catalog))
                return;
            IReadOnlyList<SaveArtifactSummary> artifacts =
                catalog.ListHostableArtifacts();
            if (artifacts == null)
                return;
            SaveArtifactSummary selected = FindArtifact(artifacts, _selectedArtifactId);
            if (selected == null)
            {
                selected = artifacts.Count == EmptyArtifactCount
                    ? null
                    : artifacts[FirstArtifactIndex];
                _selectedArtifactId = selected?.ArtifactId;
            }
            SetLabel("HostMenu/Title", selected == null
                ? "Host Game · No Saves Available"
                : "Host Game · " + FormatSaveLabel(selected));
        }

        private static SaveArtifactSummary FindArtifact(
            IReadOnlyList<SaveArtifactSummary> artifacts,
            string artifactId)
        {
            if (string.IsNullOrWhiteSpace(artifactId))
                return null;
            foreach (SaveArtifactSummary artifact in artifacts)
                if (string.Equals(artifact.ArtifactId, artifactId,
                        StringComparison.Ordinal))
                    return artifact;
            return null;
        }

        private static string FormatSaveLabel(SaveArtifactSummary artifact)
            => string.Format(
                CultureInfo.InvariantCulture,
                SaveArtifactLabelFormat,
                artifact.DisplayName,
                artifact.Cycle,
                artifact.DlcMarker);

        private void RefreshSessionView()
        {
            if (!MultiplayerRuntimeBootstrap.TryReadSessionActivation(
                    out ISessionActivationPort activation))
                return;
            SessionEntryView view = SessionEntryPresenter.Read(activation);
            bool pendingHostSave = MultiplayerRuntimeBootstrap
                .TryReadHostSaveLoadPort(out IHostSaveLoadPort hostSaveLoad)
                && hostSaveLoad.IsHostSaveLoadPending;
            SetStatus(view.Banner);
            _hostButton?.SetInteractable(view.CanHost && !pendingHostSave);
            _joinButton?.SetInteractable(view.CanJoin);
            _cancelButton?.SetInteractable(true);
            _closeButton?.SetInteractable(true);
        }

        private void HandleCancel()
        {
            if (MultiplayerRuntimeBootstrap.TryReadSessionActivation(
                    out ISessionActivationPort activation)
                && SessionEntryPresenter.Read(activation).CanTerminate)
            {
                SessionActivationOutcome outcome = activation.TryTerminate();
                SetStatus(outcome.Detail);
                return;
            }
            base.OnClickCancel();
        }

        private void SetStatus(string status)
        {
            if (!string.IsNullOrWhiteSpace(status))
                SetLabel("TopBar/Label", status);
        }

        private FButton WireButton(string path, System.Action action)
        {
            GameObject target = FindObject(path);
            if (target == null)
            {
                ProductionLog.LogWarning("Multiplayer UI button is missing: " + path);
                return null;
            }
            FButton button = target.AddOrGet<FButton>();
            button.ClearOnClick();
            button.OnClick += action;
            return button;
        }

        private FInputField WireInput(
            string path,
            string defaultValue,
            TMP_InputField.ContentType contentType)
        {
            GameObject target = FindObject(path);
            if (target == null)
            {
                ProductionLog.LogWarning("Multiplayer UI input is missing: " + path);
                return null;
            }
            FInputField field = target.AddOrGet<FInputField>();
            field.Configure(contentType, defaultValue);
            return field;
        }

        private void Hide(string path)
            => SetVisible(path, false);

        /// <summary>
        /// Shows or hides one node, and says so when the node is not there.
        /// </summary>
        /// <remarks>
        /// This used to no-op in silence on a path that does not resolve, and
        /// WireButton's warning did not cover it: a panel whose buttons all
        /// wire correctly can still be left visible next to the panel that
        /// replaced it, because only the show succeeded and the hide vanished.
        /// A screen stuck half in one mode and half in another looks like a
        /// dead button, which is the report this arrived as.
        /// </remarks>
        private void SetVisible(string path, bool visible)
        {
            GameObject target = FindObject(path);
            if (target == null)
            {
                ProductionLog.LogWarning(
                    "Multiplayer UI node is missing, cannot set visible="
                    + visible + ": " + path);
                return;
            }
            target.SetActive(visible);
        }

        /// <summary>
        /// Every node path this screen addresses in the entry prefab.
        /// </summary>
        /// <remarks>
        /// The screen reaches into the prefab by string, so a renamed or moved
        /// node degrades instead of failing: the wire warns, the show/hide is
        /// silent, and what the player sees is a button that "does nothing".
        /// Naming the whole contract in one place lets it be checked against
        /// the real prefab in one pass, and FindObject asserts membership in
        /// Debug so a path added to the code but not to this list is caught at
        /// the call rather than by whoever reports the dead button.
        /// </remarks>
        internal static readonly string[] RequiredPrefabPaths =
        {
            "TopBar/CloseButton",
            "TopBar/Label",
            "MainMenu",
            "MainMenu/Cancel",
            "MainMenu/HostGameButton",
            "MainMenu/JoinViaButtons",
            "MainMenu/JoinViaButtons/LAN",
            "MainMenu/JoinViaButtons/Steam",
            "MainMenu/LanJoin",
            "MainMenu/LanJoin/Title",
            "MainMenu/LanJoin/JoinLANButton",
            "MainMenu/LanJoin/Inputs/IpInput",
            "MainMenu/LanJoin/Inputs/IpInput/Label",
            "MainMenu/LanJoin/Inputs/Port",
            "MainMenu/LobbyCodeJoin",
            "HostMenu",
            "HostMenu/Title",
            "HostMenu/AdditionalSettings",
            "HostMenu/LobbySize",
            "HostMenu/SteamHosting",
            "HostMenu/Buttons/Cancel",
            "HostMenu/Buttons/StartHosting",
            "HostMenu/HostViaButtons/LAN",
            "HostMenu/HostViaButtons/Steam",
            "HostMenu/LanHosting/IpTarget/Input",
            "HostMenu/LanHosting/Port/Input",
            "AdditionalHostSettings",
            "LobbyList",
        };

        /// <summary>
        /// Logs the screen-to-prefab contract once, when the screen is built.
        /// Warns only when it is broken, so a healthy run stays quiet.
        /// </summary>
        private void ReportPrefabContract()
        {
            System.Collections.Generic.IReadOnlyList<string> missing =
                FindMissingPrefabPaths(transform);
            if (missing.Count == 0) return;
            ProductionLog.LogWarning(
                "Multiplayer UI prefab is missing " + missing.Count + " of "
                + RequiredPrefabPaths.Length + " addressed nodes: "
                + string.Join(", ", System.Linq.Enumerable.ToArray(missing)));
        }

        /// <summary>
        /// Paths in <see cref="RequiredPrefabPaths"/> that the prefab does not
        /// have. Empty means the screen and the asset still agree.
        /// </summary>
        internal static System.Collections.Generic.IReadOnlyList<string>
            FindMissingPrefabPaths(Transform root)
        {
            var missing = new System.Collections.Generic.List<string>();
            if (root == null) return RequiredPrefabPaths;
            foreach (string path in RequiredPrefabPaths)
                if (root.Find(path) == null)
                    missing.Add(path);
            return missing;
        }

        private GameObject FindObject(string path)
        {
#if DEBUG
            if (System.Array.IndexOf(RequiredPrefabPaths, path) < 0)
            {
                ProductionLog.LogError(
                    "Multiplayer UI path is not declared in RequiredPrefabPaths, "
                    + "so nothing checks it against the prefab: " + path);
            }
#endif
            return transform.Find(path)?.gameObject;
        }

        private void SetLabel(string path, string value)
        {
            GameObject target = FindObject(path);
            if (target == null)
            {
                ProductionLog.LogWarning(
                    "Multiplayer UI label is missing: " + path);
                return;
            }
            SetLabel(target.transform, value);
        }

        private static void SetLabel(Transform root, string value)
        {
            LocText locText = root.GetComponentInChildren<LocText>(true);
            if (locText != null)
            {
                // LocText re-applies Strings.Get(key) the first time it becomes
                // active in hierarchy (e.g. once HostMenu is shown), which would
                // silently overwrite this value with the template's baked-in key.
                locText.key = string.Empty;
                locText.text = value ?? string.Empty;
                return;
            }
            TMP_Text text = root.GetComponentInChildren<TMP_Text>(true);
            if (text != null)
                text.text = value ?? string.Empty;
        }

        private void Update()
        {
            if (!_initialized || !gameObject.activeInHierarchy)
                return;
            SteamLobby.Initialize();
            if (Time.unscaledTime < _nextUiRefreshTime)
                return;
            _nextUiRefreshTime = Time.unscaledTime + UiRefreshIntervalSeconds;
            RefreshSessionView();
        }

        private static void DestroyInstance()
        {
            if (_instance == null)
                return;
            SteamLobby.SetLobbyReadyHandler(null);
            Destroy(_instance.gameObject);
            _instance = null;
        }
    }
}
