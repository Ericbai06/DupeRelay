using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.Multiplayer.GameBridge.Social
{
    public sealed class MinionOutfitProposal : ICommandProposal
    {
        public SyncTargetId MinionTarget { get; }
        public OutfitStateValue Outfit { get; }
        public MinionOutfitProposal(SyncTargetId minionTarget, OutfitStateValue outfit)
        {
            if (minionTarget?.Scope != CommandScope.Entity)
                throw new ArgumentException("A lifecycle-bound entity target is required.", nameof(minionTarget));
            if (outfit == null) throw new ArgumentNullException(nameof(outfit));
            MinionTarget = minionTarget; Outfit = outfit;
        }
    }

    public sealed class OutfitTemplateWriteProposal : ICommandProposal
    {
        public string OutfitId { get; }
        public OutfitStateValue Outfit { get; }
        public OutfitTemplateWriteProposal(string outfitId, OutfitStateValue outfit)
        {
            if (string.IsNullOrWhiteSpace(outfitId))
                throw new ArgumentException("Outfit id is required.", nameof(outfitId));
            if (outfit == null) throw new ArgumentNullException(nameof(outfit));
            OutfitId = outfitId; Outfit = outfit;
        }
    }

    public sealed class OutfitTemplateMutationProposal : ICommandProposal
    {
        public OutfitTemplateMutationKind Kind { get; }
        public string OutfitType { get; }
        public string OutfitId { get; }
        public string NewOutfitId { get; }
        public OutfitTemplateMutationProposal(OutfitTemplateMutationKind kind, string outfitType, string outfitId, string newOutfitId)
        {
            if (!Enum.IsDefined(typeof(OutfitTemplateMutationKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (string.IsNullOrWhiteSpace(outfitType) || string.IsNullOrWhiteSpace(outfitId))
                throw new ArgumentException("Outfit type and id are required.");
            if (kind == OutfitTemplateMutationKind.Rename
                && (string.IsNullOrWhiteSpace(newOutfitId) || newOutfitId == outfitId))
                throw new ArgumentException("Rename requires a different destination id.", nameof(newOutfitId));
            if (kind == OutfitTemplateMutationKind.Delete && !string.IsNullOrEmpty(newOutfitId))
                throw new ArgumentException("Delete cannot carry a destination id.", nameof(newOutfitId));
            Kind = kind; OutfitType = outfitType; OutfitId = outfitId; NewOutfitId = newOutfitId ?? string.Empty;
        }
    }

    public sealed class ConsumableDefaultProposal : ICommandProposal
    {
        public string ConsumableId { get; }
        public ConsumablePermissionValue Value { get; }
        public ConsumableDefaultProposal(string consumableId, ConsumablePermissionValue value)
        {
            ConsumableDefaultCommit.RequireConsumable(consumableId, value);
            ConsumableId = consumableId; Value = value;
        }
    }

    public sealed class ConsumableMinionProposal : ICommandProposal
    {
        public SyncTargetId MinionTarget { get; }
        public string ConsumableId { get; }
        public ConsumablePermissionValue Value { get; }
        public ConsumableMinionProposal(SyncTargetId minionTarget, string consumableId, ConsumablePermissionValue value)
        {
            if (minionTarget?.Scope != CommandScope.Entity)
                throw new ArgumentException("Consumable override requires a minion target.", nameof(minionTarget));
            ConsumableDefaultCommit.RequireConsumable(consumableId, value);
            MinionTarget = minionTarget; ConsumableId = consumableId; Value = value;
        }
    }

    public sealed class DuplicantPriorityProposal : ICommandProposal
    {
        public SyncTargetId MinionTarget { get; }
        public string ChoreGroupId { get; }
        public int Priority { get; }
        public DuplicantPriorityProposal(SyncTargetId minionTarget, string choreGroupId, int priority)
        {
            if (minionTarget?.Scope != CommandScope.Entity)
                throw new ArgumentException("Duplicant priority requires an entity target.", nameof(minionTarget));
            if (string.IsNullOrWhiteSpace(choreGroupId))
                throw new ArgumentException("Chore group id is required.", nameof(choreGroupId));
            if (priority < 0 || priority > 5)
                throw new ArgumentOutOfRangeException(nameof(priority));
            MinionTarget = minionTarget; ChoreGroupId = choreGroupId; Priority = priority;
        }
    }

    public sealed class SkillHatProposal : ICommandProposal
    {
        public SyncTargetId MinionTarget { get; }
        public string TargetHat { get; }
        public SkillHatProposal(SyncTargetId minionTarget, string targetHat)
        {
            _ = new SkillHatCommit(minionTarget, targetHat);
            MinionTarget = minionTarget; TargetHat = targetHat;
        }
    }

    public sealed class SkillMasteryProposal : ICommandProposal
    {
        public SyncTargetId MinionTarget { get; }
        public string SkillId { get; }
        public SkillMasteryProposal(SyncTargetId minionTarget, string skillId)
        {
            _ = new SkillMasteryCommit(minionTarget, skillId);
            MinionTarget = minionTarget; SkillId = skillId;
        }
    }

    public interface ISkillMasteryPlanningPort
    {
        void ValidateMastery(SyncTargetId target, string skillId);
    }

    public sealed class PolicyPlannerCatalog
    {
        private readonly IPolicyRevisionPlanningPort _revisions;
        private readonly ISkillMasteryPlanningPort _skills;
        public PolicyPlannerCatalog(IPolicyRevisionPlanningPort revisions, ISkillMasteryPlanningPort skills)
        {
            _revisions = revisions ?? throw new ArgumentNullException(nameof(revisions));
            _skills = skills ?? throw new ArgumentNullException(nameof(skills));
        }
        public void Register(HostCommandPlannerRegistryBuilder builder)
        {
            builder.Add(SocialContractIds.MinionOutfitProposal, new MinionOutfitPlanner(_revisions));
            builder.Add(SocialContractIds.OutfitTemplateWriteProposal, new OutfitWritePlanner(_revisions));
            builder.Add(SocialContractIds.OutfitTemplateMutationProposal, new OutfitMutationPlanner(_revisions));
            builder.Add(SocialContractIds.ConsumableDefaultProposal, new ConsumableDefaultPlanner(_revisions));
            builder.Add(SocialContractIds.ConsumableMinionProposal, new ConsumableMinionPlanner(_revisions));
            builder.Add(SocialContractIds.DuplicantPriorityProposal, new PriorityPlanner(_revisions));
            builder.Add(SocialContractIds.SkillHatProposal, new HatPlanner());
            builder.Add(SocialContractIds.SkillMasteryProposal, new MasteryPlanner(_skills));
        }
        private static HostCommandPlan Plan(RegistryId id, SyncTargetId target, ICommandPayload payload)
            => new(new[] { new PreparedCommand(id, target, payload) });

        private abstract class RevisionPlanner<T> : IHostCommandPlanner<T> where T : ICommandProposal
        {
            protected readonly IPolicyRevisionPlanningPort Revisions;
            protected RevisionPlanner(IPolicyRevisionPlanningPort revisions) => Revisions = revisions;
            public abstract HostCommandPlan Plan(TrustedProposalIngress i, T p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c);
        }
        private sealed class MinionOutfitPlanner : RevisionPlanner<MinionOutfitProposal>
        {
            internal MinionOutfitPlanner(IPolicyRevisionPlanningPort r) : base(r) { }
            public override HostCommandPlan Plan(TrustedProposalIngress i, MinionOutfitProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
                => PolicyPlannerCatalog.Plan(SocialContractIds.MinionOutfitCommit, p.MinionTarget, new MinionOutfitCommit(p.MinionTarget, p.Outfit, Revisions.Reserve(SocialRevisionKeys.ForEntity("minion-outfit", p.MinionTarget), c)));
        }
        private sealed class OutfitWritePlanner : RevisionPlanner<OutfitTemplateWriteProposal>
        {
            internal OutfitWritePlanner(IPolicyRevisionPlanningPort r) : base(r) { }
            public override HostCommandPlan Plan(TrustedProposalIngress i, OutfitTemplateWriteProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
                => PolicyPlannerCatalog.Plan(SocialContractIds.OutfitTemplateWriteCommit, SyncTargetId.Global(), new OutfitTemplateWriteCommit(p.OutfitId, p.Outfit, Revisions.Reserve("outfit-template/" + p.OutfitId, c)));
        }
        private sealed class OutfitMutationPlanner : RevisionPlanner<OutfitTemplateMutationProposal>
        {
            internal OutfitMutationPlanner(IPolicyRevisionPlanningPort r) : base(r) { }
            public override HostCommandPlan Plan(TrustedProposalIngress i, OutfitTemplateMutationProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
                => PolicyPlannerCatalog.Plan(SocialContractIds.OutfitTemplateMutationCommit, SyncTargetId.Global(), new OutfitTemplateMutationCommit(p.Kind, p.OutfitType, p.OutfitId, p.NewOutfitId, Revisions.Reserve("outfit-template/" + p.OutfitId, c)));
        }
        private sealed class ConsumableDefaultPlanner : RevisionPlanner<ConsumableDefaultProposal>
        {
            internal ConsumableDefaultPlanner(IPolicyRevisionPlanningPort r) : base(r) { }
            public override HostCommandPlan Plan(TrustedProposalIngress i, ConsumableDefaultProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
                => PolicyPlannerCatalog.Plan(SocialContractIds.ConsumableDefaultCommit, SyncTargetId.Global(), new ConsumableDefaultCommit(p.ConsumableId, p.Value, Revisions.Reserve("consumable-default/" + p.ConsumableId, c)));
        }
        private sealed class ConsumableMinionPlanner : RevisionPlanner<ConsumableMinionProposal>
        {
            internal ConsumableMinionPlanner(IPolicyRevisionPlanningPort r) : base(r) { }
            public override HostCommandPlan Plan(TrustedProposalIngress i, ConsumableMinionProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
                => PolicyPlannerCatalog.Plan(SocialContractIds.ConsumableMinionCommit, p.MinionTarget, new ConsumableMinionCommit(p.MinionTarget, p.ConsumableId, p.Value, Revisions.Reserve(SocialRevisionKeys.ForEntity("consumable-minion/" + p.ConsumableId, p.MinionTarget), c)));
        }
        private sealed class PriorityPlanner : RevisionPlanner<DuplicantPriorityProposal>
        {
            internal PriorityPlanner(IPolicyRevisionPlanningPort r) : base(r) { }
            public override HostCommandPlan Plan(TrustedProposalIngress i, DuplicantPriorityProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
                => PolicyPlannerCatalog.Plan(SocialContractIds.DuplicantPriorityCommit, p.MinionTarget, new DuplicantPriorityCommit(p.MinionTarget, p.ChoreGroupId, p.Priority, Revisions.Reserve(SocialRevisionKeys.ForEntity("duplicant-priority/" + p.ChoreGroupId, p.MinionTarget), c)));
        }
        private sealed class HatPlanner : IHostCommandPlanner<SkillHatProposal>
        {
            public HostCommandPlan Plan(TrustedProposalIngress i, SkillHatProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
                => PolicyPlannerCatalog.Plan(SocialContractIds.SkillHatCommit, p.MinionTarget, new SkillHatCommit(p.MinionTarget, p.TargetHat));
        }
        private sealed class MasteryPlanner : IHostCommandPlanner<SkillMasteryProposal>
        {
            private readonly ISkillMasteryPlanningPort _skills;
            internal MasteryPlanner(ISkillMasteryPlanningPort skills) => _skills = skills;
            public HostCommandPlan Plan(TrustedProposalIngress i, SkillMasteryProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
            {
                _skills.ValidateMastery(p.MinionTarget, p.SkillId);
                return PolicyPlannerCatalog.Plan(SocialContractIds.SkillMasteryCommit, p.MinionTarget,
                    new SkillMasteryCommit(p.MinionTarget, p.SkillId));
            }
        }
    }
}
