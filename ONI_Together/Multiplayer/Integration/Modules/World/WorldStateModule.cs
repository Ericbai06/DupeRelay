using System;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Multiplayer.Integration.Modules.World
{
    public sealed class WorldStateModule : IProductionCommandModule
    {
        private readonly WorldProposalCatalog _proposals = new();
        private readonly WorldExecutionCatalog _executions;
        private readonly WorldStatePlannerCatalog _planners;

        public string ModuleId => "world.state";

        public WorldStateModule(
            WorldExecutionCatalog executions,
            IWorldRevisionPlanningPort revisions,
            IBuildingConfigurationAdmissionPort buildingConfigurations)
        {
            _executions = executions
                ?? throw new ArgumentNullException(nameof(executions));
            _planners = new WorldStatePlannerCatalog(
                revisions ?? throw new ArgumentNullException(nameof(revisions)),
                buildingConfigurations
                    ?? throw new ArgumentNullException(nameof(buildingConfigurations)));
        }

        public void RegisterProposals(ProposalRegistryBuilder builder)
            => _proposals.Register(builder);

        public void RegisterExecutions(SyncRegistryBuilder builder)
            => _executions.Register(builder);

        public void RegisterPlanners(HostCommandPlannerRegistryBuilder builder)
            => _planners.Register(builder);

    }
}
