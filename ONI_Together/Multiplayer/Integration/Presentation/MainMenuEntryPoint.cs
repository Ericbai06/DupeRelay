using System;
using System.Linq;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Runtime;
using UnityEngine;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    internal static class MainMenuEntryPoint
    {
        private const string MultiplayerButtonLabel = "MULTIPLAYER";
        private const string MultiplayerButtonObjectName = "MultiplayerButton";
        private const int SecondaryLabelIndex = 1;

        private sealed class MultiplayerButtonBindingMarker : MonoBehaviour
        {
        }

        /// <summary>
        /// Keeps asking to install the Steam join listener until Steam is up.
        /// </summary>
        /// <remarks>
        /// The listener install is a no-op while SteamManager is still coming
        /// up, and the main menu regularly appears first. A single install
        /// call at menu build silently lost the race, and with it every
        /// accepted invite until the player opened the multiplayer page by
        /// hand. Once Steam is ready this also runs the one-shot check for a
        /// "+connect_lobby" launch, which is how an invite arrives when the
        /// game was not running to hear the callback.
        /// </remarks>
        private sealed class SteamJoinListenerRetryDriver : MonoBehaviour
        {
            private const float RetryIntervalSeconds = 0.5f;
            private float _nextAttempt;

            private void Update()
            {
                if (Time.unscaledTime < _nextAttempt) return;
                _nextAttempt = Time.unscaledTime + RetryIntervalSeconds;
                if (!SteamManager.Initialized) return;
                MultiplayerLobbyDialog.InstallSteamJoinListener();
                ONI_Together.Multiplayer.Integration.Transport.Steamworks
                    .SteamLobby.CheckLaunchInvite();
                Destroy(this);
            }
        }

        /// <summary>
        /// Keeps a joining client's socket and deadline moving while the main
        /// menu is still on screen and Game.Update does not exist.
        /// </summary>
        private sealed class MainMenuJoinPumpDriver : MonoBehaviour
        {
            private void Update()
            {
                if (!MultiplayerRuntimeBootstrap.TryReadSessionActivation(
                        out ISessionActivationPort activation)
                    || activation.Read().State != SessionState.ClientJoining)
                    return;
                MultiplayerRuntimeBootstrap.PumpTransportAcrossWorldLoad();
                ProductionLog.EverySeconds("main-menu-join-pump", 5,
                    () => "[main-menu-join-pump] client transport and deadline polled.");
            }
        }

        internal static void OnPrefabInitPostfix(MainMenu __instance)
        {
            AddMultiplayerButton(__instance);
        }

        internal static void AttachToCurrentMenu()
        {
            MainMenu menu = UnityEngine.Object.FindFirstObjectByType<MainMenu>();
            AddMultiplayerButton(menu);
        }

        private static bool AddMultiplayerButton(MainMenu menu)
        {
            if (menu == null || menu.buttonParent == null)
                return false;

            // The main menu is where an invite gets accepted, so this is where
            // the Steam join callbacks have to already be listening. The
            // install is retried until Steam itself is ready; see the driver.
            MultiplayerLobbyDialog.InstallSteamJoinListener();
            if (menu.buttonParent.GetComponent<SteamJoinListenerRetryDriver>()
                == null)
                menu.buttonParent.AddComponent<SteamJoinListenerRetryDriver>();
            if (menu.buttonParent.GetComponent<MainMenuJoinPumpDriver>() == null)
                menu.buttonParent.AddComponent<MainMenuJoinPumpDriver>();

            string labelText = MultiplayerText.Get(MultiplayerButtonLabel);
            KButton[] existingButtons = menu.buttonParent
                .GetComponentsInChildren<KButton>(true)
                .Where(button => string.Equals(
                        button.gameObject.name,
                        MultiplayerButtonObjectName,
                        StringComparison.Ordinal)
                    || string.Equals(
                        button.GetComponentInChildren<LocText>(true)?.text,
                        labelText,
                        StringComparison.Ordinal))
                .ToArray();
            if (existingButtons.Length > 0)
            {
                foreach (KButton existingButton in existingButtons)
                {
                    SetButtonLabels(existingButton.gameObject, labelText);
                    BindMultiplayerButton(existingButton, menu.Button_NewGame);
                }
                return true;
            }

            if (menu.buttonPrefab == null)
            {
                ProductionLog.LogWarning(
                    "MainMenu multiplayer entry was not added because the stock button template is unavailable.");
                return false;
            }

            KButton multiplayerButton = Util.KInstantiateUI<KButton>(
                menu.buttonPrefab.gameObject,
                menu.buttonParent,
                true);
            if (multiplayerButton == null)
                return false;

            GameObject buttonObject = multiplayerButton.gameObject;
            buttonObject.name = MultiplayerButtonObjectName;
            SetButtonLabels(buttonObject, labelText);
            BindMultiplayerButton(multiplayerButton, menu.Button_NewGame);
            return true;
        }

        private static void SetButtonLabels(GameObject buttonObject, string labelText)
        {
            LocText[] labels = buttonObject.GetComponentsInChildren<LocText>(true);
            LocText primaryLabel = labels.FirstOrDefault();
            if (primaryLabel != null)
                SetLiteralText(primaryLabel, labelText);

            LocText secondaryLabel = labels
                .Skip(SecondaryLabelIndex)
                .FirstOrDefault();
            if (secondaryLabel != null)
                SetLiteralText(secondaryLabel, string.Empty);
        }

        private static void SetLiteralText(LocText label, string value)
        {
            label.key = string.Empty;
            label.text = value ?? string.Empty;
        }

        private static void BindMultiplayerButton(
            KButton multiplayerButton,
            KButton newGameButton)
        {
            if (multiplayerButton.GetComponent<MultiplayerButtonBindingMarker>() != null)
            {
                multiplayerButton.isInteractable = true;
                return;
            }

            multiplayerButton.isInteractable = true;
            multiplayerButton.ClearOnClick();
            multiplayerButton.onClick += MultiplayerLobbyDialog.OpenFromMainMenu;
            multiplayerButton.gameObject.AddComponent<MultiplayerButtonBindingMarker>();
            if (newGameButton != null)
                multiplayerButton.transform.SetSiblingIndex(
                    newGameButton.transform.GetSiblingIndex());
        }
    }
}
