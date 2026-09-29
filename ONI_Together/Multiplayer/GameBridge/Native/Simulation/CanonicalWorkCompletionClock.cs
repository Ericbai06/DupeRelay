using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Owns the clock domain of StandardWorker's single pending-completion timer.
    /// The game's timestamp, duration, animation and completion state remain its own.
    /// </summary>
    internal static class CanonicalWorkCompletionClock
    {
        private sealed class Domain
        {
            internal bool Canonical;
        }

        private static readonly ConditionalWeakTable<StandardWorker, Domain> Domains = new();

        // Called exactly where StartPlayingPostAnim stamps its existing field.
        // A wait begun in single player keeps Unity time even if the session
        // gate changes later; a wait begun in the shared world keeps game time.
        internal static float Stamp(StandardWorker worker)
        {
            if (ReferenceEquals(worker, null)) throw new ArgumentNullException(nameof(worker));
            bool canonical = CanonicalSessionWindow.IsOpen;
            float now = ReadClock(canonical);
            Domains.GetValue(worker, _ => new Domain()).Canonical = canonical;
            return now;
        }

        // Work reads the domain selected when this wait began, not the current
        // session gate. Switching units while retaining the stamp is invalid.
        internal static float Read(StandardWorker worker)
        {
            if (ReferenceEquals(worker, null)) throw new ArgumentNullException(nameof(worker));
            if (!Domains.TryGetValue(worker, out Domain domain))
                throw new InvalidOperationException(
                    "Pending work completion has no clock domain. "
                    + "The paired StartPlayingPostAnim stamp must run before Work reads its timer.");
            return ReadClock(domain.Canonical);
        }

        // Read-only diagnostic access. No entry is created for an idle worker.
        internal static bool TryGetDomain(StandardWorker worker, out bool canonical)
        {
            canonical = false;
            if (ReferenceEquals(worker, null) || !Domains.TryGetValue(worker, out Domain domain))
                return false;
            canonical = domain.Canonical;
            return true;
        }

        private static float ReadClock(bool canonical)
        {
            if (!canonical) return Time.time;
            float now = CanonicalWallClock.Now;
            if (!CanonicalWallClock.IsReading(now) || float.IsInfinity(now))
                throw new InvalidOperationException(
                    "Canonical work completion requires an available game clock; "
                    + "a local clock cannot replace an in-progress canonical timer.");
            return now;
        }
    }
}
