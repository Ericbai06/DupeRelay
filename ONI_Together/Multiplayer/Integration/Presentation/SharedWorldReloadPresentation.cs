using System;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    internal static class SharedWorldReloadPresentation
    {
        internal static string Describe(SessionLoadingProgressSnapshot loading)
        {
            if (!SharedWorldReloadStatus.BlocksActions) return string.Empty;
            string stage = SharedWorldReloadStatus.WaitingForBoundary && !SharedWorldReloadStatus.Active
                ? MultiplayerText.Format("Waiting for the current simulation step to finish", "正在等待当前模拟步结束")
                : SharedWorldReloadStatus.Stage switch
                {
                    "preparing" => MultiplayerText.Format("Preparing the current world", "正在准备当前世界"),
                    "receiving" => MultiplayerText.Format("Receiving current world data", "正在接收当前世界数据"),
                    "loading" => MultiplayerText.Format("Loading the current world", "正在加载当前世界"),
                    "confirming" => MultiplayerText.Format("Verifying players' shared state", "正在校验玩家的共同状态"),
                    "paused" => MultiplayerText.Format("Synchronization is paused", "同步已暂停"),
                    _ => MultiplayerText.Format("Preparing shared synchronization", "正在准备共同同步")
                };
            string text = MultiplayerText.Format("Synchronizing current world for players\n{0}",
                "正在为所有玩家同步当前世界\n{0}", stage);
            if (SharedWorldReloadStatus.Total > 0)
                text += MultiplayerText.Format("\nPlayers ready: {0} / {1}", "\n已就绪玩家：{0} / {1}",
                    Math.Max(0, Math.Min(SharedWorldReloadStatus.Completed, SharedWorldReloadStatus.Total)),
                    SharedWorldReloadStatus.Total);
            if (!SharedWorldReloadStatus.Failed && SharedWorldReloadStatus.Active && loading != null && loading.IsActive)
                text += "\n" + SessionLoadingPresentation.Describe(loading);
            return text;
        }

        internal static string DescribeHostControlledPause(string reason)
        {
            string text = MultiplayerText.Format(
                "Recovery is paused. Waiting for the host to retry synchronization.\nYou can stay in the room or exit.",
                "恢复已暂停，等待房主重试同步。\n可留在房间等待，或退出房间。");
            if (string.IsNullOrWhiteSpace(reason)) return text;
            reason = reason.Replace('\r', ' ').Replace('\n', ' ');
            if (reason.Length > 180) reason = reason.Substring(0, 180) + "…";
            return text + MultiplayerText.Format("\nReason: {0}", "\n原因：{0}", reason);
        }
    }
}
