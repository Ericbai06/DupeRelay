using System;
using System.Linq;
using ONI_Together.Diagnostics;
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

            string labelText = MultiplayerButtonLabel;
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
                    BindMultiplayerButton(existingButton, menu.Button_NewGame);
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

        internal static void ShowMultiplayerButtonStatus(string status)
        {
            MainMenu menu = UnityEngine.Object.FindFirstObjectByType<MainMenu>();
            if (menu?.buttonParent == null)
                return;

            KButton statusButton = menu.buttonParent
                .GetComponentsInChildren<KButton>(true)
                .FirstOrDefault(button => string.Equals(
                    button.gameObject.name,
                    MultiplayerButtonObjectName,
                    StringComparison.Ordinal));
            LocText statusLabel = statusButton?.GetComponentInChildren<LocText>(true);
            if (statusLabel != null)
                SetLiteralText(statusLabel, status);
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
            multiplayerButton.onPointerEnter += MarkMultiplayerButtonEntered;
            multiplayerButton.onClick += MultiplayerEntryScreen.OpenFromMainMenu;
            multiplayerButton.gameObject.AddComponent<MultiplayerButtonBindingMarker>();
            if (newGameButton != null)
                multiplayerButton.transform.SetSiblingIndex(
                    newGameButton.transform.GetSiblingIndex());
        }

        private static void MarkMultiplayerButtonEntered()
            => ShowMultiplayerButtonStatus("MP ENTER");

    }
}
