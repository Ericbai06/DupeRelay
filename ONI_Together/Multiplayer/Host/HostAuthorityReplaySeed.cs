using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.Multiplayer.Host
{
    internal sealed class CausalCommitRecord
    {
        internal CausalCommitmentId Id { get; }
        internal ProposalRegistryId ProposalId { get; }
        internal ImmutableDigest ProposalDigest { get; }
        internal AuthorityProposalOutcome Outcome { get; }

        internal CausalCommitRecord(
            CausalCommitmentId id,
            ProposalRegistryId proposalId,
            ImmutableDigest proposalDigest,
            AuthorityProposalOutcome outcome)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            ProposalId = proposalId ?? throw new ArgumentNullException(nameof(proposalId));
            ProposalDigest = proposalDigest
                ?? throw new ArgumentNullException(nameof(proposalDigest));
            Outcome = outcome ?? throw new ArgumentNullException(nameof(outcome));
        }
    }

    public sealed class HostPeerAuthorityLeaseRestoreState
    {
        public IReadOnlyList<HostPeerAuthorityLeaseSeed> AuthorityLeases { get; }
        public CanonicalTailRestoreState PostCutTail { get; }

        public HostPeerAuthorityLeaseRestoreState(
            IReadOnlyList<HostPeerAuthorityLeaseSeed> authorityLeases,
            CanonicalTailRestoreState postCutTail)
        {
            if (authorityLeases == null)
                throw new ArgumentNullException(nameof(authorityLeases));
            PostCutTail = postCutTail
                ?? throw new ArgumentNullException(nameof(postCutTail));
            var frozen = new List<HostPeerAuthorityLeaseSeed>(authorityLeases.Count);
            var peers = new HashSet<LogicalPeerId>();
            foreach (HostPeerAuthorityLeaseSeed lease in authorityLeases)
            {
                if (lease == null || !peers.Add(lease.Peer))
                    throw new ArgumentException(
                        "Persisted authority leases must be non-null and peer-unique.",
                        nameof(authorityLeases));
                frozen.Add(lease);
            }
            AuthorityLeases = frozen.AsReadOnly();
        }

        internal void ValidateAgainst(
            CommandPrefixAnchor anchor,
            JournalPrefixCommitment journalPrefix)
        {
            if (anchor == null) throw new ArgumentNullException(nameof(anchor));
            if (journalPrefix == null)
                throw new ArgumentNullException(nameof(journalPrefix));
            if (!PostCutTail.Anchor.Equals(anchor)
                || journalPrefix.CanonicalGeneration != anchor.CanonicalGeneration
                || journalPrefix.FrameOrdinal < anchor.MarkerOrdinal
                || journalPrefix.LastPublishedCommandSequence < anchor.CutSequence)
                throw new ArgumentException(
                    "Persisted authority tail does not begin at the exact snapshot cut.");
            foreach (HostPeerAuthorityLeaseSeed lease in AuthorityLeases)
            {
                if (lease.CredentialLineage.CanonicalGeneration
                        != journalPrefix.CanonicalGeneration
                    || lease.TailAccepted.Commitment.CanonicalGeneration
                        != journalPrefix.CanonicalGeneration
                    || lease.AppliedReceipt.CanonicalGeneration
                        != journalPrefix.CanonicalGeneration
                    || lease.TailAccepted.Commitment.FrameOrdinal
                        > journalPrefix.FrameOrdinal
                    || lease.TailAccepted.Commitment.LastPublishedCommandSequence
                        > journalPrefix.LastPublishedCommandSequence)
                    throw new ArgumentException(
                        "Persisted lease state exceeds or diverges from the journal head.");
            }
        }
    }

    public sealed class HostAuthorityAdmissionRestoreState
    {
        public IReadOnlyList<CausalCommitmentSeed> CausalCommitments { get; }
        public int NativeAuthorityOrdinal { get; }

        public HostAuthorityAdmissionRestoreState(
            IReadOnlyList<CausalCommitmentSeed> causalCommitments,
            int nativeAuthorityOrdinal)
        {
            if (causalCommitments == null)
                throw new ArgumentNullException(nameof(causalCommitments));
            if (nativeAuthorityOrdinal < 0)
                throw new ArgumentOutOfRangeException(nameof(nativeAuthorityOrdinal));
            var frozen = new List<CausalCommitmentSeed>(causalCommitments.Count);
            var identities = new HashSet<CausalCommitmentId>();
            foreach (CausalCommitmentSeed commitment in causalCommitments)
            {
                if (commitment == null || !identities.Add(commitment.Id))
                    throw new ArgumentException(
                        "Persisted causal commitments must be non-null and identity-unique.",
                        nameof(causalCommitments));
                frozen.Add(commitment);
            }
            CausalCommitments = frozen.AsReadOnly();
            NativeAuthorityOrdinal = nativeAuthorityOrdinal;
        }

        internal void ValidateAgainst(CanonicalEpochGeneration generation)
        {
            if (generation.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(generation));
            foreach (CausalCommitmentSeed commitment in CausalCommitments)
            {
                if (commitment.Id.CanonicalGeneration != generation)
                    throw new ArgumentException(
                        "Persisted causal commitments must retain the host generation.");
            }
        }
    }

    public sealed class HostSchedulerLinearization
    {
        public long LastScheduledTick { get; }
        public long AdmissionFloor { get; }
        public bool TickOpen { get; }

        public HostSchedulerLinearization(
            long lastScheduledTick,
            long admissionFloor,
            bool tickOpen)
        {
            if (lastScheduledTick < 0)
                throw new ArgumentOutOfRangeException(nameof(lastScheduledTick));
            if (admissionFloor < 0)
                throw new ArgumentOutOfRangeException(nameof(admissionFloor));
            LastScheduledTick = lastScheduledTick;
            AdmissionFloor = admissionFloor;
            TickOpen = tickOpen;
        }
    }

    public sealed class HostSchedulerRestoreState
    {
        public HostSchedulerLinearization Linearization { get; }
        public HostDeterminismVersions Versions { get; }
        public IReadOnlyList<ONIScheduledCommand> PendingCommands { get; }

        public HostSchedulerRestoreState(
            HostSchedulerLinearization linearization,
            HostDeterminismVersions versions,
            IReadOnlyList<ONIScheduledCommand> pendingCommands)
        {
            Linearization = linearization
                ?? throw new ArgumentNullException(nameof(linearization));
            Versions = versions ?? throw new ArgumentNullException(nameof(versions));
            if (pendingCommands == null)
                throw new ArgumentNullException(nameof(pendingCommands));
            var frozen = new List<ONIScheduledCommand>(pendingCommands.Count);
            foreach (ONIScheduledCommand command in pendingCommands)
            {
                if (command == null)
                    throw new ArgumentException(
                        "Persisted pending commands must be non-null.",
                        nameof(pendingCommands));
                frozen.Add(command);
            }
            PendingCommands = frozen.AsReadOnly();
        }

        public long LastScheduledTick => Linearization.LastScheduledTick;
        public long AdmissionFloor => Linearization.AdmissionFloor;
        public bool TickOpen => Linearization.TickOpen;

        internal void ValidateAgainst(
            HostAuthorityPosition position,
            JournalPrefixCommitment journalPrefix)
        {
            if (position == null) throw new ArgumentNullException(nameof(position));
            if (journalPrefix == null)
                throw new ArgumentNullException(nameof(journalPrefix));
            if (TickOpen)
                throw new ArgumentException(
                    "An authority seed cannot restore an in-flight native tick.");
            if (LastScheduledTick < position.CurrentTick)
                throw new ArgumentException(
                    "Persisted scheduler tail predates its execution frontier.");
            long lastTick = position.CurrentTick;
            long expectedSequence = checked(position.LastExecutedSequence + 1);
            foreach (ONIScheduledCommand command in PendingCommands)
            {
                if (command.CanonicalGeneration != journalPrefix.CanonicalGeneration
                    || command.Sequence != expectedSequence
                    || command.Tick != checked(position.CurrentTick + 1))
                throw new ArgumentException(
                    "Pending command conflicts with the persisted scheduler frontier.");
                lastTick = command.Tick;
                expectedSequence = checked(expectedSequence + 1);
            }
            if (LastScheduledTick != lastTick
                || expectedSequence - 1
                    != journalPrefix.LastPublishedCommandSequence)
                throw new ArgumentException(
                    "Persisted scheduler state does not cover the journal command frontier.");
        }
    }

    public sealed class HostCutCoordinatorStageRestoreState
    {
        public CanonicalCutState State { get; }
        public CoordinatorProgressRevision Revision { get; }

        public HostCutCoordinatorStageRestoreState(
            CanonicalCutState state,
            CoordinatorProgressRevision revision)
        {
            if (!Enum.IsDefined(typeof(CanonicalCutState), state))
                throw new ArgumentOutOfRangeException(nameof(state));
            if (revision.Value < 0)
                throw new ArgumentOutOfRangeException(nameof(revision));
            State = state;
            Revision = revision;
        }
    }

    public sealed class HostCutCoordinatorPlanRestoreState
    {
        public CanonicalCutIdentity CutIdentity { get; }
        public CommandPrefixAnchor PrefixAnchor { get; }

        public HostCutCoordinatorPlanRestoreState(
            CanonicalCutIdentity cutIdentity,
            CommandPrefixAnchor prefixAnchor)
        {
            if ((cutIdentity == null) != (prefixAnchor == null))
                throw new ArgumentException(
                    "Cut identity and prefix anchor must be retained together.");
            if (cutIdentity == null)
                return;
            if (cutIdentity.CanonicalGeneration != prefixAnchor.CanonicalGeneration
                || cutIdentity.CutTick != prefixAnchor.CutTick
                || cutIdentity.CutSequence != prefixAnchor.CutSequence
                || cutIdentity.MarkerFrameOrdinal != prefixAnchor.MarkerOrdinal)
                throw new ArgumentException(
                    "Cut identity must equal its persisted prefix anchor.");
            CutIdentity = cutIdentity;
            PrefixAnchor = prefixAnchor;
        }

        public bool IsPresent => CutIdentity != null;
    }

    public sealed class HostCutCoordinatorExecutionRestoreState
    {
        public CanonicalControlExecutionIdentity CutExecution { get; }
        public CanonicalControlExecutionIdentity RestoreExecution { get; }

        public HostCutCoordinatorExecutionRestoreState(
            CanonicalControlExecutionIdentity cutExecution,
            CanonicalControlExecutionIdentity restoreExecution)
        {
            if (cutExecution == null && restoreExecution != null)
                throw new ArgumentException(
                    "Restore execution cannot exist without a CUT execution identity.");
            CutExecution = cutExecution;
            RestoreExecution = restoreExecution;
        }

        public bool IsPresent => CutExecution != null;
    }

    public sealed class HostCutCoordinatorRestoreState
    {
        public HostCutCoordinatorStageRestoreState Stage { get; }
        public HostCutCoordinatorPlanRestoreState Plan { get; }
        public HostCutCoordinatorExecutionRestoreState Executions { get; }

        public HostCutCoordinatorRestoreState(
            HostCutCoordinatorStageRestoreState stage,
            HostCutCoordinatorPlanRestoreState plan,
            HostCutCoordinatorExecutionRestoreState executions)
        {
            Stage = stage ?? throw new ArgumentNullException(nameof(stage));
            Plan = plan ?? throw new ArgumentNullException(nameof(plan));
            Executions = executions
                ?? throw new ArgumentNullException(nameof(executions));
            ValidateState();
        }

        internal void ValidateAgainst(
            CommandPrefixAnchor snapshotAnchor,
            JournalPrefixCommitment journalPrefix)
        {
            if (snapshotAnchor == null)
                throw new ArgumentNullException(nameof(snapshotAnchor));
            if (journalPrefix == null)
                throw new ArgumentNullException(nameof(journalPrefix));
            if (!Plan.IsPresent) return;
            if (!Plan.PrefixAnchor.Equals(snapshotAnchor)
                || Plan.CutIdentity.CanonicalGeneration
                    != journalPrefix.CanonicalGeneration
                || journalPrefix.FrameOrdinal < Plan.PrefixAnchor.MarkerOrdinal
                || journalPrefix.LastPublishedCommandSequence
                    < Plan.PrefixAnchor.CutSequence)
                throw new ArgumentException(
                    "Persisted cut coordinator state diverges from snapshot and journal lineage.");
        }

        private void ValidateState()
        {
            bool hasPlan = Plan.IsPresent;
            bool hasCut = Executions.CutExecution != null;
            bool hasRestore = Executions.RestoreExecution != null;
            if (Stage.State == CanonicalCutState.Idle)
            {
                if (hasPlan || hasCut || hasRestore)
                    throw new ArgumentException(
                        "Idle cut state cannot retain a cut plan or execution identity.");
                return;
            }
            if (Stage.State == CanonicalCutState.Terminal && !hasPlan)
            {
                if (hasCut || hasRestore)
                    throw new ArgumentException(
                        "Planless terminal cut state cannot retain execution identities.");
                return;
            }
            if (!hasPlan || !hasCut)
                throw new ArgumentException(
                    "Active cut state requires its plan and CUT execution identity.");
            RequireCutIdentity(Executions.CutExecution);
            bool restoreRequired = Stage.State == CanonicalCutState.RestoreScheduled
                || Stage.State == CanonicalCutState.RestoreExecuting
                || Stage.State == CanonicalCutState.Live;
            if (restoreRequired != hasRestore)
                throw new ArgumentException(
                    "Persisted cut stage does not match its RESTORE execution identity.");
            if (hasRestore) RequireRestoreIdentity(Executions.RestoreExecution);
        }

        private void RequireCutIdentity(CanonicalControlExecutionIdentity execution)
        {
            if (execution.Kind != CommandKind.ControlCut
                || execution.CanonicalGeneration != Plan.CutIdentity.CanonicalGeneration
                || execution.Tick != Plan.CutIdentity.CutTick
                || execution.Sequence != Plan.CutIdentity.CutSequence)
                throw new ArgumentException(
                    "Persisted CUT execution identity conflicts with its plan.");
        }

        private void RequireRestoreIdentity(CanonicalControlExecutionIdentity execution)
        {
            if (execution.Kind != CommandKind.ControlRestore
                || execution.CanonicalGeneration != Plan.CutIdentity.CanonicalGeneration
                || execution.Tick != checked(Plan.CutIdentity.CutTick + 1)
                || execution.Sequence <= Plan.CutIdentity.CutSequence)
                throw new ArgumentException(
                    "Persisted RESTORE execution identity conflicts with its plan.");
        }
    }

    public sealed class HostAuthorityExecutionRestoreState
    {
        public HostSchedulerRestoreState Scheduler { get; }
        public HostCutCoordinatorRestoreState Cut { get; }

        public HostAuthorityExecutionRestoreState(
            HostSchedulerRestoreState scheduler,
            HostCutCoordinatorRestoreState cut)
        {
            Scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
            Cut = cut ?? throw new ArgumentNullException(nameof(cut));
        }
    }

    public sealed class HostAuthorityReplaySeed
    {
        public HostPeerAuthorityLeaseRestoreState LeaseState { get; }
        public HostAuthorityAdmissionRestoreState Admission { get; }
        public HostAuthorityExecutionRestoreState Execution { get; }

        public IReadOnlyList<HostPeerAuthorityLeaseSeed> AuthorityLeases
            => LeaseState.AuthorityLeases;
        public CanonicalTailRestoreState PostCutTail => LeaseState.PostCutTail;
        public IReadOnlyList<CausalCommitmentSeed> CausalCommitments
            => Admission.CausalCommitments;
        public int NativeAuthorityOrdinal => Admission.NativeAuthorityOrdinal;
        public HostSchedulerRestoreState Scheduler => Execution.Scheduler;
        public HostCutCoordinatorRestoreState Cut => Execution.Cut;
        public IReadOnlyList<ONIScheduledCommand> PendingCommands
            => Scheduler.PendingCommands;

        public HostAuthorityReplaySeed(
            HostPeerAuthorityLeaseRestoreState leaseState,
            HostAuthorityAdmissionRestoreState admission,
            HostAuthorityExecutionRestoreState execution)
        {
            LeaseState = leaseState ?? throw new ArgumentNullException(nameof(leaseState));
            Admission = admission ?? throw new ArgumentNullException(nameof(admission));
            Execution = execution ?? throw new ArgumentNullException(nameof(execution));
        }

        internal void ValidateAgainst(
            CommandPrefixAnchor snapshotAnchor,
            HostAuthorityPosition position,
            JournalPrefixCommitment journalPrefix)
        {
            LeaseState.ValidateAgainst(snapshotAnchor, journalPrefix);
            Admission.ValidateAgainst(journalPrefix.CanonicalGeneration);
            Scheduler.ValidateAgainst(position, journalPrefix);
            Cut.ValidateAgainst(snapshotAnchor, journalPrefix);
            RequirePublishedSnapshotState(Cut);
            ValidatePublishedAdmissionFloor(Scheduler, Cut);
        }

        internal static void RequirePublishedSnapshotState(
            HostCutCoordinatorRestoreState cut)
        {
            if (cut == null) throw new ArgumentNullException(nameof(cut));
            if (!cut.Plan.IsPresent
                || cut.Plan.CutIdentity.CutTick <= 0
                || (cut.Stage.State != CanonicalCutState.Published
                    && cut.Stage.State != CanonicalCutState.RestoreScheduled
                    && cut.Stage.State != CanonicalCutState.Live))
            {
                throw new ArgumentException(
                    "A host seed snapshot requires a persisted published CUT state.");
            }
        }

        private static void ValidatePublishedAdmissionFloor(
            HostSchedulerRestoreState scheduler,
            HostCutCoordinatorRestoreState cut)
        {
            CanonicalCutIdentity identity = cut.Plan.CutIdentity;
            long expected = cut.Stage.State == CanonicalCutState.Published
                ? checked(identity.CutTick + 1)
                : checked(identity.CutTick + 2);
            if (scheduler.AdmissionFloor != expected)
            {
                throw new ArgumentException(
                    "Persisted scheduler admission floor is not reachable from the CUT state.");
            }
        }
    }
}
