using Newtonsoft.Json.Linq;

namespace OniAgentMcp
{
    public static partial class GameOperations
    {
        private static JObject SpeedState()
        {
            var screen = SpeedControlScreen.Instance;
            if (screen == null) throw new BridgeException("unavailable", "Speed control is unavailable.");
            JObject shared = NativeGameplayPauseDispatch.ReadState();
            return shared ?? new JObject { ["paused"] = screen.IsPaused, ["nativePaused"] = screen.IsPaused,
                ["canonicalPaused"] = null, ["speed"] = screen.GetSpeed() + 1 };
        }

        private static JObject Pause(JObject args)
        {
            if (args["paused"] == null) throw new BridgeException("invalid_argument", "paused is required.");
            bool requested = Bool(args, "paused", true);
            var screen = SpeedControlScreen.Instance;
            if (screen == null) throw new BridgeException("unavailable", "Speed control is unavailable.");
            JObject shared = NativeGameplayPauseDispatch.Request(requested);
            if (shared != null) return shared;
            if (screen.IsPaused != requested) screen.TogglePause(false);
            JObject result = SpeedState();
            result["requestedPaused"] = requested;
            result["requestSatisfied"] = screen.IsPaused == requested;
            result["pending"] = false;
            result["dispatchStatus"] = "native_singleplayer";
            if (!requested && screen.IsPaused) result["reason"] = "Another game screen or system still holds a pause. Close the screen before unpausing.";
            return result;
        }
    }
}
