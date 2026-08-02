using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Social
{
    public sealed class SocialProposalCatalog
    {
        public void Register(ProposalRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            RegisterSchedules(builder);
            RegisterPolicies(builder);
        }

        public void RegisterSchedules(ProposalRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            Add<ScheduleAddProposal>(builder, SocialContractIds.ScheduleAddProposal, CommandScope.Global, SocialContractIds.ScheduleAddCommit);
            Add<ScheduleDeleteProposal>(builder, SocialContractIds.ScheduleDeleteProposal, CommandScope.Global, SocialContractIds.ScheduleDeleteCommit);
            Add<ScheduleBlockProposal>(builder, SocialContractIds.ScheduleBlockProposal, CommandScope.Global, SocialContractIds.ScheduleBlockCommit);
            Add<ScheduleDetailsProposal>(builder, SocialContractIds.ScheduleDetailsProposal, CommandScope.Global, SocialContractIds.ScheduleDetailsCommit);
            Add<ScheduleRowProposal>(builder, SocialContractIds.ScheduleRowProposal, CommandScope.Global, SocialContractIds.ScheduleRowCommit);
            Add<ScheduleAssignmentProposal>(builder, SocialContractIds.ScheduleAssignmentProposal, CommandScope.Entity, SocialContractIds.ScheduleAssignmentCommit);
        }

        public void RegisterPolicies(ProposalRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            Add<MinionOutfitProposal>(builder, SocialContractIds.MinionOutfitProposal, CommandScope.Entity, SocialContractIds.MinionOutfitCommit);
            Add<OutfitTemplateWriteProposal>(builder, SocialContractIds.OutfitTemplateWriteProposal, CommandScope.Global, SocialContractIds.OutfitTemplateWriteCommit);
            Add<OutfitTemplateMutationProposal>(builder, SocialContractIds.OutfitTemplateMutationProposal, CommandScope.Global, SocialContractIds.OutfitTemplateMutationCommit);
            Add<ConsumableDefaultProposal>(builder, SocialContractIds.ConsumableDefaultProposal, CommandScope.Global, SocialContractIds.ConsumableDefaultCommit);
            Add<ConsumableMinionProposal>(builder, SocialContractIds.ConsumableMinionProposal, CommandScope.Entity, SocialContractIds.ConsumableMinionCommit);
            Add<DuplicantPriorityProposal>(builder, SocialContractIds.DuplicantPriorityProposal, CommandScope.Entity, SocialContractIds.DuplicantPriorityCommit);
            Add<SkillHatProposal>(builder, SocialContractIds.SkillHatProposal, CommandScope.Entity, SocialContractIds.SkillHatCommit);
            Add<SkillMasteryProposal>(builder, SocialContractIds.SkillMasteryProposal, CommandScope.Entity, SocialContractIds.SkillMasteryCommit);
        }

        private static void Add<TProposal>(
            ProposalRegistryBuilder builder,
            ProposalRegistryId id,
            CommandScope scope,
            RegistryId output)
            where TProposal : ICommandProposal
            => builder.Add(new ProposalRegistration<TProposal>(
                id, scope, AuthorityPolicy.AnyReadyPeer,
                new ProposalCodecBinding<TProposal>(
                    "social.canonical-json.v1/" + typeof(TProposal).Name,
                    SocialCanonicalValueWire.SchemaVersion,
                    SocialCanonicalValueWire.MaximumBytes,
                    new SocialProposalCodec<TProposal>()),
                new[] { output }));
    }
}
