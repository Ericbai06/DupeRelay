using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.GameBridge.Social
{
    public static class SocialContractIds
    {
        public const string SchedulePaintProposalReturnAdapter =
            "social.schedule-paint.proposal-return.v1";
        public const string ScheduleShiftProposalReturnAdapter =
            "social.schedule-shift.proposal-return.v1";

        public static readonly ProposalRegistryId ImmigrationSelectionProposal = new("social.immigration-selection.proposal.v1");
        public static readonly ProposalRegistryId ImmigrationReshuffleProposal = new("social.immigration-reshuffle.proposal.v1");
        public static readonly ProposalRegistryId ScheduleAddProposal = new("social.schedule-add.proposal.v1");
        public static readonly ProposalRegistryId ScheduleDeleteProposal = new("social.schedule-delete.proposal.v1");
        public static readonly ProposalRegistryId ScheduleBlockProposal = new("social.schedule-block.proposal.v1");
        public static readonly ProposalRegistryId ScheduleDetailsProposal = new("social.schedule-details.proposal.v1");
        public static readonly ProposalRegistryId ScheduleRowProposal = new("social.schedule-row.proposal.v1");
        public static readonly ProposalRegistryId ScheduleAssignmentProposal = new("social.schedule-assignment.proposal.v1");
        public static readonly ProposalRegistryId MinionOutfitProposal = new("social.minion-outfit.proposal.v1");
        public static readonly ProposalRegistryId OutfitTemplateWriteProposal = new("social.outfit-template-write.proposal.v1");
        public static readonly ProposalRegistryId OutfitTemplateMutationProposal = new("social.outfit-template-mutation.proposal.v1");
        public static readonly ProposalRegistryId ConsumableDefaultProposal = new("social.consumable-default.proposal.v1");
        public static readonly ProposalRegistryId ConsumableMinionProposal = new("social.consumable-minion.proposal.v1");
        public static readonly ProposalRegistryId DuplicantPriorityProposal = new("social.duplicant-priority.proposal.v1");
        public static readonly ProposalRegistryId SkillHatProposal = new("social.skill-hat.proposal.v1");
        public static readonly ProposalRegistryId SkillMasteryProposal = new("social.skill-mastery.proposal.v1");

        public static readonly RegistryId ImmigrationSelectionCommit = new("social.immigration-selection.commit.v1");
        public static readonly RegistryId ImmigrantOfferCommit = new("social.immigrant-offer.commit.v1");
        public static readonly RegistryId ScheduleAddCommit = new("social.schedule-add.commit.v1");
        public static readonly RegistryId ScheduleDeleteCommit = new("social.schedule-delete.commit.v1");
        public static readonly RegistryId ScheduleBlockCommit = new("social.schedule-block.commit.v1");
        public static readonly RegistryId ScheduleDetailsCommit = new("social.schedule-details.commit.v1");
        public static readonly RegistryId ScheduleRowCommit = new("social.schedule-row.commit.v1");
        public static readonly RegistryId ScheduleAssignmentCommit = new("social.schedule-assignment.commit.v1");
        public static readonly RegistryId MinionOutfitCommit = new("social.minion-outfit.commit.v1");
        public static readonly RegistryId OutfitTemplateWriteCommit = new("social.outfit-template-write.commit.v1");
        public static readonly RegistryId OutfitTemplateMutationCommit = new("social.outfit-template-mutation.commit.v1");
        public static readonly RegistryId ConsumableDefaultCommit = new("social.consumable-default.commit.v1");
        public static readonly RegistryId ConsumableMinionCommit = new("social.consumable-minion.commit.v1");
        public static readonly RegistryId DuplicantPriorityCommit = new("social.duplicant-priority.commit.v1");
        public static readonly RegistryId SkillHatCommit = new("social.skill-hat.commit.v1");
        public static readonly RegistryId SkillMasteryCommit = new("social.skill-mastery.commit.v1");
    }
}
