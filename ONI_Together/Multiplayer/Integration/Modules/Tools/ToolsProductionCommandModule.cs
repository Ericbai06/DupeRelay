using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Multiplayer.Integration.Modules.Tools
{
    public sealed class ToolsProductionCommandModule : IProductionCommandModule
    {
        private readonly ToolsExecutionCatalog _executions;
        private readonly ToolsPlannerCatalog _planners;

        public string ModuleId => "tools.production";

        private ToolsProductionCommandModule(
            NativeBuildToolProductionPorts ports,
            NativeMutationGate mutationGate)
        {
            if (ports == null) throw new ArgumentNullException(nameof(ports));
            _executions = new ToolsExecutionCatalog(ports, mutationGate);
            _planners = new ToolsPlannerCatalog(ports);
        }

        public static ToolsProductionCommandModule CreateNative(
            NativeTargetHandlePort nativeTargets,
            NativeBuildToolProductionDependencies dependencies)
        {
            NativeBuildToolProductionPorts ports = NativeBuildToolProductionPorts.Create(
                nativeTargets ?? throw new ArgumentNullException(nameof(nativeTargets)),
                dependencies ?? throw new ArgumentNullException(nameof(dependencies)));
            return new ToolsProductionCommandModule(ports, dependencies.MutationGate);
        }

        public static ToolHarmonyIngressBindings BindNativeIngress(
            NativeHarmonyTargetCatalog catalog)
            => ToolsHarmonyIngressCatalog.Bind(
                catalog ?? throw new ArgumentNullException(nameof(catalog)));

        public void RegisterProposals(ProposalRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            builder.Add(new ProposalRegistration<BuildProposal>(
                ToolRegistrationIds.BuildProposal,
                CommandScope.CellRange,
                AuthorityPolicy.AnyReadyPeer,
                new ProposalCodecBinding<BuildProposal>(
                    "tools.proposal.v1/build",
                    ToolProposalProtocol.SchemaVersion,
                    ToolProposalProtocol.MaximumBytes,
                    new BuildProposalCodec()),
                new[] { ToolRegistrationIds.BuildCommit }));
            builder.Add(new ProposalRegistration<CellRangeToolProposal>(
                ToolRegistrationIds.CellRangeProposal,
                CommandScope.CellRange,
                AuthorityPolicy.AnyReadyPeer,
                new ProposalCodecBinding<CellRangeToolProposal>(
                    "tools.proposal.v1/cell-range",
                    ToolProposalProtocol.SchemaVersion,
                    ToolProposalProtocol.MaximumBytes,
                    new CellRangeToolProposalCodec()),
                CellRangeOutputs()));
            builder.Add(new ProposalRegistration<BuildingLifecycleProposal>(
                ToolRegistrationIds.BuildingLifecycleProposal,
                CommandScope.Building,
                AuthorityPolicy.AnyReadyPeer,
                new ProposalCodecBinding<BuildingLifecycleProposal>(
                    "tools.proposal.v1/building-lifecycle",
                    ToolProposalProtocol.SchemaVersion,
                    ToolProposalProtocol.MaximumBytes,
                    new BuildingLifecycleProposalCodec()),
                BuildingLifecycleOutputs()));
            builder.Add(new ProposalRegistration<CopySettingsProposal>(
                ToolRegistrationIds.CopySettingsProposal,
                CommandScope.Building,
                AuthorityPolicy.AnyReadyPeer,
                new ProposalCodecBinding<CopySettingsProposal>(
                    "tools.proposal.v1/copy-settings",
                    ToolProposalProtocol.SchemaVersion,
                    ToolProposalProtocol.MaximumBytes,
                    new CopySettingsProposalCodec()),
                new[] { ToolRegistrationIds.CopySettingsCommit }));
            builder.Add(new ProposalRegistration<MoveProposal>(
                ToolRegistrationIds.MoveProposal,
                CommandScope.Entity,
                AuthorityPolicy.AnyReadyPeer,
                new ProposalCodecBinding<MoveProposal>(
                    "tools.proposal.v1/move",
                    ToolProposalProtocol.SchemaVersion,
                    ToolProposalProtocol.MaximumBytes,
                    new MoveProposalCodec()),
                new[]
                {
                    ToolRegistrationIds.MoveMonitorCommit,
                    ToolRegistrationIds.MoveMovableCommit
                }));
            builder.Add(new ProposalRegistration<EntityPriorityProposal>(
                ToolRegistrationIds.EntityPriorityProposal,
                CommandScope.Entity,
                AuthorityPolicy.AnyReadyPeer,
                new ProposalCodecBinding<EntityPriorityProposal>(
                    "tools.proposal.v1/entity-priority",
                    ToolProposalProtocol.SchemaVersion,
                    ToolProposalProtocol.MaximumBytes,
                    new EntityPriorityProposalCodec()),
                new[] { ToolRegistrationIds.EntityPriorityCommit }));
        }

        public void RegisterExecutions(SyncRegistryBuilder builder)
            => _executions.Register(builder);

        public void RegisterPlanners(HostCommandPlannerRegistryBuilder builder)
            => _planners.Register(builder);

        private static IEnumerable<RegistryId> CellRangeOutputs()
            => new[]
            {
                ToolRegistrationIds.AreaAttackCommit,
                ToolRegistrationIds.AreaCaptureCommit,
                ToolRegistrationIds.CellDragCancelCommit,
                ToolRegistrationIds.CellDragClearCommit,
                ToolRegistrationIds.CellDragDeconstructCommit,
                ToolRegistrationIds.CellDragDisinfectCommit,
                ToolRegistrationIds.CellDragEmptyPipeCommit,
                ToolRegistrationIds.CellDragHarvestCommit,
                ToolRegistrationIds.CellDragMopCommit,
                ToolRegistrationIds.CellDragPrioritizeCommit,
                ToolRegistrationIds.DisconnectCommit,
                ToolRegistrationIds.DigCommit
            };

        private static IEnumerable<RegistryId> BuildingLifecycleOutputs()
            => new[]
            {
                ToolRegistrationIds.BuildingQueueDeconstructionCommit,
                ToolRegistrationIds.BuildingCancelDeconstructionCommit,
                ToolRegistrationIds.BuildingCancelConstructionCommit
            };
    }
}
