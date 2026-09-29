using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Runs one presentation method with the canonical draw stream borrowed and
    /// handed back exactly as it was.
    /// </summary>
    /// <remarks>
    /// Unity random state is shared by gameplay and presentation. Audio may
    /// depend on viewport audibility and wall time; splash sprites depend on
    /// local throttling; mouth and blink timers depend on rendered animation
    /// completion. Deferred FX can also execute inside a native-frame callback.
    /// These methods retain their original results but must return the borrowed
    /// state before later canonical gameplay draws execute.
    ///
    /// The sub-step entry is used for effects driven there. The explicit
    /// canonical-tick entry also covers callbacks before the first sub-step.
    /// Ordinary rendering outside either window keeps the game's original RNG
    /// behavior. The stack supports nested audio/FX calls; each finalizer restores
    /// only an entry it actually acquired, including exceptional exits.
    /// </remarks>
    internal static class CanonicalPresentationDrawBracket
    {
        /// <summary>
        /// How deep the bracket will nest before it declines to enter.
        /// </summary>
        private const int MaxDepth = 8;

        private static readonly Random.State[] Saved = new Random.State[MaxDepth];
        private static int _depth;

        /// <summary>
        /// True while a bracketed presentation method is running.
        /// </summary>
        /// <remarks>
        /// Read by <see cref="CanonicalDrawCount"/>, which must not count a
        /// draw the exit is about to rewind: such a draw leaves the window's
        /// closing state untouched, so counting it would report a count
        /// difference with no state difference behind it.
        /// </remarks>
        internal static bool IsBracketed => _depth > 0;

        /// <summary>
        /// Borrows the canonical stream, or says it did not.
        /// </summary>
        /// <returns>
        /// True when the caller must hand the stream back through
        /// <see cref="Exit"/>. False outside a canonical sub-step, where the
        /// game's own stream is in force and must not be touched at all.
        /// </returns>
        internal static bool TryEnter()
            => TryEnterForCanonicalTick(CanonicalSubStepWindow.IsDriving);

        // Native frame callbacks run under a canonical lease before the first
        // sub-step driver. They need the same isolation without marking the
        // loading screen or ordinary render work as canonical execution.
        internal static bool TryEnterForCanonicalTick(bool executingCanonicalTick)
        {
            if (!executingCanonicalTick) return false;
            if (_depth >= MaxDepth) return false;
            Saved[_depth++] = Random.state;
            return true;
        }

        /// <summary>
        /// Hands the stream back, leaving it exactly where the original found
        /// it.
        /// </summary>
        internal static void Exit(bool entered)
        {
            if (!entered) return;
            Random.state = Saved[--_depth];
        }

        /// <summary>
        /// Drops any depth a throwing bracket could have left behind.
        /// </summary>
        /// <remarks>
        /// Called on world spawn, beside the other canonical per-world resets.
        /// The install pairs every prefix with a Harmony finalizer, so the
        /// depth cannot leak through an exception in the bracketed method; this
        /// exists for the case the finalizer itself never ran, which is a torn
        /// install rather than a throw, and for the same reason the neighbours
        /// have one -- a process-wide static holding session-scoped state is
        /// this repository's recurring defect and every one of them is reset on
        /// the same boundary.
        /// </remarks>
        internal static void Reset() => _depth = 0;
    }
}
