using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.U59.Harmony;

namespace ONI_Together.Multiplayer.GameBridge.U59.Composition
{
    internal static class U59ProductionIngressCatalog
    {
        internal static ToolHarmonyIngressBindings BindTools(
            U59HarmonyTargetCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var routes = new[]
            {
                ToolRoute("tool.attack", U59ToolRegistrationIds.CellRangeProposal,
                    U59ToolRegistrationIds.AreaAttackCommit),
                ToolRoute("tool.capture", U59ToolRegistrationIds.CellRangeProposal,
                    U59ToolRegistrationIds.AreaCaptureCommit),
                ToolRoute("tool.build", U59ToolRegistrationIds.BuildProposal,
                    U59ToolRegistrationIds.BuildCommit),
                ToolRoute("tool.utility-build", U59ToolRegistrationIds.BuildProposal,
                    U59ToolRegistrationIds.BuildCommit),
                ToolRoute("tool.cancel", U59ToolRegistrationIds.CellRangeProposal,
                    U59ToolRegistrationIds.CellDragCancelCommit),
                ToolRoute("tool.clear", U59ToolRegistrationIds.CellRangeProposal,
                    U59ToolRegistrationIds.CellDragClearCommit),
                ToolRoute("tool.deconstruct", U59ToolRegistrationIds.CellRangeProposal,
                    U59ToolRegistrationIds.CellDragDeconstructCommit),
                ToolRoute("tool.disinfect", U59ToolRegistrationIds.CellRangeProposal,
                    U59ToolRegistrationIds.CellDragDisinfectCommit),
                ToolRoute("tool.empty-pipe", U59ToolRegistrationIds.CellRangeProposal,
                    U59ToolRegistrationIds.CellDragEmptyPipeCommit),
                ToolRoute("tool.harvest", U59ToolRegistrationIds.CellRangeProposal,
                    U59ToolRegistrationIds.CellDragHarvestCommit),
                ToolRoute("tool.mop", U59ToolRegistrationIds.CellRangeProposal,
                    U59ToolRegistrationIds.CellDragMopCommit),
                ToolRoute("tool.prioritize", U59ToolRegistrationIds.CellRangeProposal,
                    U59ToolRegistrationIds.CellDragPrioritizeCommit),
                ToolRoute("tool.copy-settings", U59ToolRegistrationIds.CopySettingsProposal,
                    U59ToolRegistrationIds.CopySettingsCommit),
                ToolRoute("tool.disconnect", U59ToolRegistrationIds.CellRangeProposal,
                    U59ToolRegistrationIds.DisconnectCommit),
                ToolRoute("tool.dig", U59ToolRegistrationIds.CellRangeProposal,
                    U59ToolRegistrationIds.DigCommit),
                ToolRoute("building.queue-deconstruction",
                    U59ToolRegistrationIds.BuildingLifecycleProposal,
                    U59ToolRegistrationIds.BuildingQueueDeconstructionCommit),
                ToolRoute("building.cancel-deconstruction",
                    U59ToolRegistrationIds.BuildingLifecycleProposal,
                    U59ToolRegistrationIds.BuildingCancelDeconstructionCommit),
                ToolRoute("building.cancel-construction",
                    U59ToolRegistrationIds.BuildingLifecycleProposal,
                    U59ToolRegistrationIds.BuildingCancelConstructionCommit),
                ToolRoute("tool.move", U59ToolRegistrationIds.MoveProposal,
                    U59ToolRegistrationIds.MoveMonitorCommit),
                ToolRoute("tool.entity-priority",
                    U59ToolRegistrationIds.EntityPriorityProposal,
                    U59ToolRegistrationIds.EntityPriorityCommit)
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

        internal static SocialHarmonyIngressBindings BindSocial(
            U59HarmonyTargetCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var routes = new[]
            {
                SocialRoute("social.schedule.add", SocialContractIds.ScheduleAddProposal,
                    SocialContractIds.ScheduleAddCommit),
                SocialRoute("social.schedule.assignment", SocialContractIds.ScheduleAssignmentProposal,
                    SocialContractIds.ScheduleAssignmentCommit),
                SocialRoute("social.schedule.shift", SocialContractIds.ScheduleRowProposal,
                    SocialContractIds.ScheduleRowCommit,
                    SocialContractIds.ScheduleShiftProposalReturnAdapter),
                SocialRoute("social.schedule.rotate", SocialContractIds.ScheduleRowProposal,
                    SocialContractIds.ScheduleRowCommit),
                SocialRoute("social.schedule.duplicate", SocialContractIds.ScheduleAddProposal,
                    SocialContractIds.ScheduleAddCommit),
                SocialRoute("social.schedule.delete", SocialContractIds.ScheduleDeleteProposal,
                    SocialContractIds.ScheduleDeleteCommit),
                SocialRoute("social.schedule.delete-click", SocialContractIds.ScheduleDeleteProposal,
                    SocialContractIds.ScheduleDeleteCommit),
                SocialRoute("social.schedule.duplicate-row", SocialContractIds.ScheduleRowProposal,
                    SocialContractIds.ScheduleRowCommit),
                SocialRoute("social.schedule.remove-row", SocialContractIds.ScheduleRowProposal,
                    SocialContractIds.ScheduleRowCommit),
                SocialRoute("social.schedule.name", SocialContractIds.ScheduleDetailsProposal,
                    SocialContractIds.ScheduleDetailsCommit),
                SocialRoute("social.schedule.alarm", SocialContractIds.ScheduleDetailsProposal,
                    SocialContractIds.ScheduleDetailsCommit),
                SocialRoute("social.schedule.paint", SocialContractIds.ScheduleBlockProposal,
                    SocialContractIds.ScheduleBlockCommit,
                    SocialContractIds.SchedulePaintProposalReturnAdapter),
                SocialRoute("social.schedule.reset", SocialContractIds.ScheduleRowProposal,
                    SocialContractIds.ScheduleRowCommit),
                SocialRoute("social.policy.outfit-name",
                    SocialContractIds.OutfitTemplateMutationProposal,
                    SocialContractIds.OutfitTemplateMutationCommit),
                SocialRoute("social.policy.outfit-delete",
                    SocialContractIds.OutfitTemplateMutationProposal,
                    SocialContractIds.OutfitTemplateMutationCommit)
            };
            var bindings = new List<HarmonyIngressBinding>(routes.Length + 2)
            {
                catalog.Bind(
                    "social.policy.consumable",
                    catalog.Describe("social.policy.consumable"),
                    new[]
                    {
                        new HarmonyIngressRoute(
                            SocialContractIds.ConsumableDefaultProposal,
                            SocialContractIds.ConsumableDefaultCommit),
                        new HarmonyIngressRoute(
                            SocialContractIds.ConsumableMinionProposal,
                            SocialContractIds.ConsumableMinionCommit)
                    }),
                catalog.Bind(
                    "social.policy.outfit-items",
                    catalog.Describe("social.policy.outfit-items"),
                    new[]
                    {
                        new HarmonyIngressRoute(
                            SocialContractIds.MinionOutfitProposal,
                            SocialContractIds.MinionOutfitCommit),
                        new HarmonyIngressRoute(
                            SocialContractIds.OutfitTemplateWriteProposal,
                            SocialContractIds.OutfitTemplateWriteCommit)
                    })
            };
            foreach (SocialIngressRoute route in routes)
            {
                bindings.Add(catalog.Bind(
                    route.TargetId,
                    catalog.Describe(route.TargetId, route.ReturnAdapterId),
                    route.ProposalId,
                    route.ExecutionId));
            }
            return new SocialHarmonyIngressBindings(bindings);
        }

        private static ToolIngressRoute ToolRoute(
            string targetId,
            ProposalRegistryId proposalId,
            RegistryId executionId)
            => new(targetId, proposalId, executionId);

        private static SocialIngressRoute SocialRoute(
            string targetId,
            ProposalRegistryId proposalId,
            RegistryId executionId,
            string returnAdapterId = "")
            => new(targetId, proposalId, executionId, returnAdapterId);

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

        private sealed class SocialIngressRoute
        {
            internal string TargetId { get; }
            internal ProposalRegistryId ProposalId { get; }
            internal RegistryId ExecutionId { get; }
            internal string ReturnAdapterId { get; }

            internal SocialIngressRoute(
                string targetId,
                ProposalRegistryId proposalId,
                RegistryId executionId,
                string returnAdapterId)
            {
                TargetId = targetId;
                ProposalId = proposalId;
                ExecutionId = executionId;
                ReturnAdapterId = returnAdapterId;
            }
        }
    }
}
