namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal static class SharedWorldReloadStatus
    {
        internal static bool WaitingForBoundary { get; set; }
        internal static bool Active { get; private set; }
        internal static bool Failed { get; private set; }
        internal static string Stage { get; private set; } = string.Empty;
        internal static int Completed { get; private set; }
        internal static int Total { get; private set; }
        internal static bool BlocksActions => WaitingForBoundary || Active;
        internal static void Report(string stage, int completed, int total)
        {
            Active = true; Failed = false; Stage = stage;
            Completed = completed; Total = total;
        }
        internal static void Fail() { Active = true; Failed = true; Stage = "paused"; }
        internal static void Clear()
        {
            WaitingForBoundary = Active = Failed = false;
            Stage = string.Empty; Completed = Total = 0;
        }
    }
}
