namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// The one clock every wall-clock gate in the simulation is rewritten to
    /// read.
    /// </summary>
    /// <remarks>
    /// `GameClock.Instance.GetTime()` is already what this repo treats as
    /// canonical time -- see the sunlight handling in
    /// NativeHarmonyBootstrap.SimEveryTick -- and it earns that three times
    /// over, each of which was checked against the installed assembly before
    /// anything here was written:
    ///
    /// - It only advances from the simulation. `GetTime()` is
    ///   `timeSinceStartOfCycle + cycle * 600`, and the single writer of both
    ///   is `AddTime`, whose only reachable caller is `GameClock.Sim33ms`.
    ///   (`SetTime` also calls it and has zero callers in either game
    ///   assembly. `Render1000ms` touches `timePlayed`, `LateUpdate` touches
    ///   `frame`; neither is in `GetTime`.) So a peer that draws twice as fast
    ///   does not read a larger number.
    /// - It survives the join. Both backing fields carry `[Serialize]`, so a
    ///   joiner that loads the host's snapshot resumes on the host's clock
    ///   rather than on its own process uptime -- which is exactly what
    ///   `Time.time` and `Time.timeSinceLevelLoad` do not do.
    /// - It keeps every authored threshold meaning what its author meant. At
    ///   1x, one simulated second is one real second, so `minimumTimeBeforePooping
    ///   = 10f` is still ten seconds. At 3x it is ten *simulated* seconds,
    ///   which is the direction that makes the game speed control affect the
    ///   colony rather than the frame rate.
    ///
    /// When there is no clock this returns <see cref="Unavailable"/> and never
    /// <c>Time.time</c>. That is the whole reason this type exists rather than
    /// a one-line lambda at each call site. `GameClock.Instance` is null for
    /// the length of a world load -- measured at 13.5 s on this rig -- and the
    /// failure it invites is silent and permanent: a writer stamps a field in
    /// wall-clock units inside that window, a reader subtracts it from a
    /// game-clock reading minutes later, and the difference is a number nobody
    /// will ever recognise as wrong. Falling back to `Time.time` would make
    /// that mix *look* fine. A sentinel makes it impossible: every stamp taken
    /// without a clock is recognisable as one afterwards, because
    /// <see cref="IsReading"/> is false for it.
    ///
    /// The sentinel is negative infinity rather than NaN on purpose. NaN
    /// poisons irreversibly -- a field stamped NaN yields NaN from every later
    /// subtraction even once the clock is back, so a single unlucky load would
    /// latch an entity's timer off for the rest of the session. Negative
    /// infinity cannot be mistaken for a reading either (`GetTime()` is
    /// non-negative by construction: `timeSinceStartOfCycle` starts at 50 and
    /// wraps by subtracting 600 only once it reaches 600, and `cycle` only
    /// counts up), but it is ordered, so every comparison against it stays
    /// total and gives both peers the same answer.
    ///
    /// Deliberately not gated on <see cref="CanonicalSessionWindow"/>, unlike
    /// the flop and falling-water visibility reads. Those answer a question;
    /// this one stamps values that outlive the answer. A gate would let a
    /// field be written in one unit and read in the other across the instant a
    /// session opened, which is the same silent mixing the sentinel exists to
    /// prevent -- and single player pays nothing, since at 1x the two clocks
    /// advance at the same rate.
    /// </remarks>
    internal static class CanonicalWallClock
    {
        /// <summary>
        /// What <see cref="Now"/> answers when there is no canonical clock.
        /// </summary>
        internal const float Unavailable = float.NegativeInfinity;

        internal static float Now
        {
            get
            {
                GameClock clock = GameClock.Instance;
                // Unity's own null comparison, not a reference test: this is a
                // KMonoBehaviour, and a destroyed one compares equal to null
                // while its managed reference is still non-null.
                return clock == null ? Unavailable : clock.GetTime();
            }
        }

        /// <summary>
        /// Whether a stored value came from a real clock rather than from
        /// <see cref="Unavailable"/>.
        /// </summary>
        internal static bool IsReading(float sample) => sample >= 0f;
    }
}
