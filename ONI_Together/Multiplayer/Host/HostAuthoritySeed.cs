using System;
using System.IO;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Host
{
    public sealed class HostAuthoritySeed
    {
        public CanonicalSnapshot Snapshot { get; }
        public HostAuthorityPosition Position { get; }
        public JournalPrefixCommitment JournalPrefix { get; }
        public HostAuthorityReplaySeed Replay { get; }
        public IReadOnlyList<HostPeerAuthorityLeaseSeed> AuthorityLeases
            => Replay.AuthorityLeases;
        public CanonicalTailRestoreState PostCutTail => Replay.PostCutTail;
        public IReadOnlyList<CausalCommitmentSeed> CausalCommitments
            => Replay.CausalCommitments;
        public int NativeAuthorityOrdinal => Replay.NativeAuthorityOrdinal;
        public HostSchedulerRestoreState Scheduler => Replay.Scheduler;
        public HostCutCoordinatorRestoreState Cut => Replay.Cut;
        public IReadOnlyList<ONIScheduledCommand> PendingCommands => Replay.PendingCommands;

        public HostAuthoritySeed(
            CanonicalSnapshot snapshot,
            HostAuthorityPosition position,
            JournalPrefixCommitment journalPrefix,
            HostAuthorityReplaySeed replay)
        {
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            Position = position ?? throw new ArgumentNullException(nameof(position));
            JournalPrefix = journalPrefix ?? throw new ArgumentNullException(nameof(journalPrefix));
            Replay = replay ?? throw new ArgumentNullException(nameof(replay));
            replay.ValidateAgainst(
                snapshot.Manifest.PrefixAnchor,
                position,
                journalPrefix);
            ValidateSnapshotBinding(
                snapshot,
                position,
                journalPrefix,
                replay.PostCutTail);
        }

        internal bool CausallyCovers(
            JournalPrefixCommitment commitment)
            => CausallyCovers(Replay.PostCutTail, JournalPrefix, commitment);

        private static void ValidateSnapshotBinding(
            CanonicalSnapshot snapshot,
            HostAuthorityPosition position,
            JournalPrefixCommitment journalPrefix,
            CanonicalTailRestoreState postCutTail)
        {
            CommandPrefixAnchor anchor = snapshot.Manifest.PrefixAnchor;
            JournalPrefixCommitment receiptPrefix =
                position.HostAppliedReceipt.RequiredJournalCommitment;
            if (anchor.CanonicalGeneration != position.CanonicalGeneration
                || journalPrefix.CanonicalGeneration != position.CanonicalGeneration
                || position.CurrentTick < anchor.CutTick
                || position.LastExecutedSequence < anchor.CutSequence
                || journalPrefix.FrameOrdinal < anchor.MarkerOrdinal
                || journalPrefix.LastPublishedCommandSequence < position.LastExecutedSequence
                || receiptPrefix.CanonicalGeneration != position.CanonicalGeneration
                || receiptPrefix.FrameOrdinal < anchor.MarkerOrdinal
                || receiptPrefix.FrameOrdinal > journalPrefix.FrameOrdinal
                || receiptPrefix.LastPublishedCommandSequence < position.LastExecutedSequence
                || receiptPrefix.LastPublishedCommandSequence
                    > journalPrefix.LastPublishedCommandSequence
                || !CausallyCovers(
                    postCutTail,
                    journalPrefix,
                    receiptPrefix))
                throw new ArgumentException(
                    "Authority seed frontiers do not cover the exact canonical snapshot.",
                    nameof(snapshot));
        }

        private static bool CausallyCovers(
            CanonicalTailRestoreState tail,
            JournalPrefixCommitment head,
            JournalPrefixCommitment candidate)
        {
            if (tail == null || head == null || candidate == null
                || tail.Anchor.CanonicalGeneration != head.CanonicalGeneration
                || candidate.CanonicalGeneration != head.CanonicalGeneration)
                return false;
            try
            {
                JournalPrefixCommitment current = tail.Anchor.PrefixCommitment;
                bool found = current.Equals(candidate);
                for (int index = 0; index < tail.ExactEnvelopeBytes.Count; index++)
                {
                    if (!TryDecodeEnvelope(
                            tail.ExactEnvelopeBytes[index],
                            out CanonicalAuthorityEnvelope envelope)
                        || !envelope.PriorJournalCommitment.Equals(current))
                        return false;
                    current = JournalCommitmentCodec.Append(
                        current,
                        envelope.Identity,
                        envelope.Body,
                        envelope.LastPublishedCommandSequence);
                    found |= current.Equals(candidate);
                }
                return found && current.Equals(head);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryDecodeEnvelope(
            ImmutablePayload bytes,
            out CanonicalAuthorityEnvelope envelope)
        {
            envelope = null;
            if (bytes == null || bytes.Length == 0) return false;
            try
            {
                int schemaVersion;
                using (var stream = new MemoryStream(bytes.ToArray(), false))
                using (var reader = new BinaryReader(stream))
                {
                    reader.ReadUInt32();
                    reader.ReadInt32();
                    schemaVersion = reader.ReadInt32();
                }
                if (schemaVersion <= 0) return false;
                var codec = new AuthorityFrameEnvelopeCodec(
                    schemaVersion,
                    bytes.Length);
                string failure;
                return codec.TryDecode(bytes, out envelope, out failure);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
