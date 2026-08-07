using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public sealed class FrozenProductionCommandCatalog
    {
        public SyncRegistry Executions { get; }
        public ProposalRegistry Proposals { get; }
        public HostCommandPlannerRegistry Planners { get; }

        internal FrozenProductionCommandCatalog(
            SyncRegistry executions,
            ProposalRegistry proposals,
            HostCommandPlannerRegistry planners)
        {
            Executions = executions
                ?? throw new ArgumentNullException(nameof(executions));
            Proposals = proposals
                ?? throw new ArgumentNullException(nameof(proposals));
            Planners = planners
                ?? throw new ArgumentNullException(nameof(planners));
        }
    }

    public sealed class ProductionCommandCatalog
    {
        private readonly ProductionRegistrationSourceBundle _sources;
        private readonly CanonicalControlExecutionSlot _controlExecution;

        public ProductionCommandCatalog(
            ProductionRegistrationSourceBundle sources,
            CanonicalControlExecutionSlot controlExecution)
        {
            _sources = sources ?? throw new ArgumentNullException(nameof(sources));
            _controlExecution = controlExecution
                ?? throw new ArgumentNullException(nameof(controlExecution));
        }

        public FrozenProductionCommandCatalog Freeze()
        {
            var executionBuilder = new SyncRegistryBuilder();
            new CanonicalControlRegistrationSource(_controlExecution)
                .Register(executionBuilder);
            foreach (IProductionExecutionRegistrationSource source in Ordered(
                _sources.Executions, source => source.SourceId))
                source.RegisterExecutions(executionBuilder);
            SyncRegistry executions = executionBuilder.Freeze();

            var proposalBuilder = new ProposalRegistryBuilder();
            foreach (IProductionProposalRegistrationSource source in Ordered(
                _sources.Proposals, source => source.SourceId))
                source.RegisterProposals(proposalBuilder);
            ProposalRegistry proposals = proposalBuilder.Freeze(executions);

            var plannerBuilder = new HostCommandPlannerRegistryBuilder();
            foreach (IProductionPlannerRegistrationSource source in Ordered(
                _sources.Planners, source => source.SourceId))
                source.RegisterHostPlanners(plannerBuilder);
            HostCommandPlannerRegistry planners = plannerBuilder.Freeze(proposals);

            return new FrozenProductionCommandCatalog(
                executions, proposals, planners);
        }

        private static IEnumerable<TSource> Ordered<TSource>(
            IReadOnlyList<TSource> sources,
            Func<TSource, string> sourceId)
            => sources.OrderBy(sourceId, StringComparer.Ordinal);
    }
}
