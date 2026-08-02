using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.Social
{
    public sealed class OutfitStateValue
    {
        private readonly string[] _itemIds;
        public string OutfitType { get; }
        public IReadOnlyList<string> ItemIds => _itemIds;

        public OutfitStateValue(string outfitType, IEnumerable<string> itemIds)
        {
            if (string.IsNullOrWhiteSpace(outfitType))
                throw new ArgumentException("Outfit type is required.", nameof(outfitType));
            _itemIds = itemIds?.ToArray() ?? throw new ArgumentNullException(nameof(itemIds));
            if (_itemIds.Any(string.IsNullOrWhiteSpace)
                || _itemIds.Distinct(StringComparer.Ordinal).Count() != _itemIds.Length)
                throw new ArgumentException("Outfit item ids must be unique.", nameof(itemIds));
            OutfitType = outfitType;
        }
    }

    public sealed class MinionOutfitCommit : ICommandPayload
    {
        public SyncTargetId MinionTarget { get; }
        public OutfitStateValue Outfit { get; }
        public PolicyRevisionTransition Revision { get; }

        public MinionOutfitCommit(
            SyncTargetId minionTarget,
            OutfitStateValue outfit,
            PolicyRevisionTransition revision)
        {
            RequireEntity(minionTarget, nameof(minionTarget));
            MinionTarget = minionTarget;
            Outfit = outfit ?? throw new ArgumentNullException(nameof(outfit));
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }

        private static void RequireEntity(SyncTargetId target, string parameterName)
        {
            if (target?.Scope != CommandScope.Entity)
                throw new ArgumentException("A lifecycle-bound entity target is required.", parameterName);
        }
    }

    public sealed class OutfitTemplateWriteCommit : ICommandPayload
    {
        public string OutfitId { get; }
        public OutfitStateValue Outfit { get; }
        public PolicyRevisionTransition Revision { get; }

        public OutfitTemplateWriteCommit(
            string outfitId,
            OutfitStateValue outfit,
            PolicyRevisionTransition revision)
        {
            if (string.IsNullOrWhiteSpace(outfitId))
                throw new ArgumentException("Outfit id is required.", nameof(outfitId));
            OutfitId = outfitId;
            Outfit = outfit ?? throw new ArgumentNullException(nameof(outfit));
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }
    }

    public enum OutfitTemplateMutationKind { Rename = 1, Delete = 2 }

    public sealed class OutfitTemplateMutationCommit : ICommandPayload
    {
        public OutfitTemplateMutationKind Kind { get; }
        public string OutfitType { get; }
        public string OutfitId { get; }
        public string NewOutfitId { get; }
        public PolicyRevisionTransition Revision { get; }

        public OutfitTemplateMutationCommit(
            OutfitTemplateMutationKind kind,
            string outfitType,
            string outfitId,
            string newOutfitId,
            PolicyRevisionTransition revision)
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
            Kind = kind;
            OutfitType = outfitType;
            OutfitId = outfitId;
            NewOutfitId = newOutfitId ?? string.Empty;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }
    }

    public enum ConsumablePermissionValue
    {
        Forbidden = 0,
        Permitted = 1,
        ConditionalGroup = 2
    }

    public sealed class ConsumableDefaultCommit : ICommandPayload
    {
        public string ConsumableId { get; }
        public ConsumablePermissionValue Value { get; }
        public PolicyRevisionTransition Revision { get; }

        public ConsumableDefaultCommit(
            string consumableId,
            ConsumablePermissionValue value,
            PolicyRevisionTransition revision)
        {
            RequireConsumable(consumableId, value);
            ConsumableId = consumableId;
            Value = value;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }

        internal static void RequireConsumable(
            string consumableId,
            ConsumablePermissionValue value)
        {
            if (string.IsNullOrWhiteSpace(consumableId))
                throw new ArgumentException("Consumable id is required.", nameof(consumableId));
            if (!Enum.IsDefined(typeof(ConsumablePermissionValue), value))
                throw new ArgumentOutOfRangeException(nameof(value));
        }
    }

    public sealed class ConsumableMinionCommit : ICommandPayload
    {
        public SyncTargetId MinionTarget { get; }
        public string ConsumableId { get; }
        public ConsumablePermissionValue Value { get; }
        public PolicyRevisionTransition Revision { get; }

        public ConsumableMinionCommit(
            SyncTargetId minionTarget,
            string consumableId,
            ConsumablePermissionValue value,
            PolicyRevisionTransition revision)
        {
            if (minionTarget?.Scope != CommandScope.Entity)
                throw new ArgumentException("Consumable override requires a minion target.", nameof(minionTarget));
            ConsumableDefaultCommit.RequireConsumable(consumableId, value);
            MinionTarget = minionTarget;
            ConsumableId = consumableId;
            Value = value;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }
    }

    public sealed class DuplicantPriorityCommit : ICommandPayload
    {
        public SyncTargetId MinionTarget { get; }
        public string ChoreGroupId { get; }
        public int Priority { get; }
        public PolicyRevisionTransition Revision { get; }

        public DuplicantPriorityCommit(
            SyncTargetId minionTarget,
            string choreGroupId,
            int priority,
            PolicyRevisionTransition revision)
        {
            if (minionTarget?.Scope != CommandScope.Entity)
                throw new ArgumentException("Duplicant priority requires an entity target.", nameof(minionTarget));
            if (string.IsNullOrWhiteSpace(choreGroupId))
                throw new ArgumentException("Chore group id is required.", nameof(choreGroupId));
            if (priority < 0 || priority > 5)
                throw new ArgumentOutOfRangeException(nameof(priority));
            MinionTarget = minionTarget;
            ChoreGroupId = choreGroupId;
            Priority = priority;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }
    }

    public sealed class SkillHatCommit : ICommandPayload
    {
        public SyncTargetId MinionTarget { get; }
        public string TargetHat { get; }

        public SkillHatCommit(SyncTargetId minionTarget, string targetHat)
        {
            if (minionTarget?.Scope != CommandScope.Entity)
                throw new ArgumentException("Skill hat requires an entity target.", nameof(minionTarget));
            if (targetHat == null)
                throw new ArgumentNullException(nameof(targetHat));
            MinionTarget = minionTarget;
            TargetHat = targetHat;
        }
    }

    public sealed class SkillMasteryCommit : ICommandPayload
    {
        public SyncTargetId MinionTarget { get; }
        public string SkillId { get; }

        public SkillMasteryCommit(SyncTargetId minionTarget, string skillId)
        {
            if (minionTarget?.Scope != CommandScope.Entity)
                throw new ArgumentException("Skill mastery requires an entity target.", nameof(minionTarget));
            if (string.IsNullOrWhiteSpace(skillId))
                throw new ArgumentException("Skill id is required.", nameof(skillId));
            MinionTarget = minionTarget;
            SkillId = skillId;
        }
    }

    public interface ISocialEntityTargetPort
    {
        bool TryResolve(
            SyncTargetId target,
            out ResolvedEntityTarget resolved,
            out TargetResolutionFailure failure);
    }

    public interface IOutfitNativePort
    {
        void WriteMinion(MinionOutfitCommit commit, ResolvedEntityTarget minion);
        void WriteTemplate(OutfitTemplateWriteCommit commit);
        void MutateTemplate(OutfitTemplateMutationCommit commit);
    }

    public interface IConsumablePolicyNativePort
    {
        void WriteDefault(ConsumableDefaultCommit commit);
        void WriteMinion(ConsumableMinionCommit commit, ResolvedEntityTarget minion);
    }

    public interface IDuplicantPolicyNativePort
    {
        void SetPriority(DuplicantPriorityCommit commit, ResolvedEntityTarget minion);
        void SetSkillHat(SkillHatCommit commit, ResolvedEntityTarget minion);
        void SetSkillMastery(SkillMasteryCommit commit, ResolvedEntityTarget minion);
    }
}
