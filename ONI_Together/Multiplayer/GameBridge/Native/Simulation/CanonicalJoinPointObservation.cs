namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// The canonical tick of the last join point this peer executed or
    /// accepted.
    /// </summary>
    /// <remarks>
    /// Read by the seal probe so two peers' logs can be aligned on "the first
    /// paired seal <em>after</em> the join point", which is the alignment the
    /// whole acceptance reading depends on: dwell has to come back exactly
    /// equal, and without a marker there is no way to say which seal is the
    /// first one that should be. It is also the anchor every canonical
    /// retention budget ranks its window from, which is why "accepted" and not
    /// "reloaded" is the condition: a peer that accepted a join point and had
    /// nothing to reload is still a peer standing at that tick, and a peer that
    /// ranks from 0 while the other ranks from the join point makes every
    /// paired comparison compare two different windows.
    ///
    /// Three appearances of one defect, all of them "written from too few
    /// places": a per-process snapshot count, a NoteExecuted with exactly one
    /// caller so the host read 0, and a client accept path that skipped it.
    /// The two writers now sit above every accepting branch on their own side --
    /// the host's at the completion of the join-point tick, the client's above
    /// its three accepts -- and both are pinned, textually by
    /// CanonicalJoinPointCutStageContractTests and by driving every accepting
    /// path in ClientCanonicalControlSinkContractTests, which reads the anchor
    /// back and fails on 0.
    ///
    /// Keyed by canonical generation rather than reset on a boundary, which is
    /// what makes a process static safe here. A join point has to survive the
    /// world spawn it causes -- resetting at Game.OnSpawn would erase the mark
    /// the moment it became useful -- and it has to not survive into the next
    /// session, which is the recurring defect in this repository. A generation
    /// answers both: the seal carries its own, and a mark from another one is
    /// simply not this session's.
    /// </remarks>
    internal static class CanonicalJoinPointObservation
    {
        private static readonly object Gate = new object();
        private static long _canonicalGeneration;
        private static long _tick;

        internal static void NoteExecuted(long canonicalGeneration, long tick)
        {
            if (canonicalGeneration <= 0 || tick <= 0) return;
            lock (Gate)
            {
                // Never backwards inside one generation: a replayed frame must
                // not move the mark behind a join point already executed.
                if (canonicalGeneration < _canonicalGeneration
                    || (canonicalGeneration == _canonicalGeneration
                        && tick <= _tick))
                    return;
                _canonicalGeneration = canonicalGeneration;
                _tick = tick;
            }
        }

        /// <summary>
        /// The last join-point tick of this generation, or 0.
        /// </summary>
        internal static long ExecutedTick(long canonicalGeneration)
        {
            lock (Gate)
                return _canonicalGeneration == canonicalGeneration ? _tick : 0L;
        }

        internal static void Reset()
        {
            lock (Gate)
            {
                _canonicalGeneration = 0;
                _tick = 0;
            }
        }
    }
}
