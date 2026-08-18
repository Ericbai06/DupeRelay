using System;
using System.Text;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using UnityEngine;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    internal sealed partial class MultiplayerLobbyDialog
    {
        private void AttachRefreshDriver(GameObject realized)
        {
            _dialogRoot = realized;
            var driver = realized.AddComponent<MultiplayerLobbyRefreshDriver>();
            driver.Bind(this);
        }

        internal void RefreshSessionView()
        {
            if (_dialogRoot == null) return;
            MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
                out RuntimeSessionStatus status);
            string signature = BuildViewSignature(status);
            if (string.Equals(signature, _viewSignature, StringComparison.Ordinal))
                return;
            _currentStatus = status;
            _viewSignature = signature;
            KScreen screen = _dialogRoot.GetComponent<KScreen>();
            if (screen == null) return;
            _dialogRoot = null;
            screen.Deactivate();
            if (_open == null) Open();
        }

        private static string BuildViewSignature(RuntimeSessionStatus status)
        {
            if (status == null) return "runtime-unavailable";
            var value = new StringBuilder()
                .Append(status.IsRoleBound).Append('|')
                .Append(status.IsLive).Append('|')
                .Append(status.Role).Append('|')
                .Append(status.Players.Count);
            foreach (RuntimeSessionPlayerStatus player in status.Players)
            {
                value.Append('|').Append(player.DisplayName)
                    .Append('|').Append(player.IsHost)
                    .Append('|').Append(player.IsLocal)
                    .Append('|').Append(player.ConnectionState);
            }
            return value.ToString();
        }
    }

    internal sealed class MultiplayerLobbyRefreshDriver : MonoBehaviour
    {
        private const float RefreshIntervalSeconds = 0.75f;
        private MultiplayerLobbyDialog _owner;
        private float _nextRefresh;

        internal void Bind(MultiplayerLobbyDialog owner)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _nextRefresh = Time.unscaledTime + RefreshIntervalSeconds;
        }

        private void Update()
        {
            if (_owner == null || Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + RefreshIntervalSeconds;
            _owner.RefreshSessionView();
        }

        private void OnDestroy()
        {
            // The scene load that hosting triggers destroys this dialog
            // without running PDialog's close callback, so this is the only
            // notice the singleton gets that its copy is gone.
            _owner?.Retire();
            _owner = null;
        }
    }
}
