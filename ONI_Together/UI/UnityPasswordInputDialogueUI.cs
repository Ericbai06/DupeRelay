using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.UI.lib.FUI;
using UI.lib.UIcmp;
using UnityEngine;

namespace ONI_Together.UI
{
    internal sealed class UnityPasswordInputDialogueUI : FScreen
    {
        public static UnityPasswordInputDialogueUI Instance;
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
            FButton confirm = transform.Find("HostMenu/Buttons/Confirm").gameObject
                .AddOrGet<FButton>();
            confirm.SetInteractable(false);
            FButton cancel = transform.Find("HostMenu/Buttons/Cancel").gameObject
                .AddOrGet<FButton>();
            cancel.OnClick += () => Show(false);
            _initialized = true;
        }

        public static void ShowPasswordDialogueFor(ulong lobby)
        {
            _ = lobby;
            MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(out _);
            string currentScene = App.GetCurrentSceneName();
            if (currentScene != _lastScene)
                OnSceneChanged();
            _lastScene = currentScene;
            if (Instance == null)
            {
                GameObject screen = Util.KInstantiateUI(
                    ModAssets.MP_PW_Dialogue,
                    ModAssets.ParentScreen,
                    true);
                Instance = screen.AddOrGet<UnityPasswordInputDialogueUI>();
                Instance.Init();
            }
            Instance.Show(true);
            Instance.transform.SetAsLastSibling();
        }
    }
}
