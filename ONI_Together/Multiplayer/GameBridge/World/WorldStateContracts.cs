using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.World
{
    public sealed class StateRevisionTransition
    {
        public long ExpectedRevision { get; }
        public long CommittedRevision { get; }

        public StateRevisionTransition(long expectedRevision, long committedRevision)
        {
            if (expectedRevision < 0)
                throw new ArgumentOutOfRangeException(nameof(expectedRevision));
            if (committedRevision != checked(expectedRevision + 1))
                throw new ArgumentException(
                    "Committed revision must be the immediate successor of expected revision.",
                    nameof(committedRevision));
            ExpectedRevision = expectedRevision;
            CommittedRevision = committedRevision;
        }
    }

    public enum WorldAssigneeKind
    {
        None = 0,
        Entity = 1,
        Group = 2,
        Room = 3
    }

    public sealed class AssignmentCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public int Cell { get; }
        public WorldAssigneeKind AssigneeKind { get; }
        public SyncTargetId Assignee { get; }
        public string GroupId { get; }
        public string SlotId { get; }
        public StateRevisionTransition Revision { get; }

        public AssignmentCommit(
            SyncTargetId target,
            int cell,
            WorldAssigneeKind assigneeKind,
            SyncTargetId assignee,
            string groupId,
            string slotId,
            StateRevisionTransition revision)
        {
            Validate(target, cell, assigneeKind, assignee, groupId, slotId);
            Target = target;
            Cell = cell;
            AssigneeKind = assigneeKind;
            Assignee = assignee;
            GroupId = groupId ?? string.Empty;
            SlotId = slotId ?? string.Empty;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }

        internal static void Validate(
            SyncTargetId target,
            int cell,
            WorldAssigneeKind assigneeKind,
            SyncTargetId assignee,
            string groupId,
            string slotId)
        {
            RequireLifecycleTarget(target, nameof(target));
            if (cell < 0)
                throw new ArgumentOutOfRangeException(nameof(cell));
            if (!Enum.IsDefined(typeof(WorldAssigneeKind), assigneeKind))
                throw new ArgumentOutOfRangeException(nameof(assigneeKind));
            RequireAssigneeShape(assigneeKind, assignee, groupId, slotId);
        }

        private static void RequireAssigneeShape(
            WorldAssigneeKind kind,
            SyncTargetId assignee,
            string groupId,
            string slotId)
        {
            if (groupId == null || slotId == null)
                throw new ArgumentNullException(groupId == null ? nameof(groupId) : nameof(slotId));
            bool valid = kind switch
            {
                WorldAssigneeKind.None => assignee == null && groupId.Length == 0 && slotId.Length == 0,
                WorldAssigneeKind.Entity => assignee?.Scope == CommandScope.Entity && groupId.Length == 0,
                WorldAssigneeKind.Group => assignee == null && groupId.Length > 0 && slotId.Length == 0,
                WorldAssigneeKind.Room => assignee == null && groupId.Length == 0 && slotId.Length == 0,
                _ => false
            };
            if (!valid)
                throw new ArgumentException("Assignment assignee fields do not match assignee kind.");
        }

        private static void RequireLifecycleTarget(SyncTargetId target, string parameterName)
        {
            if (target == null || target.Scope is not (CommandScope.Entity or CommandScope.Building))
                throw new ArgumentException("A lifecycle-bound entity or building target is required.", parameterName);
        }
    }

    public enum BuildingConfigurationKind
    {
        Float = 1,
        Boolean = 2,
        SliderIndex = 3,
        RecipeQueue = 4,
        String = 5
    }

    public sealed class BuildingConfigurationCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public int Cell { get; }
        public int ConfigurationId { get; }
        public BuildingConfigurationKind Kind { get; }
        public int SliderIndex { get; }
        public float NumberValue { get; }
        public string TextValue { get; }
        public string SecondaryTextValue { get; }
        public SyncTargetId ReferenceTarget { get; }
        public StateRevisionTransition Revision { get; }

        public BuildingConfigurationCommit(
            SyncTargetId target,
            int cell,
            int configurationId,
            BuildingConfigurationKind kind,
            int sliderIndex,
            float numberValue,
            string textValue,
            string secondaryTextValue,
            SyncTargetId referenceTarget,
            StateRevisionTransition revision)
        {
            Validate(
                target, cell, configurationId, kind, sliderIndex, numberValue,
                textValue, secondaryTextValue, referenceTarget);
            Target = target;
            Cell = cell;
            ConfigurationId = configurationId;
            Kind = kind;
            SliderIndex = sliderIndex;
            NumberValue = numberValue;
            TextValue = textValue;
            SecondaryTextValue = secondaryTextValue;
            ReferenceTarget = referenceTarget;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }

        internal static void Validate(
            SyncTargetId target,
            int cell,
            int configurationId,
            BuildingConfigurationKind kind,
            int sliderIndex,
            float numberValue,
            string textValue,
            string secondaryTextValue,
            SyncTargetId referenceTarget)
        {
            if (target?.Scope != CommandScope.Building)
                throw new ArgumentException("Building configuration requires a building target.", nameof(target));
            if (cell < 0 || sliderIndex < 0)
                throw new ArgumentOutOfRangeException(cell < 0 ? nameof(cell) : nameof(sliderIndex));
            if (!Enum.IsDefined(typeof(BuildingConfigurationKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (float.IsNaN(numberValue) || float.IsInfinity(numberValue))
                throw new ArgumentOutOfRangeException(nameof(numberValue));
            if (textValue == null || secondaryTextValue == null)
                throw new ArgumentNullException(textValue == null ? nameof(textValue) : nameof(secondaryTextValue));
            if (referenceTarget != null && referenceTarget.Scope is not (CommandScope.Entity or CommandScope.Building))
                throw new ArgumentException("Reference target must be lifecycle-bound.", nameof(referenceTarget));
        }
    }

    public sealed class EntityNameCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public string Name { get; }
        public StateRevisionTransition Revision { get; }

        public EntityNameCommit(
            SyncTargetId target,
            string name,
            StateRevisionTransition revision)
        {
            Validate(target, name);
            Target = target;
            Name = name;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }

        internal static void Validate(SyncTargetId target, string name)
        {
            if (target?.Scope is not (CommandScope.Entity or CommandScope.Building))
                throw new ArgumentException("Name mutation requires a lifecycle target.", nameof(target));
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Name is required.", nameof(name));
        }
    }

    public sealed class ResearchCommit : ICommandPayload
    {
        public string TechnologyId { get; }
        public bool ClearQueue { get; }
        public StateRevisionTransition Revision { get; }

        public ResearchCommit(string technologyId, StateRevisionTransition revision,
            bool clearQueue = true)
        {
            Validate(technologyId);
            TechnologyId = technologyId;
            ClearQueue = clearQueue;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }

        internal static void Validate(string technologyId)
        {
            if (technologyId != null && string.IsNullOrWhiteSpace(technologyId))
                throw new ArgumentException("Technology id is required.", nameof(technologyId));
        }
    }

    public sealed class RedAlertCommit : ICommandPayload
    {
        public int WorldId { get; }
        public bool Enabled { get; }
        public StateRevisionTransition Revision { get; }

        public RedAlertCommit(int worldId, bool enabled, StateRevisionTransition revision)
        {
            Validate(worldId);
            WorldId = worldId;
            Enabled = enabled;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }

        internal static void Validate(int worldId)
        {
            if (worldId < 0)
                throw new ArgumentOutOfRangeException(nameof(worldId));
        }
    }

    public enum GameplaySpeed
    {
        Paused = -1,
        Normal = 0,
        Double = 1,
        Triple = 2
    }

    public sealed class GameplaySpeedCommit : ICommandPayload
    {
        public GameplaySpeed Speed { get; }
        public bool PreservePause { get; }
        public StateRevisionTransition Revision { get; }

        public GameplaySpeedCommit(GameplaySpeed speed, StateRevisionTransition revision,
            bool preservePause = false)
        {
            Validate(speed);
            Speed = speed;
            if (preservePause && speed == GameplaySpeed.Paused)
                throw new ArgumentException("A speed selection must name a running speed.", nameof(speed));
            PreservePause = preservePause;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }

        internal static void Validate(GameplaySpeed speed)
        {
            if (!Enum.IsDefined(typeof(GameplaySpeed), speed))
                throw new ArgumentOutOfRangeException(nameof(speed));
        }
    }

    public interface IWorldStateTargetPort
    {
        bool TryResolve(
            SyncTargetId target,
            out ResolvedEntityTarget resolved,
            out TargetResolutionFailure failure);
    }

    public interface IAssignmentNativePort
    {
        void Apply(
            AssignmentCommit commit,
            ResolvedEntityTarget target,
            ResolvedEntityTarget assignee);
    }

    public interface IBuildingConfigurationNativePort
    {
        void Apply(BuildingConfigurationCommit commit, ResolvedEntityTarget target);
    }

    public interface IEntityNameNativePort
    {
        void Apply(EntityNameCommit commit, ResolvedEntityTarget target);
    }

    public interface IResearchNativePort { void Apply(ResearchCommit commit); }
    public interface IRedAlertNativePort { void Apply(RedAlertCommit commit); }
    public interface IGameplaySpeedNativePort { void Apply(GameplaySpeedCommit commit); }
}
