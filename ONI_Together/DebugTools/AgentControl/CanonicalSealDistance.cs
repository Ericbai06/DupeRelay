#if DEBUG
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace ONI_Together.DebugTools.AgentControl
{
    /// <summary>
    /// How far a canonical seal sits from the coordinate a retention budget is
    /// anchored on, and how many retained seals are nearer than it.
    /// </summary>
    /// <remarks>
    /// One definition for both budgets that spend by it -- the retained bucket
    /// snapshots and the per-navigator census rows -- because two copies of a
    /// ranking rule are two rules, and the whole point of the rule is that the
    /// two peers apply the same one. It has already gone wrong twice in the
    /// other direction: both budgets were spent on a per-process capture index,
    /// and a host that armed sampling earlier than the joiner spent them on
    /// seals the joiner never took, so every paired comparison came back
    /// populated on one side and empty on the other.
    ///
    /// The anchor is the generation's join point when it has one, because that
    /// is the seal the acceptance reading is taken at and the only coordinate
    /// both peers can name. Before a join point it is the start of the
    /// generation, which keeps the earliest seals -- the ones closest to the
    /// load that formed the order.
    /// </remarks>
    internal static class CanonicalSealDistance
    {
        internal static long Of(long anchor, long tick)
            => anchor > 0 ? (tick > anchor ? tick - anchor : anchor - tick) : tick;

        /// <summary>
        /// Where this seal sits in the canonical order a row budget is spent
        /// in, or <see cref="int.MaxValue"/> if it is not in that order at all.
        /// </summary>
        /// <remarks>
        /// The order is: the seals at or after the anchor, by ascending tick.
        /// Nothing else. That is the whole rule, and every property the budgets
        /// need follows from it.
        ///
        /// A seal *before* the anchor is not in the order. It cannot be: the
        /// anchor is the join point, and before the join point the joiner was
        /// not running this world, so there is no seal on the other peer to
        /// compare it with. Ranking it would spend a budget on a reading that
        /// can never be paired, which is what the budgets kept doing.
        ///
        /// Ascending tick, not distance from the anchor, and the two are the
        /// same thing once the pre-anchor seals are out: every remaining tick is
        /// at or after the anchor, so ordering by <c>tick - anchor</c> and
        /// ordering by <c>tick</c> are one order. Saying it as a tick order is
        /// what makes it obviously canonical -- it names the same seals on both
        /// peers because both peers seal on the same canonical ticks, and it
        /// depends on neither when a peer armed sampling nor on how many seals
        /// it has taken.
        ///
        /// That last point is the entire defect this replaces. The rank used to
        /// be counted against how many seals this process had already retained,
        /// which is a per-process quantity twice over -- a host that armed
        /// sampling before the join point had a retained set full of seals the
        /// joiner never took, and the two peers therefore ranked the same
        /// canonical tick differently and kept rows for different seals. Every
        /// paired comparison of those rows came back full on one side and empty
        /// on the other.
        ///
        /// Before there is an anchor at all (anchor 0) the order is simply
        /// ascending tick, which keeps the earliest seals -- the ones closest to
        /// the load that formed the order -- and is the behaviour these budgets
        /// had before a join point existed to anchor them.
        /// </remarks>
        internal static int RowRank(
            long anchor, long tick, IEnumerable<JToken> retained)
        {
            if (anchor > 0 && tick < anchor) return int.MaxValue;
            int before = 0;
            foreach (JToken seal in retained)
            {
                long other = (long)seal["tick"];
                // Skips the seal itself, so this answers the same question
                // whether it is asked before that seal joins the retained set
                // or after -- which is what lets one rule decide both what a
                // new capture pays for and what an already-retained one keeps.
                if (other == tick) continue;
                if (anchor > 0 && other < anchor) continue;
                if (other < tick) before++;
            }
            return before;
        }
    }
}
#endif
