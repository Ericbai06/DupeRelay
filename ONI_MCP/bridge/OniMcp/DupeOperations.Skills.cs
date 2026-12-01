using System;
using System.Linq;
using Database;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class DupeOperations
    {
        private static JObject Skills(GameObject target, JObject args)
        {
            string action = args["action"] == null ? "list" : RequireText(args, "action");
            if (action != "list" && action != "buy")
                throw new BridgeException("invalid_argument", "Skills action must be list or buy.");
            var resume = target.GetComponent<MinionResume>();
            if (resume == null)
            {
                if (action == "list") return new JObject { ["available"] = false, ["reason"] = "This duplicant has no native skill resume." };
                throw new BridgeException("unavailable", "This duplicant has no native skill resume.");
            }

            var identity = target.GetComponent<MinionIdentity>();
            if (action == "list")
            {
                int offset = ReadInt(args, "offset", 0, 0, int.MaxValue);
                int limit = ReadInt(args, "limit", 50, 1, 100);
                var skills = Db.Get().Skills.resources.Where(skill => IsSkillVisibleForDupe(skill, identity))
                    .OrderBy(skill => skill.tier).ThenBy(skill => skill.Id, StringComparer.Ordinal).ToArray();
                return new JObject
                {
                    ["available"] = true,
                    ["action"] = action,
                    ["skillPoints"] = DescribeSkillPoints(resume),
                    ["morale"] = DescribeSkillMorale(resume),
                    ["skills"] = new JArray(skills.Skip(offset).Take(limit).Select(skill => DescribeDupeSkill(resume, skill))),
                    ["total"] = skills.Length,
                    ["offset"] = offset,
                    ["limit"] = limit,
                    ["nextOffset"] = (long)offset + limit < skills.Length ? new JValue(offset + limit) : null,
                    ["moraleRiskPolicy"] = "Native gameplay permits learning with a StressWarning. Buying such a skill through this bridge requires allowMoraleRisk=true."
                };
            }

            string skillId = RequireText(args, "skillId");
            bool allowMoraleRisk = ReadBool(args, "allowMoraleRisk");
            Skill selected = Db.Get().Skills.TryGet(skillId);
            if (selected == null)
                throw new BridgeException("invalid_argument", "Unknown skillId. Read the duplicant's skill list for valid IDs.");
            if (!IsSkillVisibleForDupe(selected, identity))
                throw new BridgeException("unavailable", "This skill is deprecated, unavailable in the active DLC, or incompatible with the duplicant model.");

            bool alreadyMastered = resume.HasMasteredSkill(skillId);
            int pointsBefore = resume.AvailableSkillpoints;
            bool moraleRisk = false;
            if (!alreadyMastered)
            {
                var conditions = resume.GetSkillMasteryConditions(skillId);
                if (!resume.CanMasterSkill(conditions))
                    throw new BridgeException("unavailable", "The native skill purchase conditions are not met: " + string.Join(", ", conditions.Select(condition => condition.ToString())) + ". Read the skill list for prerequisites and available points.");
                moraleRisk = conditions.Contains(MinionResume.SkillMasteryConditions.StressWarning);
                if (moraleRisk && !allowMoraleRisk)
                    throw new BridgeException("morale_warning", "Learning this skill would exceed the duplicant's morale allowance. Read the skill list and set allowMoraleRisk=true to accept the native StressWarning.");
                resume.MasterSkill(skillId);
            }

            return new JObject
            {
                ["available"] = true,
                ["action"] = action,
                ["skill"] = DescribeDupeSkill(resume, selected),
                ["alreadyMastered"] = alreadyMastered,
                ["requestSatisfied"] = resume.HasMasteredSkill(skillId),
                ["availableSkillPointsBefore"] = pointsBefore,
                ["skillPoints"] = DescribeSkillPoints(resume),
                ["morale"] = DescribeSkillMorale(resume),
                ["moraleRiskAccepted"] = moraleRisk && allowMoraleRisk
            };
        }

        private static bool IsSkillVisibleForDupe(Skill skill, MinionIdentity identity)
        {
            return skill != null && !skill.deprecated && Game.IsCorrectDlcActiveForCurrentSave(skill)
                && (skill.requiredDuplicantModel == null || identity.model == skill.requiredDuplicantModel);
        }

        private static JObject DescribeDupeSkill(MinionResume resume, Skill skill)
        {
            bool mastered = resume.HasMasteredSkill(skill.Id);
            var conditions = mastered ? new MinionResume.SkillMasteryConditions[0] : resume.GetSkillMasteryConditions(skill.Id);
            bool nativeCanBuy = !mastered && resume.CanMasterSkill(conditions);
            bool moraleRisk = conditions.Contains(MinionResume.SkillMasteryConditions.StressWarning);
            return new JObject
            {
                ["skillId"] = skill.Id,
                ["name"] = skill.Name,
                ["description"] = skill.description,
                ["tier"] = skill.tier,
                ["skillGroup"] = skill.skillGroup,
                ["requiredDuplicantModel"] = skill.requiredDuplicantModel,
                ["mastered"] = mastered,
                ["hasAptitude"] = resume.HasSkillAptitude(skill),
                ["moraleExpectationCost"] = skill.GetMoraleExpectation(),
                ["nativeCanBuy"] = nativeCanBuy,
                ["canBuyWithoutMoraleRiskAcknowledgement"] = nativeCanBuy && !moraleRisk,
                ["requiresMoraleRiskAcknowledgement"] = moraleRisk,
                ["conditions"] = new JArray(conditions.Select(condition => condition.ToString())),
                ["prerequisites"] = new JArray(skill.priorSkills.Select(id => new JObject
                {
                    ["skillId"] = id, ["mastered"] = resume.HasMasteredSkill(id)
                }))
            };
        }

        private static JObject DescribeSkillPoints(MinionResume resume) => new JObject
        {
            ["available"] = resume.AvailableSkillpoints,
            ["totalEarned"] = resume.TotalSkillPointsGained,
            ["skillsMastered"] = resume.SkillsMastered,
            ["grantedSkills"] = resume.GrantedSkillIDs == null ? 0 : resume.GrantedSkillIDs.Count,
            ["totalExperience"] = resume.TotalExperienceGained
        };

        private static JObject DescribeSkillMorale(MinionResume resume) => new JObject
        {
            ["current"] = Db.Get().Attributes.QualityOfLife.Lookup(resume)?.GetTotalValue(),
            ["expectation"] = Db.Get().Attributes.QualityOfLifeExpectation.Lookup(resume)?.GetTotalValue()
        };
    }
}
