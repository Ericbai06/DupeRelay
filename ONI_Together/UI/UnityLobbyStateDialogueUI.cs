using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.UI.lib.FUI;
using Shared.Profiling;
using UI.lib.UIcmp;
using UnityEngine;

namespace ONI_Together.UI
{
    internal sealed class UnityLobbyStateDialogueUI : FScreen
    {
        public static UnityLobbyStateDialogueUI Instance;
        private static string _lastScene = string.Empty;

        private FButton _close;
        private FInputField2 _role;
        private LocText _worldLoad;
        private FButton _copy;
        private FButton _invite;
        private FButton _endSession;
        private bool _initialized;

        public static void OnSceneChanged()
        {
            if (Instance == null)
                return;
            Object.Destroy(Instance.gameObject);
            Instance = null;
        }

        public void Init()
        {
            if (_initialized)
                return;
            _close = transform.Find("TopBar/CloseButton").gameObject.AddOrGet<FButton>();
            _close.OnClick += CloseLobbyStateWindow;
            _role = transform.Find("LobbyCode").FindOrAddComponent<FInputField2>();
            _worldLoad = transform.Find("ConnectedPlayersState").gameObject
                .GetComponent<LocText>();
            _copy = transform.Find("LobbyCode/CopyLobbyCodeButton").gameObject
                .AddOrGet<FButton>();
            _invite = transform.Find("InviteFriends").gameObject.AddOrGet<FButton>();
            _endSession = transform.Find("EndSession").gameObject.AddOrGet<FButton>();
            _copy.SetInteractable(false);
            _invite.SetInteractable(false);
            _endSession.SetInteractable(false);
            transform.Find("PerformSync").gameObject.SetActive(false);
            _initialized = true;
        }

        public static void ShowLobbyStateWindow()
        {
            using var _ = Profiler.Scope();
            if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
                    out RuntimeSessionStatus status)
                || !status.IsLive)
                return;
            ShowWindow();
            Instance.ShowStatus(status);
        }

        public static void CloseLobbyStateWindow()
        {
            Instance?.Show(false);
        }

        private void ShowStatus(RuntimeSessionStatus status)
        {
            string role = status.Role.HasValue
                ? status.Role.Value.ToString()
                : "Unavailable";
            _role.SetTextFromData(role);
            _worldLoad.SetText(status.WorldLoad.Phase.ToString());
        }

        private static void ShowWindow()
        {
            string currentScene = App.GetCurrentSceneName();
            if (currentScene != _lastScene)
                OnSceneChanged();
            _lastScene = currentScene;
            if (Instance == null)
            {
                GameObject screen = Util.KInstantiateUI(
                    ModAssets.MP_LobbyState_Dialogue,
                    ModAssets.ParentScreen,
                    true);
                Instance = screen.AddOrGet<UnityLobbyStateDialogueUI>();
                Instance.Init();
            }
            Instance.Show(true);
            Instance.transform.SetAsLastSibling();
        }
    }
}
