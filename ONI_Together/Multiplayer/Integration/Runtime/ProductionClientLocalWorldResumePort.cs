using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Client;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    /// <summary>
    /// Takes the joiner's world off the pause every ONI world spawn leaves it
    /// in, so its simulation loop starts receiving ticks.
    /// </summary>
    internal sealed class ProductionClientLocalWorldResumePort
        : IClientLocalWorldResumePort
    {
        public void ResumeAfterJoin()
        {
            SpeedControlScreen screen = SpeedControlScreen.Instance;
            if (screen == null)
            {
                ProductionLog.LogWarning(
                    "[client-resume] no speed control is present, so the joined"
                    + " world stays paused and will not advance.");
                return;
            }
            if (!screen.IsPaused)
                return;
            screen.Unpause(false);
            ProductionLog.Log(
                "[client-resume] the joined world was resumed.");
        }
    }
}
