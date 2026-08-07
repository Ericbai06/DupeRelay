using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;

namespace ONI_Together.Multiplayer.Integration.Modules.Tools
{
    internal static class ToolsHarmonyIngressCatalog
    {
        internal static ToolHarmonyIngressBindings Bind(
            NativeHarmonyTargetCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var routes = new[]
            {
                Route("tool.attack", ToolRegistrationIds.CellRangeProposal,
                    ToolRegistrationIds.AreaAttackCommit),
                Route("tool.capture", ToolRegistrationIds.CellRangeProposal,
                    ToolRegistrationIds.AreaCaptureCommit),
                Route("tool.build", ToolRegistrationIds.BuildProposal,
                    ToolRegistrationIds.BuildCommit),
                Route("tool.utility-build", ToolRegistrationIds.BuildProposal,
                    ToolRegistrationIds.BuildCommit),
                Route("tool.cancel", ToolRegistrationIds.CellRangeProposal,
                    ToolRegistrationIds.CellDragCancelCommit),
                Route("tool.clear", ToolRegistrationIds.CellRangeProposal,
                    ToolRegistrationIds.CellDragClearCommit),
                Route("tool.deconstruct", ToolRegistrationIds.CellRangeProposal,
                    ToolRegistrationIds.CellDragDeconstructCommit),
                Route("tool.disinfect", ToolRegistrationIds.CellRangeProposal,
                    ToolRegistrationIds.CellDragDisinfectCommit),
                Route("tool.empty-pipe", ToolRegistrationIds.CellRangeProposal,
                    ToolRegistrationIds.CellDragEmptyPipeCommit),
                Route("tool.harvest", ToolRegistrationIds.CellRangeProposal,
                    ToolRegistrationIds.CellDragHarvestCommit),
                Route("tool.mop", ToolRegistrationIds.CellRangeProposal,
                    ToolRegistrationIds.CellDragMopCommit),
                Route("tool.prioritize", ToolRegistrationIds.CellRangeProposal,
                    ToolRegistrationIds.CellDragPrioritizeCommit),
                Route("tool.copy-settings", ToolRegistrationIds.CopySettingsProposal,
                    ToolRegistrationIds.CopySettingsCommit),
                Route("tool.disconnect", ToolRegistrationIds.CellRangeProposal,
                    ToolRegistrationIds.DisconnectCommit),
                Route("tool.dig", ToolRegistrationIds.CellRangeProposal,
                    ToolRegistrationIds.DigCommit),
                Route("building.queue-deconstruction",
                    ToolRegistrationIds.BuildingLifecycleProposal,
                    ToolRegistrationIds.BuildingQueueDeconstructionCommit),
                Route("building.cancel-deconstruction",
                    ToolRegistrationIds.BuildingLifecycleProposal,
                    ToolRegistrationIds.BuildingCancelDeconstructionCommit),
                Route("building.cancel-construction",
                    ToolRegistrationIds.BuildingLifecycleProposal,
                    ToolRegistrationIds.BuildingCancelConstructionCommit),
                Route("tool.move", ToolRegistrationIds.MoveProposal,
                    ToolRegistrationIds.MoveMonitorCommit)
            };
            var bindings = new List<HarmonyIngressBinding>(routes.Length);
            foreach (ToolIngressRoute route in routes)
            {
                string returnAdapter = route.TargetId == "tool.dig"
                    ? ToolContractIds.DigProposalReturnAdapter
                    : string.Empty;
                bindings.Add(catalog.Bind(
                    route.TargetId,
                    catalog.Describe(route.TargetId, returnAdapter),
                    route.ProposalId,
                    route.ExecutionId));
            }
            return new ToolHarmonyIngressBindings(bindings);
        }

        private static ToolIngressRoute Route(
            string targetId,
            ProposalRegistryId proposalId,
            RegistryId executionId)
            => new(targetId, proposalId, executionId);

        private sealed class ToolIngressRoute
        {
            internal string TargetId { get; }
            internal ProposalRegistryId ProposalId { get; }
            internal RegistryId ExecutionId { get; }

            internal ToolIngressRoute(
                string targetId,
                ProposalRegistryId proposalId,
                RegistryId executionId)
            {
                TargetId = targetId;
                ProposalId = proposalId;
                ExecutionId = executionId;
            }
        }
    }
}
