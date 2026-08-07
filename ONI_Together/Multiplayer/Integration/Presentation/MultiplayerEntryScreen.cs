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
        private const string SaveArtifactRowNamePrefix = "SaveArtifactRow_";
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

        private readonly List<GameObject> _saveRows = new List<GameObject>();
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
                TMP_InputField.ContentType.Alphanumeric);
            _hostPort = WireInput(
                "HostMenu/LanHosting/Port/Input",
                DefaultPort.ToString(CultureInfo.InvariantCulture),
                TMP_InputField.ContentType.IntegerNumber);
            _clientAddress = WireInput(
                "MainMenu/LanJoin/Inputs/IpInput",
                DefaultClientHostAddress,
                TMP_InputField.ContentType.Alphanumeric);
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
            SetLabel("HostMenu/Title", "Host Game · LAN");
            SetStatus("LAN transport selected.");
        }

        private void SelectSteamHostTransport()
        {
            _steamTransport = true;
            SetLabel("HostMenu/Title", "Host Game · Steam");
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

        private void RefreshSaveArtifacts()
        {
            if (!MultiplayerRuntimeBootstrap.TryReadSaveArtifactCatalog(
                    out ISaveArtifactCatalogPort catalog))
                return;
            IReadOnlyList<SaveArtifactSummary> artifacts =
                catalog.ListHostableArtifacts();
            if (artifacts == null)
                return;
            if (!ContainsArtifact(artifacts, _selectedArtifactId))
                _selectedArtifactId = artifacts.Count == EmptyArtifactCount
                    ? null
                    : artifacts[FirstArtifactIndex].ArtifactId;
            RebuildSaveRows(artifacts);
            SetSelectedSaveTitle(artifacts);
        }

        private static bool ContainsArtifact(
            IReadOnlyList<SaveArtifactSummary> artifacts,
            string artifactId)
        {
            if (string.IsNullOrWhiteSpace(artifactId))
                return false;
            foreach (SaveArtifactSummary artifact in artifacts)
                if (string.Equals(artifact.ArtifactId, artifactId,
                        StringComparison.Ordinal))
                    return true;
            return false;
        }

        private void RebuildSaveRows(IReadOnlyList<SaveArtifactSummary> artifacts)
        {
            DestroySaveRows();
            GameObject template = FindObject("HostMenu/Buttons/StartHosting");
            Transform parent = template?.transform.parent;
            if (parent == null)
                return;
            foreach (SaveArtifactSummary artifact in artifacts)
            {
                GameObject row = Instantiate(template, parent, false);
                row.name = SaveArtifactRowNamePrefix + artifact.ArtifactId;
                SetLabel(row.transform, FormatSaveLabel(artifact));
                FButton button = row.AddOrGet<FButton>();
                string artifactId = artifact.ArtifactId;
                button.ClearOnClick();
                button.OnClick += () => SelectArtifact(artifactId);
                _saveRows.Add(row);
            }
        }

        private void DestroySaveRows()
        {
            foreach (GameObject row in _saveRows)
                if (row != null)
                    Destroy(row);
            _saveRows.Clear();
        }

        private void SelectArtifact(string artifactId)
        {
            _selectedArtifactId = artifactId;
            SetLabel("HostMenu/Title", "Host Game · Save Selected");
        }

        private void SetSelectedSaveTitle(IReadOnlyList<SaveArtifactSummary> artifacts)
        {
            string title = string.IsNullOrWhiteSpace(_selectedArtifactId)
                ? "Host Game · No Saves Available"
                : "Host Game · Select a Save to Start";
            SetLabel("HostMenu/Title", title);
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

        private void SetVisible(string path, bool visible)
        {
            GameObject target = FindObject(path);
            if (target != null)
                target.SetActive(visible);
        }

        private GameObject FindObject(string path)
            => transform.Find(path)?.gameObject;

        private void SetLabel(string path, string value)
        {
            GameObject target = FindObject(path);
            if (target != null)
                SetLabel(target.transform, value);
        }

        private static void SetLabel(Transform root, string value)
        {
            LocText locText = root.GetComponentInChildren<LocText>(true);
            if (locText != null)
            {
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
