using System.Globalization;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    internal static class SessionLoadingPresentation
    {
        internal static string Describe(SessionLoadingProgressSnapshot progress)
        {
            if (progress == null || !progress.IsActive) return string.Empty;
            string stage = progress.Stage switch
            {
                SessionLoadingStage.Connecting => Text("Connecting to host", "正在连接房主"),
                SessionLoadingStage.ReceivingSnapshot => Text("Receiving world data", "正在接收世界数据"),
                SessionLoadingStage.VerifyingSnapshot => Text("Verifying world data", "正在校验世界数据"),
                SessionLoadingStage.CapturingSnapshot => Text("Saving a shared join point", "正在保存共同加入点"),
                SessionLoadingStage.PreparingWorld => Text("Preparing world files", "正在准备世界文件"),
                SessionLoadingStage.LoadingWorld => Text("Loading the colony", "正在加载殖民地"),
                SessionLoadingStage.SettlingWorld => Text("Preparing the colony", "正在初始化殖民地"),
                SessionLoadingStage.RestoringState => Text("Restoring shared simulation state", "正在恢复共同模拟状态"),
                SessionLoadingStage.Synchronizing => Text("Catching up with the host", "正在追上房主进度"),
                _ => Text("Preparing multiplayer", "正在准备联机")
            };
            string result = MultiplayerText.Format("{0} · {1}s in this stage", "{0} · 当前阶段已用 {1} 秒",
                stage, ((int)progress.StageElapsedSeconds).ToString(CultureInfo.InvariantCulture));
            if (progress.CompletedBytes.HasValue && progress.TotalBytes.HasValue && progress.TotalBytes.Value > 0)
            {
                double received = progress.CompletedBytes.Value / 1048576d;
                double total = progress.TotalBytes.Value / 1048576d;
                result += MultiplayerText.Format("\nTransfer: {0:F1} / {1:F1} MiB ({2:0}%)", "\n当前传输：{0:F1} / {1:F1} MiB（{2:0}%）",
                    received, total, progress.CompletedBytes.Value * 100d / progress.TotalBytes.Value);
            }
            else if (progress.Stage == SessionLoadingStage.LoadingWorld)
                result += Text("\nThe game is loading the world; the interface may pause temporarily.",
                    "\n游戏正在加载世界，界面可能暂时停止响应。");
            return result;
        }

        private static string Text(string english, string chinese)
            => MultiplayerText.Format(english, chinese);
    }
}
