using System;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.UI;
using UnityEngine;

namespace ONI_Together.Menus
{
    public sealed class HostLobbyConfigScreen : MonoBehaviour
    {
        public static void Show(Transform parent, System.Action onContinue = null)
        {
            _ = parent;
            _ = onContinue;
            MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(out _);
            UnityMultiplayerScreen.ShowWindow();
        }

        public static void Close()
        {
            UnityMultiplayerScreen.Instance?.Show(false);
        }
    }
}
