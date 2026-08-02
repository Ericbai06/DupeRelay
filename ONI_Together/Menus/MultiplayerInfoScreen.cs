using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.UI;
using UnityEngine;

namespace ONI_Together.Menus
{
    public sealed class MultiplayerInfoScreen : MonoBehaviour
    {
        public static void Show(Transform parent)
        {
            _ = parent;
            if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
                    out RuntimeSessionStatus status)
                || !status.IsLive)
                return;
            UnityLobbyStateDialogueUI.ShowLobbyStateWindow();
        }

        public static void Close()
        {
            UnityLobbyStateDialogueUI.CloseLobbyStateWindow();
        }
    }
}
