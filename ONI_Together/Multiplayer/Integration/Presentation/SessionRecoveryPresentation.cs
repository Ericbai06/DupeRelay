using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    internal static class SessionRecoveryPresentation
    {
        internal static string Describe(SessionRecoverySnapshot recovery, SessionLoadingProgressSnapshot loading)
        {
            if (recovery == null || !recovery.IsHoldingWorld) return string.Empty;
            string text;
            if (recovery.IsPaused)
                text = MultiplayerText.Format(
                    "Recovery is paused. The colony remains protected.\nRetry synchronization or exit the room.",
                    "恢复已暂停，殖民地保持暂停。\n可重试同步或退出房间。");
            else
            {
                text = MultiplayerText.Format("Restoring synchronization · attempt {0}",
                    "正在恢复同步 · 第 {0} 次尝试", recovery.Attempt +
                    (recovery.Phase == SessionRecoveryPhase.Scheduled ? 1 : 0));
                text += "\n" + (loading != null && loading.IsActive
                    ? SessionLoadingPresentation.Describe(loading)
                    : MultiplayerText.Format("Preparing a trusted world state", "正在准备可信世界状态"));
            }
            if (!string.IsNullOrEmpty(recovery.Reason))
            {
                // Keep diagnostics available in Read(), but do not let a large
                // exception displace the player's recovery actions off screen.
                string reason = recovery.Reason.Replace('\r', ' ').Replace('\n', ' ');
                if (reason.Length > 180) reason = reason.Substring(0, 180) + "…";
                text += MultiplayerText.Format("\nReason: {0}", "\n原因：{0}", reason);
            }
            return text;
        }
    }
}
