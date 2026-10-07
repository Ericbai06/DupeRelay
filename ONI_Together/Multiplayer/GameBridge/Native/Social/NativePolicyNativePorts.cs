using System;
using System.Linq;
using Database;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Harmony;

namespace ONI_Together.Multiplayer.GameBridge.Native.Social
{
    public sealed class NativePolicyNativePorts :
        IOutfitNativePort,
        IConsumablePolicyNativePort,
        IDuplicantPolicyNativePort
    {
        private readonly NativeTargetHandlePort _targets;
        private readonly IHarmonyExecutionPermitIssuer _permits;
        private readonly SocialHarmonyIngressBindings _ingress;

        public NativePolicyNativePorts(
            NativeTargetHandlePort targets,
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
                throw new InvalidOperationException("Native outfit template type conflicts with the commit.");
            WriteOutfit(target, type, commit.Outfit);
        }

        public void MutateTemplate(OutfitTemplateMutationCommit commit)
        {
            Option<ClothingOutfitTarget> option = ClothingOutfitTarget.TryFromTemplateId(commit.OutfitId);
            if (!option.HasValue)
            {
                if (commit.Kind == OutfitTemplateMutationKind.Delete) return;
                throw new InvalidOperationException("Native outfit template is unavailable.");
            }
            ClothingOutfitTarget target = option.Value;
            if (target.OutfitType != ParseOutfitType(commit.OutfitType)
                || !target.Is<ClothingOutfitTarget.UserAuthoredTemplate>())
                throw new InvalidOperationException("Native outfit template identity conflicts with the commit.");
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
                ?? throw new InvalidOperationException("Native minion has no ConsumableConsumer.");
            consumer.SetPermitted(
                commit.ConsumableId,
                commit.Value is ConsumablePermissionValue.Permitted
                    or ConsumablePermissionValue.ConditionalGroup);
        }

        public void SetPriority(DuplicantPriorityCommit commit, ResolvedEntityTarget minion)
        {
            ChoreConsumer consumer = _targets.Require(minion).GetComponent<ChoreConsumer>()
                ?? throw new InvalidOperationException("Native minion has no ChoreConsumer.");
            ChoreGroup group = Db.Get().ChoreGroups.resources.Find(
                item => item.Id == commit.ChoreGroupId)
                ?? throw new InvalidOperationException("Unknown Native chore group.");
            // Native reset writes stored priorities even for groups disabled by
            // traits. The trait still prevents chores; preserve that setter
            // behavior for every ordered UI or agent intent.
            using IDisposable permit = _permits.PermitExecution(_ingress.DuplicantPriority);
            consumer.SetPersonalPriority(group, commit.Priority);
        }

        public void SetSkillHat(SkillHatCommit commit, ResolvedEntityTarget minion)
        {
            MinionResume resume = RequireResume(minion);
            if (commit.TargetHat.Length != 0
                && !resume.GetAllHats().Any(hat => string.Equals(
                    hat.Hat, commit.TargetHat, StringComparison.Ordinal)))
                throw new InvalidOperationException("Unknown Native skill hat.");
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
            NativeSkillMasteryEligibility.RequireAvailableSkill(resume, commit.SkillId);
            if (resume.HasMasteredSkill(commit.SkillId)) return;
            MinionResume.SkillMasteryConditions[] conditions =
                resume.GetSkillMasteryConditions(commit.SkillId);
            // Earlier ordered commands may have consumed the same skill point.
            // A stale purchase has no effects; both peers advance the command
            // sequence without attempting an invalid or duplicate mutation.
            if (!resume.CanMasterSkill(conditions)) return;
            using IDisposable permit = _permits.PermitExecution(_ingress.SkillMastery);
            resume.MasterSkill(commit.SkillId);
        }

        private MinionResume RequireResume(ResolvedEntityTarget minion)
            => _targets.Require(minion).GetComponent<MinionResume>()
                ?? throw new InvalidOperationException("Native minion has no MinionResume.");

        private static ClothingOutfitUtility.OutfitType ParseOutfitType(string value)
        {
            if (!Enum.TryParse(value, false, out ClothingOutfitUtility.OutfitType type)
                || type < 0 || type >= ClothingOutfitUtility.OutfitType.LENGTH)
                throw new InvalidOperationException("Unknown Native outfit type.");
            return type;
        }

        private void WriteOutfit(
            ClothingOutfitTarget target,
            ClothingOutfitUtility.OutfitType type,
            OutfitStateValue outfit)
        {
            if (!target.CanWriteItems)
                throw new InvalidOperationException("Native outfit target is read-only.");
            foreach (string itemId in outfit.ItemIds)
            {
                Database.ClothingItemResource item = Db.Get().Permits.ClothingItems.TryGet(itemId);
                if (item == null || item.outfitType != type)
                    throw new InvalidOperationException("Native outfit item conflicts with outfit type.");
            }
            using IDisposable permit = _permits.PermitExecution(_ingress.OutfitItems);
            target.WriteItems(type, outfit.ItemIds.ToArray());
        }
    }
}
