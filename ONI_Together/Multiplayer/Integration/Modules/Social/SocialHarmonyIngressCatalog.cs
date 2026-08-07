using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;

namespace ONI_Together.Multiplayer.Integration.Modules.Social
{
    internal static class SocialHarmonyIngressCatalog
    {
        internal static SocialHarmonyIngressBindings Bind(NativeHarmonyTargetCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var routes = new[]
            {
                Route("social.schedule.add", SocialContractIds.ScheduleAddProposal,
                    SocialContractIds.ScheduleAddCommit),
                Route("social.schedule.assignment", SocialContractIds.ScheduleAssignmentProposal,
                    SocialContractIds.ScheduleAssignmentCommit),
                Route("social.schedule.shift", SocialContractIds.ScheduleRowProposal,
                    SocialContractIds.ScheduleRowCommit,
                    SocialContractIds.ScheduleShiftProposalReturnAdapter),
                Route("social.schedule.rotate", SocialContractIds.ScheduleRowProposal,
                    SocialContractIds.ScheduleRowCommit),
                Route("social.schedule.duplicate", SocialContractIds.ScheduleAddProposal,
                    SocialContractIds.ScheduleAddCommit),
                Route("social.schedule.delete", SocialContractIds.ScheduleDeleteProposal,
                    SocialContractIds.ScheduleDeleteCommit),
                Route("social.schedule.delete-click", SocialContractIds.ScheduleDeleteProposal,
                    SocialContractIds.ScheduleDeleteCommit),
                Route("social.schedule.duplicate-row", SocialContractIds.ScheduleRowProposal,
                    SocialContractIds.ScheduleRowCommit),
                Route("social.schedule.remove-row", SocialContractIds.ScheduleRowProposal,
                    SocialContractIds.ScheduleRowCommit),
                Route("social.schedule.name", SocialContractIds.ScheduleDetailsProposal,
                    SocialContractIds.ScheduleDetailsCommit),
                Route("social.schedule.alarm", SocialContractIds.ScheduleDetailsProposal,
                    SocialContractIds.ScheduleDetailsCommit),
                Route("social.schedule.paint", SocialContractIds.ScheduleBlockProposal,
                    SocialContractIds.ScheduleBlockCommit,
                    SocialContractIds.SchedulePaintProposalReturnAdapter),
                Route("social.schedule.reset", SocialContractIds.ScheduleRowProposal,
                    SocialContractIds.ScheduleRowCommit),
                Route("social.policy.outfit-name",
                    SocialContractIds.OutfitTemplateMutationProposal,
                    SocialContractIds.OutfitTemplateMutationCommit),
                Route("social.policy.outfit-delete",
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

        private static SocialIngressRoute Route(
            string targetId,
            ProposalRegistryId proposalId,
            RegistryId executionId,
            string returnAdapterId = "")
            => new(targetId, proposalId, executionId, returnAdapterId);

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
