using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.UI.lib.FUI;
using UI.lib.UIcmp;
using UnityEngine;

namespace ONI_Together.UI
{
    internal sealed class UnityMultiplayerScreen : FScreen
    {
        public static UnityMultiplayerScreen Instance;
        private static string _lastScene = string.Empty;
        private bool _initialized;

        public static void OnSceneChanged()
        {
            if (Instance == null)
                return;
            UnityEngine.Object.Destroy(Instance.gameObject);
            Instance = null;
        }

        public void Init()
        {
            if (_initialized)
                return;
            FButton close = transform.Find("TopBar/CloseButton").gameObject
                .AddOrGet<FButton>();
            close.OnClick += () => Show(false);
            DisableButton("MainMenu/HostGameButton");
            DisableButton("MainMenu/SteamJoin/JoinViaSteam");
            DisableButton("MainMenu/SteamJoin/OpenLobbyListButton");
            DisableButton("MainMenu/LobbyCodeJoin/JoinWithCodeButton");
            DisableButton("MainMenu/LanJoin/JoinLANButton");
            DisableButton("HostMenu/Buttons/StartHosting");
            DisableButton("HostMenu/AdditionalSettings");
            DisableButton("LobbyList/SearchBar/RefreshButton");
            _initialized = true;
        }

        private void DisableButton(string path)
        {
            transform.Find(path).gameObject.AddOrGet<FButton>()
                .SetInteractable(false);
        }

        public static void ShowWindow()
        {
            MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(out _);
            string currentScene = App.GetCurrentSceneName();
            if (currentScene != _lastScene)
                OnSceneChanged();
            _lastScene = currentScene;
            if (Instance == null)
            {
                GameObject screen = Util.KInstantiateUI(
                    ModAssets.MP_ScreenPrefab,
                    ModAssets.ParentScreen,
                    true);
                Instance = screen.AddOrGet<UnityMultiplayerScreen>();
                Instance.Init();
            }
            Instance.Show(true);
            Instance.transform.SetAsLastSibling();
        }

        public static void OpenFromMainMenu()
        {
            ShowWindow();
        }

        public static void OpenFromPauseScreen()
        {
            ShowWindow();
        }
    }
}
