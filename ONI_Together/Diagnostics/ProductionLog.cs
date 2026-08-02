using PeterHan.PLib.Core;

namespace ONI_Together.Diagnostics
{
    public static class ProductionLog
    {
        private const string Prefix = "[ONI_Together] ";

        public static void Log(string message)
            => PUtil.LogDebug(Prefix + message);

        public static void LogWarning(string message)
            => PUtil.LogWarning(Prefix + message);

        public static void LogError(string message)
            => PUtil.LogError(Prefix + message);

        public static void LogSuccess(string message)
            => PUtil.LogDebug(Prefix + message);
    }
}
