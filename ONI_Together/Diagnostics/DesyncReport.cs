using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Diagnostics
{
    /// <summary>
    /// Writes one self-contained file when a desync is detected.
    /// </summary>
    /// <remarks>
    /// A desync used to leave nothing durable behind. The evidence lived in
    /// Player.log, which ONI rotates on the next launch -- one restart and a
    /// 20-minute session's data was gone -- and in an in-memory seal ring that
    /// the host kept overwriting while the joiner sat stopped, so by the time
    /// both were queried their windows no longer overlapped.
    ///
    /// This captures, at the moment of detection: the diverging tick with both
    /// digests, the local per-contributor seals around it, and the tail of the
    /// game log. That is enough to attribute a divergence to a contributor
    /// without anyone SSHing into the machine before the log rotates.
    ///
    /// Modelled on RimWorld Multiplayer's SaveableDesyncInfo, which zips the
    /// log, the mod list and a replay into its DesyncsDir for exactly this
    /// reason. This is the same idea without the replay.
    /// </remarks>
    public static class DesyncReport
    {
        private const int SealsAroundDivergence = 64;
        private const int LogTailLines = 2000;

        /// <summary>Where reports land; null if it could not be determined.</summary>
        public static string Directory { get; private set; }

        public static void BindDirectory(string persistentDataPath)
        {
            if (string.IsNullOrWhiteSpace(persistentDataPath)) return;
            Directory = Path.Combine(
                persistentDataPath, "ONI_Together", "Desyncs");
        }

        /// <summary>
        /// Never throws: a failure to write the report must not add a second
        /// failure on top of the desync that triggered it.
        /// </summary>
        public static void Write(
            long tick, string localDigest, string authoritativeDigest)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(Directory)) return;
                System.IO.Directory.CreateDirectory(Directory);
                string stamp = System.DateTime.UtcNow.ToString(
                    "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                string path = Path.Combine(
                    Directory, "desync-" + stamp + "-tick" + tick + ".txt");
                var text = new StringBuilder();
                text.Append("tick=").Append(tick).AppendLine();
                text.Append("local=").AppendLine(localDigest);
                text.Append("authoritative=").AppendLine(authoritativeDigest);
                text.Append("utc=").AppendLine(System.DateTime.UtcNow.ToString("O",
                    CultureInfo.InvariantCulture));
                text.AppendLine();
                AppendSeals(text, tick);
                AppendLogTail(text);
                File.WriteAllText(path, text.ToString());
                ProductionLog.LogWarning("[desync] report written to " + path);
            }
            catch (Exception error)
            {
                ProductionLog.LogWarning(
                    "[desync] report could not be written: "
                    + error.GetBaseException().Message);
            }
        }

        private static void AppendSeals(StringBuilder text, long tick)
        {
            // Named, because a tick number only identifies a moment within one
            // generation: numbering restarts at 1 after a rehost. The retained
            // seals all belong to one generation by construction, so stating it
            // once is enough -- and it is what tells a reader whether the seals
            // below describe the session the desync happened in.
            text.Append("--- local seals (per contributor), generation ")
                .Append(StateHashCollector.RecentSealGeneration?.ToString()
                    ?? "none")
                .AppendLine(" ---");
            IReadOnlyList<StateHashSeal> seals =
                StateHashCollector.CaptureRecentSeals();
            int written = 0;
            for (int index = seals.Count - 1; index >= 0 && written < SealsAroundDivergence; index--)
            {
                StateHashSeal seal = seals[index];
                // tick <= 0 means "no specific tick" -- a manual capture -- and
                // must not filter everything out the way a real desync tick
                // filters out the future.
                if (seal == null || (tick > 0 && seal.Tick > tick)) continue;
                text.AppendLine(seal.Describe());
                foreach (StateHashEntry entry in seal.Observations)
                    text.Append("    [observation] ").Append(entry.ContributorId)
                        .Append('=').AppendLine(entry.Digest.ToHex());
                written++;
            }
            if (written == 0) text.AppendLine("(no seals retained)");
            text.AppendLine();
        }

        private static void AppendLogTail(StringBuilder text)
        {
            text.AppendLine("--- game log tail ---");
            string logPath = ResolveLogPath();
            if (logPath == null || !File.Exists(logPath))
            {
                text.AppendLine("(game log not found)");
                return;
            }
            try
            {
                // Read shared: the game still holds this file open.
                using var stream = new FileStream(
                    logPath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                var tail = new Queue<string>(LogTailLines);
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (tail.Count == LogTailLines) tail.Dequeue();
                    tail.Enqueue(line);
                }
                foreach (string kept in tail) text.AppendLine(kept);
            }
            catch (Exception error)
            {
                text.Append("(game log unreadable: ")
                    .Append(error.GetBaseException().Message).AppendLine(")");
            }
        }

        private static string ResolveLogPath()
        {
            try
            {
                string path = UnityEngine.Application.consoleLogPath;
                return string.IsNullOrWhiteSpace(path) ? null : path;
            }
            catch (Exception) { return null; }
        }
    }
}
