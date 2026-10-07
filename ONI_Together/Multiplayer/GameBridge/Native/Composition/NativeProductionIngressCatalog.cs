using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;

namespace ONI_Together.Multiplayer.GameBridge.Native.Composition
{
    internal static class NativeProductionIngressCatalog
    {
        internal static ToolHarmonyIngressBindings BindTools(
            NativeHarmonyTargetCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var routes = new[]
            {
                ToolRoute("tool.attack", NativeToolRegistrationIds.CellRangeProposal,
                    NativeToolRegistrationIds.AreaAttackCommit),
                ToolRoute("tool.capture", NativeToolRegistrationIds.CellRangeProposal,
                    NativeToolRegistrationIds.AreaCaptureCommit),
                ToolRoute("tool.build", NativeToolRegistrationIds.BuildProposal,
                    NativeToolRegistrationIds.BuildCommit),
                ToolRoute("tool.utility-build", NativeToolRegistrationIds.BuildProposal,
                    NativeToolRegistrationIds.BuildCommit),
                ToolRoute("tool.cancel", NativeToolRegistrationIds.CellRangeProposal,
                    NativeToolRegistrationIds.CellDragCancelCommit),
                ToolRoute("tool.clear", NativeToolRegistrationIds.CellRangeProposal,
                    NativeToolRegistrationIds.CellDragClearCommit),
                ToolRoute("tool.deconstruct", NativeToolRegistrationIds.CellRangeProposal,
                    NativeToolRegistrationIds.CellDragDeconstructCommit),
                ToolRoute("tool.disinfect", NativeToolRegistrationIds.CellRangeProposal,
                    NativeToolRegistrationIds.CellDragDisinfectCommit),
                ToolRoute("tool.empty-pipe", NativeToolRegistrationIds.CellRangeProposal,
                    NativeToolRegistrationIds.CellDragEmptyPipeCommit),
                ToolRoute("tool.harvest", NativeToolRegistrationIds.CellRangeProposal,
                    NativeToolRegistrationIds.CellDragHarvestCommit),
                ToolRoute("tool.mop", NativeToolRegistrationIds.CellRangeProposal,
                    NativeToolRegistrationIds.CellDragMopCommit),
                ToolRoute("tool.prioritize", NativeToolRegistrationIds.CellRangeProposal,
                    NativeToolRegistrationIds.CellDragPrioritizeCommit),
                ToolRoute("tool.copy-settings", NativeToolRegistrationIds.CopySettingsProposal,
                    NativeToolRegistrationIds.CopySettingsCommit),
                ToolRoute("tool.disconnect", NativeToolRegistrationIds.CellRangeProposal,
                    NativeToolRegistrationIds.DisconnectCommit),
                ToolRoute("tool.dig", NativeToolRegistrationIds.CellRangeProposal,
                    NativeToolRegistrationIds.DigCommit),
                ToolRoute("building.queue-deconstruction",
                    NativeToolRegistrationIds.BuildingLifecycleProposal,
                    NativeToolRegistrationIds.BuildingQueueDeconstructionCommit),
                ToolRoute("building.cancel-deconstruction",
                    NativeToolRegistrationIds.BuildingLifecycleProposal,
                    NativeToolRegistrationIds.BuildingCancelDeconstructionCommit),
                ToolRoute("building.cancel-construction",
                    NativeToolRegistrationIds.BuildingLifecycleProposal,
                    NativeToolRegistrationIds.BuildingCancelConstructionCommit),
                ToolRoute("tool.move", NativeToolRegistrationIds.MoveProposal,
                    NativeToolRegistrationIds.MoveMonitorCommit),
                ToolRoute("tool.entity-priority",
                    NativeToolRegistrationIds.EntityPriorityProposal,
                    NativeToolRegistrationIds.EntityPriorityCommit)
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
            NativeHarmonyTargetCatalog catalog)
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
                    SocialContractIds.OutfitTemplateMutationCommit),
                SocialRoute("social.policy.duplicant-priority",
                    SocialContractIds.DuplicantPriorityProposal,
                    SocialContractIds.DuplicantPriorityCommit),
                SocialRoute("social.policy.skill-mastery",
                    SocialContractIds.SkillMasteryProposal,
                    SocialContractIds.SkillMasteryCommit)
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
