namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// How many countable UnityEngine.Random draws the canonical sub-step
    /// currently running has taken.
    /// </summary>
    /// <remarks>
    /// The per-window observation already seals the state the generator was
    /// left in, and that number differs for exactly two reasons: the two peers
    /// took a different *number* of draws, or they took the same number of
    /// draws of different *kinds* -- each Random entry point advances the
    /// xorshift state by its own amount, so `Range(0, 3)` and `value` leave
    /// different states from the same seed. Those two point at different
    /// causes. A count difference means the peers ran different code; a kind
    /// difference means the same code took a different branch. The closing
    /// state alone cannot tell them apart, and this is the missing half.
    ///
    /// **What it can and cannot count, verified against the installed
    /// UnityEngine.CoreModule.** Only two of `UnityEngine.Random`'s entry
    /// points have managed IL bodies and are therefore patchable at all:
    /// `Range(int, int)`, whose body calls the extern `RandomRangeInt`, and the
    /// `insideUnitCircle` getter, whose body calls the extern
    /// `GetRandomUnitCircle`. `Random.value` and `Range(float, float)` are
    /// `MethodImplOptions.InternalCall` with no body; Harmony has no IL to
    /// rewrite and `NativeAbiTargetFact` refuses them as
    /// "native-or-internal-call". Measured over the two game assemblies, the
    /// game calls exactly four Random entry points -- `Range(int,int)` at 203
    /// call sites, `Range(float,float)` at 115, `value` at 56 and
    /// `insideUnitCircle` at 2 -- so this counts 205 of 376 call sites and
    /// **cannot** see the other 171.
    ///
    /// That asymmetry is what the reader has to hold on to, so state it as a
    /// rule: a count that *differs* is proof the peers ran different code; a
    /// count that *matches* while the window's state digest differs proves
    /// nothing on its own, because the difference may be a kind difference or
    /// may be in the uncountable 45%. Closing that gap needs either a
    /// transpiler over every call site of the two extern entry points -- many
    /// of which sit on generic declaring types this project cannot patch -- or
    /// stepping the generator to recover the true draw count, which depends on
    /// undocumented engine internals. Neither is done here.
    ///
    /// Cost: one static bool test per counted call, and an increment past it.
    /// Counting is gated on <see cref="CanonicalSubStepWindow"/>, so a rendered
    /// frame pays the Harmony prefix and the bool and nothing else, which is
    /// the same shape as the presentation-draw bracket and deliberately not the
    /// per-frame whole-scene scan that cost this project 33 fps. The work
    /// inside a sub-step lands in the `nativeSim` phase RuntimeTelemetry
    /// already reports per tick, beside the per-frame `gameUpdate` figure; if
    /// counting ever mattered it would show as nativeSim rising while
    /// gameUpdate held. No counter is added for it.
    /// </remarks>
    internal static class CanonicalDrawCount
    {
        private static int _drawn;

        /// <summary>
        /// Records one countable draw, if it is one the simulation will keep.
        /// </summary>
        /// <remarks>
        /// Draws taken inside <see cref="CanonicalPresentationDrawBracket"/>
        /// are deliberately not counted. The bracket rewinds the generator
        /// afterwards, so those draws leave the window's closing state exactly
        /// as they found it; counting them would produce a count that differed
        /// while the state matched, which reads as the one conclusion this
        /// observation exists to support and would be false.
        /// </remarks>
        internal static void Note()
        {
            if (!CanonicalSubStepWindow.IsDriving) return;
            if (CanonicalPresentationDrawBracket.IsBracketed) return;
            _drawn++;
        }

        /// <summary>
        /// The count since the last take, and zero from here.
        /// </summary>
        /// <remarks>
        /// Taken unconditionally by the window observer, including when the
        /// window it belongs to is past the recorded maximum, so a saturated
        /// tick does not carry a previous window's draws into the next one.
        /// </remarks>
        internal static int Take()
        {
            int drawn = _drawn;
            _drawn = 0;
            return drawn;
        }

        /// <summary>
        /// Drops a partial window on a world spawn, beside the other canonical
        /// per-world resets.
        /// </summary>
        internal static void Reset() => _drawn = 0;
    }
}
