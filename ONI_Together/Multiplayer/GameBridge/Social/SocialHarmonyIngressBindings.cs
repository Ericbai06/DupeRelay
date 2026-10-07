using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.GameBridge.Harmony;

namespace ONI_Together.Multiplayer.GameBridge.Social
{
    public sealed class SocialHarmonyIngressBindings
    {
        private readonly IReadOnlyDictionary<string, HarmonyIngressBinding> _bindings;
        private readonly IReadOnlyList<HarmonyIngressBinding> _snapshot;

        public IReadOnlyList<HarmonyIngressBinding> Bindings => _snapshot;
        public IReadOnlyList<HarmonyIngressBinding> Snapshot => _snapshot;

        public HarmonyIngressBinding ScheduleAdd => Require("social.schedule.add");
        public HarmonyIngressBinding ScheduleAssignment => Require("social.schedule.assignment");
        public HarmonyIngressBinding ScheduleShift => Require("social.schedule.shift");
        public HarmonyIngressBinding ScheduleRotate => Require("social.schedule.rotate");
        public HarmonyIngressBinding ScheduleDuplicate => Require("social.schedule.duplicate");
        public HarmonyIngressBinding ScheduleDelete => Require("social.schedule.delete");
        public HarmonyIngressBinding ScheduleDeleteClick => Require("social.schedule.delete-click");
        public HarmonyIngressBinding ScheduleDuplicateRow => Require("social.schedule.duplicate-row");
        public HarmonyIngressBinding ScheduleRemoveRow => Require("social.schedule.remove-row");
        public HarmonyIngressBinding ScheduleName => Require("social.schedule.name");
        public HarmonyIngressBinding ScheduleAlarm => Require("social.schedule.alarm");
        public HarmonyIngressBinding SchedulePaint => Require("social.schedule.paint");
        public HarmonyIngressBinding ScheduleReset => Require("social.schedule.reset");
        public HarmonyIngressBinding ConsumablePolicy => Require("social.policy.consumable");
        public HarmonyIngressBinding OutfitItems => Require("social.policy.outfit-items");
        public HarmonyIngressBinding OutfitName => Require("social.policy.outfit-name");
        public HarmonyIngressBinding OutfitDelete => Require("social.policy.outfit-delete");
        public HarmonyIngressBinding SkillMastery => Require("social.policy.skill-mastery");
        public HarmonyIngressBinding DuplicantPriority => Require("social.policy.duplicant-priority");

        public SocialHarmonyIngressBindings(IEnumerable<HarmonyIngressBinding> bindings)
        {
            if (bindings == null) throw new ArgumentNullException(nameof(bindings));
            var indexed = new Dictionary<string, HarmonyIngressBinding>(StringComparer.Ordinal);
            foreach (HarmonyIngressBinding binding in bindings)
            {
                if (binding == null || !indexed.TryAdd(binding.TargetId, binding))
                    throw new InvalidOperationException("Social Harmony ingress bindings must be unique.");
            }
            _bindings = indexed;
            _snapshot = Array.AsReadOnly(indexed.Values
                .OrderBy(binding => binding.TargetId, StringComparer.Ordinal)
                .ToArray());
        }

        private HarmonyIngressBinding Require(string targetId)
            => _bindings.TryGetValue(targetId, out HarmonyIngressBinding binding)
                ? binding
                : throw new InvalidOperationException(
                    $"Social Harmony ingress '{targetId}' is unavailable.");
    }
}
