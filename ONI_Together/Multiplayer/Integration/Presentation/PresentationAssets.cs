using System;
using System.IO;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Integration.Presentation.Lib;
using ONI_Together.Multiplayer.Integration.Presentation.Lib.Tmp;
using UnityEngine;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    public static class PresentationAssets
    {
        private const string BundleName = "oni_mp_ui_assets";
        private const string MainScreenAssetPath = "Assets/UIs/mp_screen.prefab";
        private const string PasswordDialogueAssetPath =
            "Assets/UIs/mp_password_dialogue.prefab";
        private const string LobbyStateDialogueAssetPath =
            "Assets/UIs/mp_lobby_state_dialogue.prefab";

        private static readonly object Gate = new object();
        private static bool _loadAttempted;
        private static bool _isAvailable;

        public static GameObject MainScreenPrefab { get; private set; }
        public static GameObject PasswordDialoguePrefab { get; private set; }
        public static GameObject LobbyStateDialoguePrefab { get; private set; }

        public static bool TryLoadOnce()
        {
            lock (Gate)
            {
                if (_loadAttempted)
                    return _isAvailable;
                _loadAttempted = true;
                string loadStage = "asset bundle";
                try
                {
                    AssetBundle bundle = AssetUtils.LoadAssetBundle(
                        BundleName,
                        platformSpecific: true);
                    if (bundle == null)
                        throw new InvalidOperationException(
                            "The multiplayer presentation bundle is unavailable.");

                    loadStage = MainScreenAssetPath;
                    MainScreenPrefab = RequirePrefab(
                        bundle.LoadAsset<GameObject>(MainScreenAssetPath),
                        MainScreenAssetPath);
                    loadStage = PasswordDialogueAssetPath;
                    PasswordDialoguePrefab = RequirePrefab(
                        bundle.LoadAsset<GameObject>(PasswordDialogueAssetPath),
                        PasswordDialogueAssetPath);
                    loadStage = LobbyStateDialogueAssetPath;
                    LobbyStateDialoguePrefab = RequirePrefab(
                        bundle.LoadAsset<GameObject>(LobbyStateDialogueAssetPath),
                        LobbyStateDialogueAssetPath);

                    loadStage = "TMP font discovery";
                    TmpConverter converter = new TmpConverter();
                    loadStage = "TMP text conversion: " + MainScreenAssetPath;
                    converter.ReplaceAllText(MainScreenPrefab, MainScreenAssetPath);
                    loadStage = "TMP text conversion: " + PasswordDialogueAssetPath;
                    converter.ReplaceAllText(
                        PasswordDialoguePrefab,
                        PasswordDialogueAssetPath);
                    loadStage = "TMP text conversion: " + LobbyStateDialogueAssetPath;
                    converter.ReplaceAllText(
                        LobbyStateDialoguePrefab,
                        LobbyStateDialogueAssetPath);
                    loadStage = "prefab component validation";
                    ValidatePrefabComponents(MainScreenPrefab, MainScreenAssetPath);
                    ValidatePrefabComponents(
                        PasswordDialoguePrefab,
                        PasswordDialogueAssetPath);
                    ValidatePrefabComponents(
                        LobbyStateDialoguePrefab,
                        LobbyStateDialogueAssetPath);

                    _isAvailable = true;
                    return true;
                }
                catch (Exception error)
                {
                    MainScreenPrefab = null;
                    PasswordDialoguePrefab = null;
                    LobbyStateDialoguePrefab = null;
                    ProductionLog.LogError(
                        "Multiplayer presentation assets failed closed at "
                        + loadStage + ": "
                        + error.GetBaseException().Message);
                    return false;
                }
            }
        }

        public static GameObject ResolveParent()
        {
            if (App.GetCurrentSceneName() == "frontend")
                return FrontEndManager.Instance?.gameObject;

            if (PauseScreen.Instance?.transform?.parent != null)
                return PauseScreen.Instance.transform.parent.gameObject;

            return GameScreenManager.Instance?.GetParent(
                GameScreenManager.UIRenderTarget.ScreenSpaceOverlay);
        }

        private static GameObject RequirePrefab(GameObject prefab, string assetPath)
            => prefab ?? throw new InvalidDataException(
                "Presentation asset is missing: " + assetPath);

        private static void ValidatePrefabComponents(
            GameObject prefab,
            string assetPath)
        {
            foreach (Component component in prefab.GetComponentsInChildren<Component>(true))
            {
                if (component == null)
                    throw new InvalidDataException(
                        "Presentation prefab contains a missing component: "
                        + assetPath);
            }
        }
    }
}
