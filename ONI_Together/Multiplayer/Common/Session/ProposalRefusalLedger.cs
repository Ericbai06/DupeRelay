using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Control;

namespace ONI_Together.Multiplayer.Common.Session
{
    /// <summary>
    /// One refusal as it was observed at the origin of the action.
    /// </summary>
    public sealed class ProposalRefusalRecord
    {
        /// <summary>
        /// Monotonic within this process, so a reader can tell a refusal it has
        /// already seen from one that arrived since.
        /// </summary>
        public long Ordinal { get; }

        /// <summary>The frozen proposal registration that could not proceed.</summary>
        public string ProposalId { get; }

        /// <summary>
        /// The submitter's own key for the action it proposed. This is what
        /// ties an answer to a question: the submitter minted it, so nothing
        /// else in the process can collide with it.
        /// </summary>
        public string CausalKey { get; }

        /// <summary>The authority or local submission route's reason.</summary>
        public string Reason { get; }

        internal ProposalRefusalRecord(
            long ordinal, string proposalId, string causalKey, string reason)
        {
            Ordinal = ordinal;
            ProposalId = proposalId;
            CausalKey = causalKey;
            Reason = reason;
        }
    }

    /// <summary>
    /// The refusals of this machine's own proposals, including actions blocked
    /// locally before submission, kept where a reader outside the log can find them.
    /// </summary>
    /// <remarks>
    /// The authority's refusal already travelled home as
    /// <see cref="AuthorityProposalRefusal"/> and was written to this machine's
    /// log. A human reading Player.log could see it; nothing else could. So an
    /// automated submitter -- the agent-control bridge -- kept waiting on an
    /// execution that was never going to happen and eventually reported a
    /// timeout, which says "no answer arrived" about a question that had
    /// already been answered definitively.
    ///
    /// Under the rwmt model an Intent the authority refused has a verdict; what
    /// it lacks is an execution. Modelling that as a missing receipt makes the
    /// two indistinguishable. This is where the verdict lives so it can be read
    /// as a verdict.
    ///
    /// Process-scoped state holding session-scoped facts is this repository's
    /// recurring defect, so: the ring is bounded, and it deliberately has no
    /// teardown hook. A stale entry cannot be mistaken for a fresh one because
    /// the key a reader matches on is the submitter's causal key, which is
    /// minted per submission and never reused -- and a session that has just
    /// ended is exactly when its refusals are worth reading.
    /// </remarks>
    public static class ProposalRefusalLedger
    {
        // A reader polls for the answer to one submission, seconds after making
        // it. 64 is far more refusals than one session produces in that window,
        // and the whole ring is three small strings per entry.
        private const int Capacity = 64;
        private static readonly object Gate = new object();
        private static readonly ProposalRefusalRecord[] Records =
            new ProposalRefusalRecord[Capacity];
        private static int _next;
        private static int _count;
        private static long _ordinal;

        /// <summary>
        /// Records a refusal the authority addressed to this machine.
        /// </summary>
        /// <remarks>
        /// Only ever called for a refusal that has already been authenticated
        /// as coming from the host; this store does not re-check that, because
        /// a store that silently drops entries is worse than one that keeps
        /// what its caller vouched for.
        /// </remarks>
        public static void Record(AuthorityProposalRefusal refusal)
        {
            if (refusal == null) return;
            RecordCore(refusal.ProposalId, refusal.CausalKey, refusal.Reason);
        }

        /// <summary>
        /// Records a local route's refusal before commitment, including a
        /// temporarily unavailable transport or a world being reloaded.
        /// This is a local submission result, not an authority wire message.
        /// </summary>
        public static void RecordLocalSubmission(IntentSubmissionOutcome outcome)
        {
            if (outcome == null
                || outcome.Disposition == IntentSubmissionDisposition.Queued)
                return;
            RecordCore(outcome.ProposalId.Value, outcome.CausalKey,
                string.IsNullOrWhiteSpace(outcome.Detail)
                    ? "This action could not be submitted: " + outcome.Disposition + "."
                    : outcome.Detail);
        }

        private static void RecordCore(string proposalId, string causalKey, string reason)
        {
            lock (Gate)
            {
                _ordinal++;
                Records[_next] = new ProposalRefusalRecord(
                    _ordinal,
                    proposalId,
                    causalKey,
                    reason);
                _next = (_next + 1) % Capacity;
                if (_count < Capacity) _count++;
            }
        }

        /// <summary>
        /// Latest immutable refusal, without allocating a copy of the ring.
        /// </summary>
        public static ProposalRefusalRecord ReadLatest()
        {
            lock (Gate) return _count == 0 ? null : Records[(_next + Capacity - 1) % Capacity];
        }

        /// <summary>
        /// The retained refusals, oldest first.
        /// </summary>
        public static IReadOnlyList<ProposalRefusalRecord> CaptureRecent()
        {
            lock (Gate)
            {
                var records = new List<ProposalRefusalRecord>(_count);
                int first = _count < Capacity ? 0 : _next;
                for (int offset = 0; offset < _count; offset++)
                    records.Add(Records[(first + offset) % Capacity]);
                return records;
            }
        }
    }
}
