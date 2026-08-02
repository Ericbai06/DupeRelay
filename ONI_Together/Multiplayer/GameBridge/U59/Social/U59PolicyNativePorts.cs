using System;
using System.Linq;
using Database;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Harmony;

namespace ONI_Together.Multiplayer.GameBridge.U59.Social
{
    public sealed class U59PolicyNativePorts :
        IOutfitNativePort,
        IConsumablePolicyNativePort,
        IDuplicantPolicyNativePort
    {
        private readonly U59NativeTargetHandlePort _targets;
        private readonly IHarmonyExecutionPermitIssuer _permits;
        private readonly SocialHarmonyIngressBindings _ingress;

        public U59PolicyNativePorts(
            U59NativeTargetHandlePort targets,
            IHarmonyExecutionPermitIssuer permits,
            SocialHarmonyIngressBindings ingress)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _permits = permits ?? throw new ArgumentNullException(nameof(permits));
            _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
        }

        public void WriteMinion(MinionOutfitCommit commit, ResolvedEntityTarget minion)
        {
            ClothingOutfitUtility.OutfitType type = ParseOutfitType(commit.Outfit.OutfitType);
            var target = ClothingOutfitTarget.FromMinion(type, _targets.Require(minion));
            WriteOutfit(target, type, commit.Outfit);
        }

        public void WriteTemplate(OutfitTemplateWriteCommit commit)
        {
            ClothingOutfitUtility.OutfitType type = ParseOutfitType(commit.Outfit.OutfitType);
            Option<ClothingOutfitTarget> existing = ClothingOutfitTarget.TryFromTemplateId(commit.OutfitId);
            ClothingOutfitTarget target = existing.HasValue
                ? existing.Value
                : ClothingOutfitTarget.ForNewTemplateOutfit(type, commit.OutfitId);
            if (target.OutfitType != type)
                throw new InvalidOperationException("U59 outfit template type conflicts with the commit.");
            WriteOutfit(target, type, commit.Outfit);
        }

        public void MutateTemplate(OutfitTemplateMutationCommit commit)
        {
            Option<ClothingOutfitTarget> option = ClothingOutfitTarget.TryFromTemplateId(commit.OutfitId);
            if (!option.HasValue)
            {
                if (commit.Kind == OutfitTemplateMutationKind.Delete) return;
                throw new InvalidOperationException("U59 outfit template is unavailable.");
            }
            ClothingOutfitTarget target = option.Value;
            if (target.OutfitType != ParseOutfitType(commit.OutfitType)
                || !target.Is<ClothingOutfitTarget.UserAuthoredTemplate>())
                throw new InvalidOperationException("U59 outfit template identity conflicts with the commit.");
            if (commit.Kind == OutfitTemplateMutationKind.Rename)
            {
                using IDisposable permit = _permits.PermitExecution(_ingress.OutfitName);
                target.WriteName(commit.NewOutfitId);
            }
            else
            {
                using IDisposable permit = _permits.PermitExecution(_ingress.OutfitDelete);
                target.Delete();
            }
        }

        public void WriteDefault(ConsumableDefaultCommit commit)
        {
            Tag tag = commit.ConsumableId.ToTag();
            if (commit.Value == ConsumablePermissionValue.Permitted)
                ConsumerManager.instance.DefaultForbiddenTagsList.Remove(tag);
            else
                ConsumerManager.instance.DefaultForbiddenTagsList.Add(tag);
        }

        public void WriteMinion(ConsumableMinionCommit commit, ResolvedEntityTarget minion)
        {
            ConsumableConsumer consumer = _targets.Require(minion)
                .GetComponent<ConsumableConsumer>()
                ?? throw new InvalidOperationException("U59 minion has no ConsumableConsumer.");
            consumer.SetPermitted(
                commit.ConsumableId,
                commit.Value is ConsumablePermissionValue.Permitted
                    or ConsumablePermissionValue.ConditionalGroup);
        }

        public void SetPriority(DuplicantPriorityCommit commit, ResolvedEntityTarget minion)
        {
            ChoreConsumer consumer = _targets.Require(minion).GetComponent<ChoreConsumer>()
                ?? throw new InvalidOperationException("U59 minion has no ChoreConsumer.");
            ChoreGroup group = Db.Get().ChoreGroups.resources.Find(
                item => item.Id == commit.ChoreGroupId)
                ?? throw new InvalidOperationException("Unknown U59 chore group.");
            if (consumer.IsChoreGroupDisabled(group))
                throw new InvalidOperationException("U59 chore group is disabled for this minion.");
            consumer.SetPersonalPriority(group, commit.Priority);
        }

        public void SetSkillHat(SkillHatCommit commit, ResolvedEntityTarget minion)
        {
            MinionResume resume = RequireResume(minion);
            if (commit.TargetHat.Length != 0
                && !resume.GetAllHats().Any(hat => string.Equals(
                    hat.Hat, commit.TargetHat, StringComparison.Ordinal)))
                throw new InvalidOperationException("Unknown U59 skill hat.");
            string targetHat = commit.TargetHat.Length == 0 ? null : commit.TargetHat;
            resume.SetHats(resume.CurrentHat, targetHat);
            if (targetHat == null)
                resume.ApplyTargetHat();
            else if (resume.OwnsHat(targetHat))
                resume.CreateHatChangeChore();
        }

        public void SetSkillMastery(SkillMasteryCommit commit, ResolvedEntityTarget minion)
        {
            MinionResume resume = RequireResume(minion);
            Skill skill = Db.Get().Skills.TryGet(commit.SkillId)
                ?? throw new InvalidOperationException("Unknown U59 skill id.");
            if (skill.deprecated || !Game.IsCorrectDlcActiveForCurrentSave(skill)
                || skill.requiredDuplicantModel != null
                && skill.requiredDuplicantModel != resume.GetIdentity.model)
                throw new InvalidOperationException("U59 skill is unavailable for this minion.");
            if (resume.HasMasteredSkill(commit.SkillId)) return;
            MinionResume.SkillMasteryConditions[] conditions =
                resume.GetSkillMasteryConditions(commit.SkillId);
            if (!resume.CanMasterSkill(conditions))
                throw new InvalidOperationException("U59 skill mastery conditions are not met.");
            resume.MasterSkill(commit.SkillId);
        }

        private MinionResume RequireResume(ResolvedEntityTarget minion)
            => _targets.Require(minion).GetComponent<MinionResume>()
                ?? throw new InvalidOperationException("U59 minion has no MinionResume.");

        private static ClothingOutfitUtility.OutfitType ParseOutfitType(string value)
        {
            if (!Enum.TryParse(value, false, out ClothingOutfitUtility.OutfitType type)
                || type < 0 || type >= ClothingOutfitUtility.OutfitType.LENGTH)
                throw new InvalidOperationException("Unknown U59 outfit type.");
            return type;
        }

        private void WriteOutfit(
            ClothingOutfitTarget target,
            ClothingOutfitUtility.OutfitType type,
            OutfitStateValue outfit)
        {
            if (!target.CanWriteItems)
                throw new InvalidOperationException("U59 outfit target is read-only.");
            foreach (string itemId in outfit.ItemIds)
            {
                Database.ClothingItemResource item = Db.Get().Permits.ClothingItems.TryGet(itemId);
                if (item == null || item.outfitType != type)
                    throw new InvalidOperationException("U59 outfit item conflicts with outfit type.");
            }
            using IDisposable permit = _permits.PermitExecution(_ingress.OutfitItems);
            target.WriteItems(type, outfit.ItemIds.ToArray());
        }
    }
}
