using System;
using System.Text;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport.Steamworks;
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
            RefreshPlayerLatencies(status);
            RefreshLoadingProgress();
            // Before the signature comparison below, which only sees a bound
            // role: a join the host refused never binds one, so a refusal
            // changes nothing the signature is built from and would be
            // skipped entirely.
            SettlePendingInvite(status);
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

        private bool _showingLoading;

        private void RefreshLoadingProgress()
        {
            var loading = SessionLoadingProgress.Read();
            if (loading.IsActive)
            {
                _showingLoading = true;
                SetLabel(_statusLabel, SessionLoadingPresentation.Describe(loading));
                SetLabel(_hintLabel, MultiplayerText.Format(
                    "Total elapsed: {0}s.",
                    "累计已用 {0} 秒。", (int)loading.ElapsedSeconds));
            }
            else if (_showingLoading)
            {
                _showingLoading = false;
                ReadStatus();
                SetLabel(_statusLabel, MultiplayerText.Get(_status));
                SetLabel(_hintLabel, MultiplayerText.Get(_hint));
            }
        }

        // Latency is a frequently changing value. Updating the realized labels
        // preserves dialog focus and input instead of rebuilding the whole page.
        private readonly System.Collections.Generic.List<GameObject> _playerLatencyLabels =
            new System.Collections.Generic.List<GameObject>();

        private void RefreshPlayerLatencies(RuntimeSessionStatus status)
        {
            if (status == null) return;
            int count = Math.Min(status.Players.Count, _playerLatencyLabels.Count);
            for (int index = 0; index < count; index++)
                SetLabel(_playerLatencyLabels[index], FormatLatency(status.Players[index].LatencyMs));
        }

        internal static string FormatLatency(int? milliseconds)
            => milliseconds.HasValue ? milliseconds.Value + " ms" : "—";

        /// <summary>
        /// Closes out an invited join: forgets the invite once a role is
        /// bound, and turns the host's refusal back into the password prompt.
        /// </summary>
        /// <remarks>
        /// The refusal is asynchronous. <c>TryBeginClient</c> only starts the
        /// join -- the password is compared by the host when the hello lands
        /// -- so the outcome the button saw says nothing about whether the
        /// password was right. What says so is the activation port handing the
        /// state back to Idle with a stated failure, which is unambiguous
        /// because beginning the join cleared that field first.
        /// </remarks>
        private void SettlePendingInvite(RuntimeSessionStatus status)
        {
            if (_pendingInvite == null) return;
            if (status != null && status.IsRoleBound)
            {
                _pendingInvite = null;
                _awaitingInvitedJoin = false;
                return;
            }
            if (!_awaitingInvitedJoin) return;
            if (!MultiplayerRuntimeBootstrap.TryReadSessionActivation(
                    out ISessionActivationPort activation))
                return;
            SessionActivationStatus activationStatus = activation.Read();
            if (activationStatus == null
                || activationStatus.State != SessionState.Idle
                || string.IsNullOrWhiteSpace(activationStatus.LastFailure))
                return;
            _awaitingInvitedJoin = false;
            ONI_Together.Diagnostics.ProductionLog.Log(
                "[lobby] invited join refused: " + activationStatus.LastFailure);
            if (SteamLobby.InLobby) SteamLobby.LeaveLobby();
            PromptForInvitePassword(activationStatus.LastFailure);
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
