using System;
using System.Linq;
using UnityEngine.Events;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    internal static class PauseMenuEntryPoint
    {
        private const string ResumeButtonLabel = "Resume";
        private const int NotFoundIndex = -1;
        private const int FirstButtonIndex = 0;
        private const int InsertAfterMatchedButtonOffset = 1;

        internal static void ConfigureButtonInfosPostfix(PauseScreen __instance)
        {
            PauseScreen pauseScreen = __instance;
            if (pauseScreen == null || pauseScreen.buttons == null)
                return;

            string label = ONI_Together.STRINGS.UI.PAUSESCREEN.MULTIPLAYER.LABEL.ToString();
            var buttonInfos = pauseScreen.buttons.ToList();
            if (buttonInfos.Any(button => string.Equals(
                    button.text,
                    label,
                    StringComparison.Ordinal)))
                return;

            int resumeIndex = buttonInfos.FindIndex(button => string.Equals(
                button.text,
                ResumeButtonLabel,
                StringComparison.Ordinal));
            int insertionIndex = resumeIndex == NotFoundIndex
                ? FirstButtonIndex
                : checked(resumeIndex + InsertAfterMatchedButtonOffset);
            buttonInfos.Insert(
                insertionIndex,
                new KModalButtonMenu.ButtonInfo(
                    label,
                    new UnityAction(MultiplayerLobbyDialog.OpenFromPauseScreen)));
            pauseScreen.buttons = buttonInfos.ToArray();
        }
    }
}
