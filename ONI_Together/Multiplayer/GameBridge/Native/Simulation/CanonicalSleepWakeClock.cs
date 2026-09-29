using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Keeps Sleepable's short wake-up delay in the clock domain that stamped it.
    /// </summary>
    internal static class CanonicalSleepWakeClock
    {
        private sealed class Domain
        {
            internal bool Canonical;
            internal bool Armed;
        }

        private static readonly ConditionalWeakTable<Sleepable, Domain> Domains = new();
        private static readonly FieldInfo WakeTime = typeof(Sleepable).GetField(
            "wakeTime", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(Sleepable).FullName, "wakeTime");

        /// <summary>
        /// Replaces the game's Time.time read when it stamps its randomized
        /// wake-up deadline. A timer started in single player keeps Unity time;
        /// a multiplayer timer uses the saved GameClock domain.
        /// </summary>
        internal static float Stamp(Sleepable sleepable)
        {
            if (ReferenceEquals(sleepable, null))
                throw new ArgumentNullException(nameof(sleepable));

            bool canonical = CanonicalSessionWindow.IsOpen;
            Domain domain = Domains.GetValue(sleepable, _ => new Domain());
            domain.Canonical = canonical;
            if (!canonical)
            {
                domain.Armed = true;
                return Time.time;
            }

            float now = ReadCanonicalClock();
            domain.Armed = CanonicalWallClock.IsReading(now);
            // On a world-load boundary the GameClock can be unavailable. Zero
            // lets the game's existing Random.value form the relative delay;
            // Read arms that delay from the first later canonical clock sample.
            return domain.Armed ? now : 0f;
        }

        /// <summary>
        /// Replaces the game's Time.time read while waiting for the stamped
        /// deadline. The stamp's domain survives a session edge.
        /// </summary>
        internal static float Read(Sleepable sleepable)
        {
            if (ReferenceEquals(sleepable, null))
                throw new ArgumentNullException(nameof(sleepable));
            if (!Domains.TryGetValue(sleepable, out Domain domain))
                throw new InvalidOperationException(
                    "Sleepable wake timer has no clock domain. Its deadline must be stamped before it is read.");
            if (!domain.Canonical) return Time.time;

            float now = ReadCanonicalClock();
            if (!CanonicalWallClock.IsReading(now)) return CanonicalWallClock.Unavailable;
            if (!domain.Armed)
            {
                float relativeDelay = (float)WakeTime.GetValue(sleepable);
                if (!IsFinite(relativeDelay) || relativeDelay < 0f)
                    throw new InvalidOperationException(
                        "An unarmed Sleepable wake timer does not contain its relative delay.");
                WakeTime.SetValue(sleepable, now + relativeDelay);
                domain.Armed = true;
            }
            return now;
        }

        private static float ReadCanonicalClock()
        {
            float now = CanonicalWallClock.Now;
            if (float.IsNegativeInfinity(now)) return CanonicalWallClock.Unavailable;
            if (!IsFinite(now) || now < 0f)
                throw new InvalidOperationException(
                    "Sleepable wake timers require a finite, non-negative GameClock reading.");
            return now;
        }

        private static bool IsFinite(float value)
            => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
