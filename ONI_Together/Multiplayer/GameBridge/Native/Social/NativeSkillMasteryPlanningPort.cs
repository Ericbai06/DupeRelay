using System;
using Database;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Social;

namespace ONI_Together.Multiplayer.GameBridge.Native.Social
{
    internal sealed class NativeSkillMasteryPlanningPort : ISkillMasteryPlanningPort
    {
        private readonly ISocialEntityTargetPort _entities;
        private readonly NativeTargetHandlePort _targets;

        internal NativeSkillMasteryPlanningPort(
            ISocialEntityTargetPort entities, NativeTargetHandlePort targets)
        {
            _entities = entities ?? throw new ArgumentNullException(nameof(entities));
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
        }

        public void ValidateMastery(SyncTargetId target, string skillId)
        {
            if (!_entities.TryResolve(target, out var resolved, out var failure))
                throw new InvalidOperationException("Native skill mastery target is unavailable: " + failure);
            MinionResume resume = _targets.Require(resolved).GetComponent<MinionResume>()
                ?? throw new InvalidOperationException("Native minion has no MinionResume.");
            NativeSkillMasteryEligibility.RequireAvailableSkill(resume, skillId);
            if (resume.HasMasteredSkill(skillId)) return;
            if (!resume.CanMasterSkill(resume.GetSkillMasteryConditions(skillId)))
                throw new InvalidOperationException("Native skill mastery conditions are not met.");
        }
    }

    internal static class NativeSkillMasteryEligibility
    {
        internal static Skill RequireAvailableSkill(MinionResume resume, string skillId)
        {
            Skill skill = Db.Get().Skills.TryGet(skillId)
                ?? throw new InvalidOperationException("Unknown Native skill id.");
            if (skill.deprecated || !Game.IsCorrectDlcActiveForCurrentSave(skill)
                || skill.requiredDuplicantModel != null
                && skill.requiredDuplicantModel != resume.GetIdentity.model)
                throw new InvalidOperationException("Native skill is unavailable for this minion.");
            return skill;
        }
    }
}
