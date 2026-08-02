using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Host.Admission
{
    public interface ITypedHostPlanningModule
    {
        void RegisterHostPlanners(HostCommandPlannerRegistryBuilder builder);
    }

    internal interface IHostCommandPlannerBinding
    {
        string ProposalContractIdentity { get; }
        string PlannerAdapterIdentity { get; }
        HostCommandPlan Plan(
            TrustedProposalIngress ingress,
            ICommandProposal proposal,
            HostPlanningSnapshot snapshot,
            IAuthorityPlanReservationCollector reservations);
    }

    internal sealed class HostCommandPlannerBinding<TProposal> : IHostCommandPlannerBinding
        where TProposal : ICommandProposal
    {
        private readonly IHostCommandPlanner<TProposal> _planner;
        public string ProposalContractIdentity => typeof(TProposal).FullName;
        public string PlannerAdapterIdentity { get; }

        internal HostCommandPlannerBinding(IHostCommandPlanner<TProposal> planner)
        {
            _planner = planner ?? throw new ArgumentNullException(nameof(planner));
            PlannerAdapterIdentity = SyncProtocolLimits.RequireStableIdentity(
                _planner.GetType().FullName ?? _planner.GetType().Name,
                nameof(planner));
        }

        public HostCommandPlan Plan(
            TrustedProposalIngress ingress,
            ICommandProposal proposal,
            HostPlanningSnapshot snapshot,
            IAuthorityPlanReservationCollector reservations)
        {
            if (!(proposal is TProposal typed))
                throw new InvalidOperationException("Planner proposal type conflicts with its registration.");
            return _planner.Plan(ingress, typed, snapshot, reservations);
        }
    }

    public sealed class HostCommandPlannerRegistryBuilder
    {
        private readonly Dictionary<ProposalRegistryId, IHostCommandPlannerBinding> _planners = new();
        private readonly object _gate = new();
        private bool _frozen;

        public HostCommandPlannerRegistryBuilder Add<TProposal>(
            ProposalRegistryId proposalId,
            IHostCommandPlanner<TProposal> planner)
            where TProposal : ICommandProposal
        {
            lock (_gate)
            {
                RequireMutable();
                if (proposalId == null) throw new ArgumentNullException(nameof(proposalId));
                if (_planners.ContainsKey(proposalId))
                    throw new InvalidOperationException("Duplicate host planner: " + proposalId);
                var binding = new HostCommandPlannerBinding<TProposal>(planner);
                _planners.Add(proposalId, binding);
                return this;
            }
        }

        public HostCommandPlannerRegistry Freeze(ProposalRegistry proposals)
        {
            if (proposals == null) throw new ArgumentNullException(nameof(proposals));
            lock (_gate)
            {
                RequireMutable();
                foreach (IProposalRegistration registration in proposals.Registrations)
                    ValidateRegistration(registration);
                if (_planners.Count != proposals.Registrations.Count)
                    throw new InvalidOperationException(
                        "Host planner registry contains an unknown proposal id.");
                var frozen = new HostCommandPlannerRegistry(_planners);
                _frozen = true;
                return frozen;
            }
        }

        private void RequireMutable()
        {
            if (_frozen)
                throw new InvalidOperationException(
                    "Host planner registry was already frozen.");
        }

        private void ValidateRegistration(IProposalRegistration registration)
        {
            if (!_planners.TryGetValue(
                    registration.Id, out IHostCommandPlannerBinding planner))
                throw new InvalidOperationException(
                    "Proposal registration has no host planner: " + registration.Id);
            if (!string.Equals(planner.ProposalContractIdentity,
                    registration.ProposalContractIdentity, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Host planner proposal type conflicts with registration: " + registration.Id);
        }
    }

    public sealed class HostCommandPlannerRegistry
    {
        private readonly Dictionary<ProposalRegistryId, IHostCommandPlannerBinding> _planners;
        public SyncRegistryFingerprint Fingerprint { get; }

        internal HostCommandPlannerRegistry(
            IDictionary<ProposalRegistryId, IHostCommandPlannerBinding> planners)
        {
            _planners = new Dictionary<ProposalRegistryId, IHostCommandPlannerBinding>(planners);
            Fingerprint = new SyncRegistryFingerprint(
                StableFingerprint.FromOrderedValues(_planners
                    .OrderBy(entry => entry.Key)
                    .Select(entry => CanonicalIdentity(entry.Key, entry.Value))));
        }

        private static string CanonicalIdentity(
            ProposalRegistryId proposalId,
            IHostCommandPlannerBinding planner)
        {
            if (proposalId == null) throw new ArgumentNullException(nameof(proposalId));
            if (planner == null) throw new ArgumentNullException(nameof(planner));
            return string.Join("|",
                SyncProtocolLimits.RequireStableIdentity(
                    proposalId.Value, nameof(proposalId)),
                SyncProtocolLimits.RequireStableIdentity(
                    planner.ProposalContractIdentity, nameof(planner)),
                SyncProtocolLimits.RequireStableIdentity(
                    planner.PlannerAdapterIdentity, nameof(planner)));
        }

        internal bool TryPlan(
            ProposalRegistryId proposalId,
            TrustedProposalIngress ingress,
            ICommandProposal proposal,
            HostPlanningSnapshot snapshot,
            IAuthorityPlanReservationCollector reservations,
            out HostCommandPlan plan)
        {
            plan = null;
            return proposalId != null
                && _planners.TryGetValue(proposalId, out IHostCommandPlannerBinding binding)
                && (plan = binding.Plan(ingress, proposal, snapshot, reservations)) != null;
        }
    }
}
