using System;
using System.Reflection;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    // Only the three verified OxygenBreather.hasAirTimer call sites use these
    // helpers. Other gameplay and UI Timer instances retain their native clock.
    internal static class CanonicalOxygenAirTimer
    {
        private static readonly FieldInfo StartTime = Field("startTime", typeof(float));
        private static readonly FieldInfo IsStarted = Field("isStarted", typeof(bool));

        internal static void Start(global::Timer timer)
        {
            if (timer == null) throw new ArgumentNullException(nameof(timer));
            if ((bool)IsStarted.GetValue(timer)) return;
            StartTime.SetValue(timer, ReadClock());
            IsStarted.SetValue(timer, true);
        }

        internal static bool TryStop(global::Timer timer, float elapsed_time)
        {
            if (timer == null) throw new ArgumentNullException(nameof(timer));
            if (!(bool)IsStarted.GetValue(timer)) return false;
            float now = ReadClock();
            if (!CanonicalWallClock.IsReading(now)) return false;
            float stamp = (float)StartTime.GetValue(timer);
            if (!float.IsNegativeInfinity(stamp) && (float.IsNaN(stamp) || float.IsInfinity(stamp) || stamp < 0f))
                throw new InvalidOperationException("Oxygen air timer has an invalid game-clock stamp.");
            if (float.IsNegativeInfinity(stamp) || stamp > now)
            {
                // A writer ran without a clock, or the world clock rewound. Begin the full
                // native delay at the first valid reading, without mixing units.
                StartTime.SetValue(timer, now);
                return false;
            }
            if (!(now - stamp >= elapsed_time)) return false;
            Stop(timer);
            return true;
        }

        internal static void Stop(global::Timer timer)
        {
            if (timer == null) throw new ArgumentNullException(nameof(timer));
            // Native Stop changes only isStarted and retains startTime.
            timer.Stop();
        }

        private static float ReadClock()
        {
            float now = CanonicalWallClock.Now;
            if (float.IsNegativeInfinity(now)) return CanonicalWallClock.Unavailable;
            if (float.IsNaN(now) || float.IsInfinity(now) || now < 0f)
                throw new InvalidOperationException("Oxygen air timer requires a finite non-negative GameClock.");
            return now;
        }

        private static FieldInfo Field(string name, Type type)
        {
            FieldInfo field = typeof(global::Timer).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
            if (field == null || field.FieldType != type || !field.IsPrivate)
                throw new InvalidOperationException("Native OxygenBreather Timer field ABI changed: " + name);
            return field;
        }
    }
}
