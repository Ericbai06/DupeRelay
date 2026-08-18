using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Syncing
{
    /// <summary>
    /// Which ticks carry a real state hash.
    /// </summary>
    /// <remarks>
    /// Every peer computed a full eight-contributor hash on every tick, about
    /// 2ms of a tick that had roughly 26 to spend at three times speed -- the
    /// second largest cost on the client after the native step itself.
    ///
    /// RimWorld Multiplayer does not do this. It accumulates random state in
    /// memory as the tick runs and compares opinions once every thirty ticks,
    /// which is the trade this makes too: a divergence is caught within thirty
    /// ticks instead of one, and twenty-nine ticks in thirty cost nothing.
    ///
    /// Both peers must answer this identically or their tick completion frames
    /// differ and the journal's prefix digest diverges, so the rule is a pure
    /// function of the tick number and lives in exactly one place.
    /// </remarks>
    public static class StateHashCadence
    {
        /// <summary>Matches RimWorld Multiplayer's TickPatch.Timer % 30.</summary>
        public const long SealEveryTicks = 30;

        /// <summary>
        /// The digest a tick carries when it is not a sealing tick. Thirty-two
        /// zero bytes: a real SHA-256 of the world is never this, so a sealed
        /// tick can never be mistaken for an unsealed one.
        /// </summary>
        public static ImmutableDigest Unsealed { get; }
            = new ImmutableDigest(new byte[ImmutableDigest.Sha256Length]);

        /// <summary>
        /// Whether this tick's completion carries a real hash. Tick zero seals,
        /// so a session is compared from its first completed tick rather than
        /// running thirty ticks unchecked out of the gate.
        /// </summary>
        public static bool ShouldSeal(long tick)
            => tick >= 0 && tick % SealEveryTicks == 0;
    }
}
