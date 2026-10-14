using System;
using System.Globalization;
using System.Text;

namespace ONI_Together.Diagnostics
{
    public static class GridRecoveryEvents
    {
        public static void Record(string eventName, string domain, long tick, long generation,
            string phase, string attemptId = null)
        {
            var line = new StringBuilder("[grid-recovery] {\"schema\":1,\"event\":");
            line.Append(Quote(eventName)).Append(",\"utc\":").Append(Quote(System.DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)))
                .Append(",\"domain\":").Append(Quote(domain)).Append(",\"tick\":").Append(tick.ToString(CultureInfo.InvariantCulture))
                .Append(",\"generation\":").Append(generation.ToString(CultureInfo.InvariantCulture)).Append(",\"phase\":").Append(Quote(phase));
            if (attemptId != null) line.Append(",\"attemptId\":").Append(Quote(attemptId));
            ProductionLog.Log(line.Append('}').ToString());
        }
        private static string Quote(string value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            var text = new StringBuilder("\"");
            foreach (char c in value)
            {
                if (c == '"' || c == '\\') text.Append('\\').Append(c);
                else if (c < 0x20) text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else text.Append(c);
            }
            return text.Append('"').ToString();
        }
    }
}
