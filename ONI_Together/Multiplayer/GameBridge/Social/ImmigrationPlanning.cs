using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.Multiplayer.GameBridge.Social
{
    public sealed class ImmigrantSelectionProposal : ICommandProposal
    {
        public ImmigrantOfferIdentity Offer { get; }
        public bool RejectAll { get; }
        public ImmigrantOptionValue SelectedOption { get; }

        public ImmigrantSelectionProposal(
            ImmigrantOfferIdentity offer,
            bool rejectAll,
            ImmigrantOptionValue selectedOption)
        {
            if (rejectAll != (selectedOption == null))
                throw new ArgumentException("Reject-all must not carry a selected option.");
            Offer = offer ?? throw new ArgumentNullException(nameof(offer));
            RejectAll = rejectAll;
            SelectedOption = selectedOption;
        }
    }

    public sealed class ImmigrantReshuffleProposal : ICommandProposal
    {
        private readonly ImmigrantReshuffleTarget[] _targets;
        public ImmigrantOfferIdentity Offer { get; }
        public IReadOnlyList<ImmigrantReshuffleTarget> Targets => _targets;

        public ImmigrantReshuffleProposal(
            ImmigrantOfferIdentity offer,
            IEnumerable<ImmigrantReshuffleTarget> targets)
        {
            Offer = offer ?? throw new ArgumentNullException(nameof(offer));
            _targets = targets?.ToArray() ?? throw new ArgumentNullException(nameof(targets));
            if (_targets.Length == 0 || _targets.Any(item => item == null)
                || _targets.Select(item => item.OptionIndex).Distinct().Count() != _targets.Length)
                throw new ArgumentException("Reshuffle targets must be non-empty and unique.", nameof(targets));
            for (int index = 1; index < _targets.Length; index++)
                if (_targets[index - 1].OptionIndex >= _targets[index].OptionIndex)
                    throw new ArgumentException("Reshuffle targets must be canonically ordered.", nameof(targets));
        }
    }

    public sealed class ImmigrationPlannerCatalog
    {
        private readonly IImmigrationHostPlanner _planner;
        public ImmigrationPlannerCatalog(IImmigrationHostPlanner planner)
            => _planner = planner ?? throw new ArgumentNullException(nameof(planner));

        public void Register(HostCommandPlannerRegistryBuilder builder)
        {
            builder.Add(SocialContractIds.ImmigrationSelectionProposal,
                new SelectionPlanner(_planner));
            builder.Add(SocialContractIds.ImmigrationReshuffleProposal,
                new ReshufflePlanner(_planner));
        }

        private sealed class SelectionPlanner : IHostCommandPlanner<ImmigrantSelectionProposal>
        {
            private readonly IImmigrationHostPlanner _planner;
            internal SelectionPlanner(IImmigrationHostPlanner planner) => _planner = planner;
            public HostCommandPlan Plan(TrustedProposalIngress ingress, ImmigrantSelectionProposal proposal, HostPlanningSnapshot snapshot, IAuthorityPlanReservationCollector reservations)
            {
                ImmigrantSelectionCommit commit = _planner.PlanSelection(
                    proposal.Offer, proposal.RejectAll, proposal.SelectedOption, reservations);
                return new HostCommandPlan(new[] { new PreparedCommand(
                    SocialContractIds.ImmigrationSelectionCommit,
                    proposal.Offer.PrintingPodTarget,
                    commit) });
            }
        }

        private sealed class ReshufflePlanner : IHostCommandPlanner<ImmigrantReshuffleProposal>
        {
            private readonly IImmigrationHostPlanner _planner;
            internal ReshufflePlanner(IImmigrationHostPlanner planner) => _planner = planner;
            public HostCommandPlan Plan(TrustedProposalIngress ingress, ImmigrantReshuffleProposal proposal, HostPlanningSnapshot snapshot, IAuthorityPlanReservationCollector reservations)
            {
                ImmigrantOfferCommit commit = _planner.PlanReshuffle(
                    proposal.Offer, proposal.Targets, reservations);
                return new HostCommandPlan(new[] { new PreparedCommand(
                    SocialContractIds.ImmigrantOfferCommit,
                    proposal.Offer.PrintingPodTarget,
                    commit) });
            }
        }
    }
}
