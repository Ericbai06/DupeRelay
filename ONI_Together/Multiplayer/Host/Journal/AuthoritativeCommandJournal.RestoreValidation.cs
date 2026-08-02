using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.Multiplayer.Host.Journal
{
    internal sealed partial class AuthoritativeCommandJournal
    {
        private void ValidateRestoredCutState(
            IReadOnlyList<AuthorityFrameSubmission> tail,
            HostSchedulerRestoreState scheduler,
            HostCutCoordinatorRestoreState cut,
            HostAuthorityPosition position)
        {
            if (tail == null || scheduler == null || cut == null || position == null
                || _tailAnchor == null
                || !cut.Plan.IsPresent
                || !cut.Plan.PrefixAnchor.Equals(_tailAnchor)
                || !_initialCommitment.Equals(_tailAnchor.PrefixCommitment))
                Fail("Persisted CUT state is incomplete.");
            switch (cut.Stage.State)
            {
                case CanonicalCutState.Published:
                    ValidatePublishedCutState(tail, scheduler, cut, position);
                    return;
                case CanonicalCutState.RestoreScheduled:
                    ValidateRestoreScheduledState(tail, scheduler, cut, position);
                    return;
                case CanonicalCutState.Live:
                    ValidateLiveCutState(tail, scheduler, cut);
                    return;
                default:
                    Fail("Persisted CUT state cannot carry a published snapshot.");
                    return;
            }
        }

        private static void ValidatePublishedCutState(
            IReadOnlyList<AuthorityFrameSubmission> tail,
            HostSchedulerRestoreState scheduler,
            HostCutCoordinatorRestoreState cut,
            HostAuthorityPosition position)
        {
            CanonicalCutIdentity identity = cut.Plan.CutIdentity;
            int completionIndex = CutCompletionIndex(tail, cut.Plan.PrefixAnchor);
            if (completionIndex < 0 || tail.Count != completionIndex + 1
                || scheduler.PendingCommands.Count != 0
                || scheduler.AdmissionFloor != checked(identity.CutTick + 1)
                || position.CurrentTick != identity.CutTick
                || position.LastExecutedSequence != identity.CutSequence
                || !MatchesCutTransition(
                    tail, completionIndex, identity, cut.Plan.PrefixAnchor)
                || !CompletionMatchesReceipt(
                    tail[completionIndex].TickCompletion,
                    position.HostAppliedReceipt))
            {
                Fail("Published CUT state lacks its exact completed CUT frontier.");
            }
        }

        private static void ValidateRestoreScheduledState(
            IReadOnlyList<AuthorityFrameSubmission> tail,
            HostSchedulerRestoreState scheduler,
            HostCutCoordinatorRestoreState cut,
            HostAuthorityPosition position)
        {
            CanonicalCutIdentity identity = cut.Plan.CutIdentity;
            int completionIndex = CutCompletionIndex(tail, cut.Plan.PrefixAnchor);
            int restoreIndex = completionIndex + 1;
            if (completionIndex < 0 || tail.Count != restoreIndex + 1
                || scheduler.PendingCommands.Count != 1
                || scheduler.AdmissionFloor != checked(identity.CutTick + 2)
                || position.CurrentTick != identity.CutTick
                || position.LastExecutedSequence != identity.CutSequence
                || !MatchesCutTransition(
                    tail, completionIndex, identity, cut.Plan.PrefixAnchor)
                || !CompletionMatchesReceipt(
                    tail[completionIndex].TickCompletion,
                    position.HostAppliedReceipt)
                || !MatchesRestoreCommand(tail[restoreIndex].Command, cut)
                || !MatchesRestoreCommand(scheduler.PendingCommands[0], cut))
            {
                Fail("RESTORE-scheduled state lacks its exact pending RESTORE command.");
            }
        }

        private static void ValidateLiveCutState(
            IReadOnlyList<AuthorityFrameSubmission> tail,
            HostSchedulerRestoreState scheduler,
            HostCutCoordinatorRestoreState cut)
        {
            CanonicalCutIdentity identity = cut.Plan.CutIdentity;
            int completionIndex = CutCompletionIndex(tail, cut.Plan.PrefixAnchor);
            int restoreIndex = completionIndex + 1;
            int restoreStartIndex = restoreIndex + 1;
            int restoreCompletionIndex = restoreStartIndex + 1;
            if (completionIndex < 0 || tail.Count < restoreCompletionIndex + 1
                || scheduler.AdmissionFloor != checked(identity.CutTick + 2)
                || !MatchesCutTransition(
                    tail, completionIndex, identity, cut.Plan.PrefixAnchor)
                || !MatchesRestoreCommand(tail[restoreIndex].Command, cut)
                || !MatchesRestoreStart(
                    tail[restoreStartIndex],
                    cut.Executions.RestoreExecution)
                || !MatchesRestoreCompletion(
                    tail[restoreCompletionIndex],
                    tail[restoreStartIndex],
                    cut.Executions.RestoreExecution))
            {
                Fail("Live CUT state lacks its exact completed RESTORE transition.");
            }
        }

        private static int CutCompletionIndex(
            IReadOnlyList<AuthorityFrameSubmission> tail,
            CommandPrefixAnchor anchor)
        {
            if (tail.Count == 0) return -1;
            return MatchesAnchoredCutCompletion(tail[0], anchor) ? 0 : 1;
        }

        private static bool MatchesCutTransition(
            IReadOnlyList<AuthorityFrameSubmission> tail,
            int completionIndex,
            CanonicalCutIdentity cut,
            CommandPrefixAnchor anchor)
        {
            if (completionIndex == 0)
                return MatchesAnchoredCutCompletion(tail[0], anchor);
            return tail.Count > 1
                && MatchesCutStart(tail[0], cut)
                && MatchesCutCompletion(tail[1], tail[0], cut);
        }

        private static bool MatchesAnchoredCutCompletion(
            AuthorityFrameSubmission submission,
            CommandPrefixAnchor anchor)
            => submission != null
                && anchor != null
                && submission.TickCompletion != null
                && submission.TickCompletion.CanonicalGeneration
                    == anchor.CanonicalGeneration
                && submission.TickCompletion.Tick == anchor.CutTick
                && submission.TickCompletion.LastExecutedSequence
                    == anchor.CutSequence
                && submission.TickCompletion.RequiredJournalCommitment.Equals(
                    anchor.PrefixCommitment)
                && submission.Frame.Commitment.LastPublishedCommandSequence
                    == anchor.CutSequence;

        private static bool MatchesCutStart(
            AuthorityFrameSubmission submission,
            CanonicalCutIdentity cut)
            => submission != null
                && submission.TickStart != null
                && submission.TickStart.CanonicalGeneration
                    == cut.CanonicalGeneration
                && submission.TickStart.Tick == cut.CutTick
                && submission.TickStart.ExecutableThroughSequence == cut.CutSequence
                && submission.Frame.Commitment.LastPublishedCommandSequence
                    == cut.CutSequence;

        private static bool MatchesCutCompletion(
            AuthorityFrameSubmission submission,
            AuthorityFrameSubmission start,
            CanonicalCutIdentity cut)
            => submission != null
                && start != null
                && submission.TickCompletion != null
                && submission.TickCompletion.CanonicalGeneration
                    == cut.CanonicalGeneration
                && submission.TickCompletion.Tick == cut.CutTick
                && submission.TickCompletion.LastExecutedSequence == cut.CutSequence
                && submission.TickCompletion.RequiredJournalCommitment.Equals(
                    start.Frame.Commitment);

        private static bool MatchesRestoreCommand(
            ONIScheduledCommand command,
            HostCutCoordinatorRestoreState cut)
        {
            CanonicalControlExecutionIdentity expected = cut.Executions.RestoreExecution;
            if (command == null || expected == null
                || command.CanonicalGeneration != expected.CanonicalGeneration
                || command.Tick != expected.Tick
                || command.Sequence != expected.Sequence
                || command.Kind != CommandKind.ControlRestore
                || command.Scope != CommandScope.Global
                || !command.Target.Equals(SyncTargetId.Global())
                || !command.SourcePeer.Equals(LogicalPeerId.HostSystem)
                || !command.RegistryId.Equals(
                    ControlCommandContracts.RestoreRegistrationId)
                || !string.Equals(
                    command.CausalKey,
                    "control-restore:" + cut.Plan.CutIdentity.SnapshotId,
                    StringComparison.Ordinal))
            {
                return false;
            }
            var codec = new CanonicalRestorePayloadCodec();
            return codec.TryDecode(
                command.Payload,
                out CanonicalRestorePayload payload,
                out string failure)
                && payload.Cut.Equals(cut.Plan.CutIdentity)
                && payload.CutJournalCommitment.Equals(
                    cut.Plan.PrefixAnchor.PrefixCommitment);
        }

        private static bool MatchesRestoreStart(
            AuthorityFrameSubmission submission,
            CanonicalControlExecutionIdentity expected)
            => submission != null
                && expected != null
                && submission.TickStart != null
                && submission.TickStart.CanonicalGeneration
                    == expected.CanonicalGeneration
                && submission.TickStart.Tick == expected.Tick
                && submission.TickStart.ExecutableThroughSequence == expected.Sequence
                && submission.Frame.Commitment.LastPublishedCommandSequence
                    == expected.Sequence;

        private static bool MatchesRestoreCompletion(
            AuthorityFrameSubmission submission,
            AuthorityFrameSubmission start,
            CanonicalControlExecutionIdentity expected)
            => submission != null
                && start != null
                && expected != null
                && submission.TickCompletion != null
                && submission.TickCompletion.CanonicalGeneration
                    == expected.CanonicalGeneration
                && submission.TickCompletion.Tick == expected.Tick
                && submission.TickCompletion.LastExecutedSequence
                    == expected.Sequence
                && submission.TickCompletion.RequiredJournalCommitment.Equals(
                    start.Frame.Commitment);
    }
}
