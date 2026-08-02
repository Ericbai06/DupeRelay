using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Harmony
{
    public enum HarmonyIngressMode
    {
        ClientProposal = 1,
        HostNativeObservation = 2
    }

    public sealed class HarmonyIngressRoute
    {
        public ProposalRegistryId ProposalId { get; }
        public RegistryId ExecutionRegistrationId { get; }

        public HarmonyIngressRoute(
            ProposalRegistryId proposalId,
            RegistryId executionRegistrationId)
        {
            ProposalId = proposalId ?? throw new ArgumentNullException(nameof(proposalId));
            ExecutionRegistrationId = executionRegistrationId
                ?? throw new ArgumentNullException(nameof(executionRegistrationId));
        }
    }

    public sealed class HarmonyIngressBinding
    {
        private readonly IReadOnlyDictionary<ProposalRegistryId, HarmonyIngressRoute> _routes;

        public string TargetId { get; }
        public SyncMethodDescriptor Descriptor { get; }
        public HarmonyIngressMode Mode { get; }
        public IReadOnlyCollection<HarmonyIngressRoute> Routes { get; }
        public RegistryId ObservationExecutionRegistrationId { get; }

        internal HarmonyIngressBinding(
            string targetId,
            SyncMethodDescriptor descriptor,
            IEnumerable<HarmonyIngressRoute> routes)
        {
            if (string.IsNullOrWhiteSpace(targetId))
                throw new ArgumentException("Ingress target id is required.", nameof(targetId));
            if (routes == null)
                throw new ArgumentNullException(nameof(routes));
            var indexed = routes.ToDictionary(route =>
                route?.ProposalId
                ?? throw new ArgumentException("Ingress routes cannot contain null.", nameof(routes)));
            if (indexed.Count == 0)
                throw new ArgumentException(
                    "At least one exact proposal route is required.", nameof(routes));
            if (indexed.Values
                    .Select(route => route.ExecutionRegistrationId)
                    .Distinct()
                    .Count()
                != indexed.Count)
                throw new ArgumentException(
                    "Each ingress route requires a unique execution registration.",
                    nameof(routes));
            TargetId = targetId;
            Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            Mode = HarmonyIngressMode.ClientProposal;
            _routes = new ReadOnlyDictionary<ProposalRegistryId, HarmonyIngressRoute>(indexed);
            Routes = Array.AsReadOnly(indexed.Values.ToArray());
        }

        internal HarmonyIngressBinding(
            string targetId,
            SyncMethodDescriptor descriptor,
            RegistryId observationExecutionRegistrationId)
        {
            if (string.IsNullOrWhiteSpace(targetId))
                throw new ArgumentException("Ingress target id is required.", nameof(targetId));
            TargetId = targetId;
            Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            Mode = HarmonyIngressMode.HostNativeObservation;
            ObservationExecutionRegistrationId = observationExecutionRegistrationId
                ?? throw new ArgumentNullException(nameof(observationExecutionRegistrationId));
            _routes = new ReadOnlyDictionary<ProposalRegistryId, HarmonyIngressRoute>(
                new Dictionary<ProposalRegistryId, HarmonyIngressRoute>());
            Routes = Array.Empty<HarmonyIngressRoute>();
        }

        internal bool TryGetRoute(
            ProposalRegistryId proposalId,
            out HarmonyIngressRoute route)
            => _routes.TryGetValue(proposalId, out route);

        internal bool TryGetExecutionRoute(
            RegistryId executionRegistrationId,
            out HarmonyIngressRoute route)
        {
            route = Routes.SingleOrDefault(candidate =>
                candidate.ExecutionRegistrationId.Equals(executionRegistrationId));
            return route != null;
        }

        internal bool AllowsExecution(RegistryId executionRegistrationId)
            => Mode == HarmonyIngressMode.ClientProposal
                ? TryGetExecutionRoute(executionRegistrationId, out _)
                : ObservationExecutionRegistrationId.Equals(executionRegistrationId);
    }
}
