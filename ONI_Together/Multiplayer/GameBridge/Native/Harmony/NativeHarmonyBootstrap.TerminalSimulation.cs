using System;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyBootstrap
    {
        private static readonly NativeLoadedWorldTerminalBarrier TerminalWorld = new();
        private static bool _terminalPauseWarning;
        private static Exception _terminalFailure;

        internal static void StopLoadedWorldAfterTerminalFailure(Exception failure)
        {
            if (failure == null) throw new ArgumentNullException(nameof(failure));
            if (_runtime == null) return;
            Game game = Game.Instance;
            if (game == null) return;
            _terminalFailure ??= failure;
            TerminalWorld.Arm(game);
            EnsureTerminalWorldPaused();
        }

        internal static bool TerminalWorldBlocksSimulation()
            => TerminalWorld.Blocks(Game.Instance)
                || Multiplayer.Integration.Runtime.SessionRecovery.Read().Phase
                    is Multiplayer.Integration.Runtime.SessionRecoveryPhase.Scheduled
                        or Multiplayer.Integration.Runtime.SessionRecoveryPhase.Paused;

        private static void EnsureTerminalWorldPaused()
        {
            if (!TerminalWorldBlocksSimulation()) return;
            try
            {
                // Pause is a local native hold, not TogglePause's proposal.
                // Never add another hold to an already paused screen. The hard
                // tick barrier remains authoritative if UI is absent or fails.
                SpeedControlScreen screen = SpeedControlScreen.Instance;
                if (screen != null && !screen.IsPaused) screen.Pause(false);
            }
            catch (Exception error)
            {
                if (_terminalPauseWarning) return;
                _terminalPauseWarning = true;
                Diagnostics.ProductionLog.LogWarning(
                    "[terminal-world] native simulation is stopped; local pause UI failed: "
                    + error.Message);
            }
        }

        internal static void ResetTerminalWorldForNativeWorldLifecycle()
        {
            TerminalWorld.ResetWorld();
            _terminalFailure = null;
            _terminalPauseWarning = false;
        }
    }
}
