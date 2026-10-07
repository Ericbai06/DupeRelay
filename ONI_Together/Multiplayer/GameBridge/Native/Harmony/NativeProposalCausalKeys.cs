using System;
using System.Globalization;
using System.Threading;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeProposalCausalKeys
    {
        // The proposer belongs to this loaded process, not to a transport actor,
        // peer lease or restored world. Reconnecting keeps its history; a new
        // process gets a new namespace even when the host retains the same peer.
        private static readonly NativeProposalCausalKeySource Process =
            new NativeProposalCausalKeySource(Guid.NewGuid());

        internal static string Next(ProposalRegistryId proposalId)
            => Process.Next(proposalId);
    }

    internal sealed class NativeProposalCausalKeySource
    {
        private readonly string _incarnation;
        private long _sequence;

        internal NativeProposalCausalKeySource(Guid incarnation, long initialSequence = 0)
        {
            if (incarnation == Guid.Empty)
                throw new ArgumentException("Proposer incarnation is required.", nameof(incarnation));
            if (initialSequence < 0)
                throw new ArgumentOutOfRangeException(nameof(initialSequence));
            _incarnation = incarnation.ToString("N");
            _sequence = initialSequence;
        }

        internal string Next(ProposalRegistryId proposalId)
        {
            if (proposalId == null) throw new ArgumentNullException(nameof(proposalId));
            string prefix = proposalId.Value + ":" + _incarnation + ":";
            if (prefix.Length + 19 > CanonicalWireProtocol.MaximumClientIntentCausalKeyCharacters)
                throw new ArgumentOutOfRangeException(nameof(proposalId), "Native proposal causal key exceeds the wire bound.");
            long prior;
            long next;
            do
            {
                prior = Interlocked.Read(ref _sequence);
                if (prior == long.MaxValue)
                    throw new InvalidOperationException("Native proposal causal sequence overflowed.");
                next = prior + 1;
            } while (Interlocked.CompareExchange(ref _sequence, next, prior) != prior);
            // Generate once for a new intent. Retry transports retain the
            // NativeProposal/ClientIntent and must not call this again.
            return prefix + next.ToString(CultureInfo.InvariantCulture);
        }
    }
}
