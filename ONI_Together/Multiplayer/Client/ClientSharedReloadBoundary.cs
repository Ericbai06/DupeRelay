using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Client
{
    internal sealed class ClientSharedReloadBoundary
    {
        internal string OperationId { get; }
        internal long Round { get; }
        internal CanonicalEpochGeneration Generation { get; }
        internal long Tick { get; }
        internal long Sequence { get; }
        internal ImmutableDigest StateHash { get; }
        internal JournalPrefixCommitment Required { get; }

        internal ClientSharedReloadBoundary(string operationId, long round,
            CanonicalEpochGeneration generation, long tick, long sequence,
            ImmutableDigest stateHash, JournalPrefixCommitment required)
        {
            if (string.IsNullOrWhiteSpace(operationId) || operationId.Length > 256)
                throw new ArgumentException("A bounded shared reload operation identity is required.", nameof(operationId));
            if (round <= 0 || tick < 0 || sequence <= 0 || generation.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(round));
            if (stateHash == null || stateHash.Equals(StateHashCadence.Unsealed))
                throw new ArgumentException("Shared reload preparation requires a sealed state hash.", nameof(stateHash));
            if (required == null || required.CanonicalGeneration != generation
                || required.LastPublishedCommandSequence != sequence)
                throw new ArgumentException("The shared reload must name its exact executed journal prefix.", nameof(required));
            OperationId = operationId;
            Round = round;
            Generation = generation;
            Tick = tick;
            Sequence = sequence;
            StateHash = stateHash;
            Required = required;
        }

        internal bool TryMatch(AppliedSimulationReceipt receipt, int pendingTickCount, out string failure)
        {
            failure = string.Empty;
            if (receipt == null || receipt.CanonicalGeneration != Generation)
                failure = "The shared reload targets another client generation.";
            else if (receipt.CompletedTick < Tick)
                return false;
            else if (receipt.CompletedTick != Tick || receipt.LastExecutedSequence != Sequence
                || !receipt.RequiredJournalCommitment.Equals(Required)
                || !receipt.StateHash.Equals(StateHash))
                failure = "The client does not match the host's prepared tick, sequence, state hash and journal prefix.";
            else if (pendingTickCount != 0)
                failure = "The prepared client still has an executing or future native tick.";
            return failure.Length == 0;
        }

        internal bool ExactlyEquals(ClientSharedReloadBoundary other)
            => other != null && OperationId == other.OperationId && Round == other.Round
                && HasSameFrontier(other);

        internal bool HasSameFrontier(ClientSharedReloadBoundary other)
            => other != null && Generation == other.Generation
                && Tick == other.Tick && Sequence == other.Sequence
                && StateHash.Equals(other.StateHash) && Required.Equals(other.Required);
    }
}
