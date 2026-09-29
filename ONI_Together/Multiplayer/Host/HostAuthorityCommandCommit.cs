using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Journal;
using ONI_Together.Multiplayer.Host.Transport;

namespace ONI_Together.Multiplayer.Host
{
    public sealed partial class HostAuthorityCoordinator
    {
        private AuthorityProposalOutcome CommitProposalLocked(
            TrustedProposalIngress proposal,
            ICollection<AuthorityDispatchHandoff> handoffs)
        {
            if (handoffs == null) throw new ArgumentNullException(nameof(handoffs));
            EnsureActive();
            if (_cut.BlocksAdmissions)
                throw new InvalidOperationException(
                    "Gameplay admission is fenced between CUT and RESTORE.");
            CausalCommitmentId causalId = CreateCausalCommitmentId(proposal);
            if (_causal.TryGetValue(causalId, out CausalCommitRecord prior))
            {
                if (prior.ProposalId.Equals(proposal.Intent.ProposalId)
                    && prior.ProposalDigest.Equals(
                        proposal.Intent.ProposalBytes.Digest))
                {
                    return prior.Outcome;
                }
                throw new HostAuthorityTerminalException(HostAuthorityFailureCode.CausalConflict,
                    "Causal key was reused with different bytes.");
            }
            HostPlanningSnapshot view = new HostPlanningSnapshot(_seed.Position.CanonicalGeneration,
                _scheduler.CurrentTick, _terminal);
            AuthorityPlanReservationTransaction planReservations
                = new AuthorityPlanReservationTransaction();
            List<SequenceAllocation> allocations = new List<SequenceAllocation>();
            List<ONIScheduledCommand> commands = new List<ONIScheduledCommand>();
            List<AuthorityFrameSubmission> submissions = new List<AuthorityFrameSubmission>();
            bool publicationStarted = false;
            try
            {
                if (!_admission.TryPrepare(proposal, view, planReservations,
                    out PreparedProposal prepared, out CommandRejection rejection))
                {
                    planReservations.AbortBeforePublication();
                    return AuthorityProposalOutcome.Rejected(rejection);
                }
                PrepareCommandFrames(prepared, allocations, commands, submissions);
                publicationStarted = true;
                PublishCommandPlan(
                    planReservations,
                    submissions,
                    allocations,
                    commands,
                    handoffs);
            }
            catch
            {
                if (!publicationStarted) planReservations.AbortBeforePublication();
                throw;
            }
            List<AuthorityFrame> frames = submissions.ConvertAll(submission => submission.Frame);
            AuthorityProposalOutcome outcome = AuthorityProposalOutcome.Accepted(
                commands.AsReadOnly(), frames.AsReadOnly());
            try
            {
                _causal.Add(causalId, new CausalCommitRecord(
                    causalId,
                    proposal.Intent.ProposalId,
                    proposal.Intent.ProposalBytes.Digest,
                    outcome));
            }
            catch (Exception exception)
            {
                MarkTerminal();
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.CausalConflict,
                    "Published proposal outcome could not be recorded: "
                    + exception.Message,
                    exception);
            }
            return outcome;
        }

        private void PrepareCommandFrames(
            PreparedProposal prepared,
            ICollection<SequenceAllocation> allocations,
            ICollection<ONIScheduledCommand> commands,
            ICollection<AuthorityFrameSubmission> submissions)
        {
            JournalHead virtualHead = _journal.Head;
            for (int index = 0; index < prepared.Commands.Count; index++)
            {
                SequenceAllocation allocation = _sequencer.Preview(_scheduler.EarliestAdmissionTick, index);
                ONIScheduledCommand command = CreateCommand(
                    prepared,
                    prepared.Commands[index],
                    allocation,
                    index);
                AuthorityFrameSubmission submission = _frames.PreviewCommand(command,
                    _configuration.Codecs.Command.Encode(command, _configuration.Registry), virtualHead);
                virtualHead = new JournalHead(submission.Frame.Commitment, virtualHead.AuthoritativeTick);
                allocations.Add(allocation);
                commands.Add(command);
                submissions.Add(submission);
            }
        }

        private ONIScheduledCommand CreateCommand(
            PreparedProposal prepared,
            PreparedEncodedCommand planned,
            SequenceAllocation allocation,
            int commandIndex)
        {
            TrustedProposalIngress ingress = prepared.Ingress;
            return new ONIScheduledCommand(_configuration.ProtocolVersion,
                allocation.CanonicalGeneration, allocation.Tick, allocation.Sequence,
                planned.Registration.Kind, planned.Target.Scope, planned.Target,
                ingress.Identity.SourcePeer,
                CreateCommandCausalKey(ingress, commandIndex),
                planned.Payload, planned.Registration.Id);
        }

        private static string CreateCommandCausalKey(
            TrustedProposalIngress ingress,
            int commandIndex)
        {
            if (ingress == null) throw new ArgumentNullException(nameof(ingress));
            return CreateCommandCausalKey(
                ingress.Identity.SourcePeer.Value,
                ingress.Intent.ProposalId.Value,
                ingress.Intent.CausalKey,
                commandIndex);
        }

        private static string CreateCommandCausalKey(
            string peerId,
            string proposalId,
            string causalKey,
            int commandIndex)
        {
            if (string.IsNullOrWhiteSpace(peerId))
                throw new ArgumentException("Source peer is required.", nameof(peerId));
            if (string.IsNullOrWhiteSpace(proposalId))
                throw new ArgumentException("Proposal id is required.", nameof(proposalId));
            if (string.IsNullOrWhiteSpace(causalKey))
                throw new ArgumentException("Causal key is required.", nameof(causalKey));
            if (commandIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(commandIndex));
            return "command:"
                + StableFingerprint.FromOrderedValues(new[]
                {
                    peerId,
                    proposalId,
                    causalKey,
                    commandIndex.ToString(
                        System.Globalization.CultureInfo.InvariantCulture)
                }).ToHex();
        }

        private void PublishCommandPlan(
            AuthorityPlanReservationTransaction planReservations,
            IReadOnlyList<AuthorityFrameSubmission> submissions,
            IReadOnlyList<SequenceAllocation> allocations,
            IReadOnlyList<ONIScheduledCommand> commands,
            ICollection<AuthorityDispatchHandoff> handoffs)
        {
            if (handoffs == null) throw new ArgumentNullException(nameof(handoffs));
            List<PreparedAuthorityEgress> reservations;
            try { reservations = ReservePlanOutboxes(submissions); }
            catch
            {
                planReservations.AbortBeforePublication();
                throw;
            }
            bool published = false;
            try
            {
                for (int index = 0; index < submissions.Count; index++)
                {
                    _journal.Append(submissions[index]);
                    published = true;
                    _sequencer.Commit(allocations[index]);
                    _scheduler.Schedule(commands[index]);
                }
                planReservations.CommitAfterJournalAppend();
                for (int index = 0; index < reservations.Count; index++)
                {
                    // Per frame, in journal order: the tail cursor is a prefix
                    // of the journal, so it may only ever step one appended
                    // frame at a time and only for the leases this frame's
                    // outbox reservation retained.
                    _leases.RecordTailAccepted(
                        reservations[index].Request.FrozenRemoteLiveLeases,
                        submissions[index].Frame);
                    handoffs.Add(
                        _egress.CommitResponsibilityUnderGate(reservations[index]));
                }
            }
            catch (Exception exception)
            {
                if (published)
                {
                    planReservations.PoisonAfterPublicationFailure();
                    MarkTerminal();
                    if (exception is HostAuthorityTerminalException) throw;
                    throw new HostAuthorityTerminalException(
                        HostAuthorityFailureCode.InvalidStateTransition,
                        "Post-publication authority commit failed: " + exception.Message,
                        exception);
                }
                planReservations.AbortBeforePublication();
                throw;
            }
            finally
            {
                foreach (PreparedAuthorityEgress reservation in reservations) reservation.Dispose();
            }
        }

        private List<PreparedAuthorityEgress> ReservePlanOutboxes(
            IReadOnlyList<AuthorityFrameSubmission> submissions)
        {
            IReadOnlyList<AuthorityEgressLeaseClaim> claims = _leases.FreezeLiveEgress();
            List<PreparedAuthorityEgress> reservations = new List<PreparedAuthorityEgress>();
            try
            {
                foreach (AuthorityFrameSubmission submission in submissions)
                    reservations.Add(_egress.Reserve(new AuthorityEgressRequest(
                        submission.Frame.CanonicalBytes,
                        claims)));
                return reservations;
            }
            catch
            {
                foreach (PreparedAuthorityEgress reservation in reservations) reservation.Dispose();
                throw;
            }
        }

    }
}
