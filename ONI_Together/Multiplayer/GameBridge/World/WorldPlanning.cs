using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.Multiplayer.GameBridge.World
{
    public static class WorldContractIds
    {
        public static readonly ProposalRegistryId AssignmentProposal = new("world.assignment.proposal.v1");
        public static readonly ProposalRegistryId BuildingConfigProposal = new("world.building-config.proposal.v1");
        public static readonly ProposalRegistryId EntityNameProposal = new("world.entity-name.proposal.v1");
        public static readonly ProposalRegistryId ResearchProposal = new("world.research.proposal.v2");
        public static readonly ProposalRegistryId RedAlertProposal = new("world.red-alert.proposal.v1");
        public static readonly ProposalRegistryId GameplaySpeedProposal = new("world.gameplay-speed.proposal.v2");

        public static readonly RegistryId AssignmentCommit = new("world.assignment.commit.v1");
        public static readonly RegistryId BuildingConfigCommit = new("world.building-config.commit.v1");
        public static readonly RegistryId EntityNameCommit = new("world.entity-name.commit.v1");
        public static readonly RegistryId ResearchCommit = new("world.research.commit.v2");
        public static readonly RegistryId RedAlertCommit = new("world.red-alert.commit.v1");
        public static readonly RegistryId GameplaySpeedCommit = new("world.gameplay-speed.commit.v2");
        public static readonly RegistryId IncubationTransitionCommit = new("world.incubation-transition.commit.v1");

        /// <summary>
        /// world.incubation.go-to observes the bool-returning
        /// IncubationMonitor.IsReadyToHatch, so suppression has to rewrite the
        /// predicate's answer rather than skip a void call. A returning target needs
        /// its own stable adapter id.
        /// </summary>
        public const string IncubationStartReturnAdapter =
            "world.incubation-start.observation-return.v1";
    }

    public sealed class AssignmentProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public int Cell { get; }
        public WorldAssigneeKind AssigneeKind { get; }
        public SyncTargetId Assignee { get; }
        public string GroupId { get; }
        public string SlotId { get; }

        public AssignmentProposal(
            SyncTargetId target, int cell, WorldAssigneeKind assigneeKind,
            SyncTargetId assignee, string groupId, string slotId)
        {
            AssignmentCommit.Validate(target, cell, assigneeKind, assignee, groupId, slotId);
            Target = target;
            Cell = cell;
            AssigneeKind = assigneeKind;
            Assignee = assignee;
            GroupId = groupId;
            SlotId = slotId;
        }
    }

    public sealed class BuildingConfigurationProposal : ICommandProposal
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

        public BuildingConfigurationProposal(
            SyncTargetId target, int cell, int configurationId,
            BuildingConfigurationKind kind, int sliderIndex, float numberValue,
            string textValue, string secondaryTextValue,
            SyncTargetId referenceTarget)
        {
            BuildingConfigurationCommit.Validate(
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
        }
    }

    public sealed class EntityNameProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public string Name { get; }

        public EntityNameProposal(SyncTargetId target, string name)
        {
            EntityNameCommit.Validate(target, name);
            Target = target;
            Name = name;
        }
    }

    public sealed class ResearchProposal : ICommandProposal
    {
        public string TechnologyId { get; }
        public bool ClearQueue { get; }

        public ResearchProposal(string technologyId, bool clearQueue = true)
        {
            ResearchCommit.Validate(technologyId);
            TechnologyId = technologyId;
            ClearQueue = clearQueue;
        }
    }

    public sealed class RedAlertProposal : ICommandProposal
    {
        public int WorldId { get; }
        public bool Enabled { get; }

        public RedAlertProposal(int worldId, bool enabled)
        {
            RedAlertCommit.Validate(worldId);
            WorldId = worldId;
            Enabled = enabled;
        }
    }

    public sealed class GameplaySpeedProposal : ICommandProposal
    {
        public GameplaySpeed Speed { get; }
        public bool PreservePause { get; }

        public GameplaySpeedProposal(GameplaySpeed speed, bool preservePause = false)
        {
            GameplaySpeedCommit.Validate(speed);
            Speed = speed;
            if (preservePause && speed == GameplaySpeed.Paused)
                throw new ArgumentException("A speed selection must name a running speed.", nameof(speed));
            PreservePause = preservePause;
        }
    }

    public interface IWorldRevisionPlanningPort
    {
        StateRevisionTransition Reserve(
            string stateKey,
            IAuthorityPlanReservationCollector reservations);
    }

    public interface IBuildingConfigurationAdmissionPort
    {
        void RequireSupported(BuildingConfigurationProposal proposal);
    }

    public sealed class WorldStatePlannerCatalog
    {
        private readonly IWorldRevisionPlanningPort _revisions;
        private readonly IBuildingConfigurationAdmissionPort _buildingConfigurations;

        public WorldStatePlannerCatalog(
            IWorldRevisionPlanningPort revisions,
            IBuildingConfigurationAdmissionPort buildingConfigurations)
        {
            _revisions = revisions ?? throw new ArgumentNullException(nameof(revisions));
            _buildingConfigurations = buildingConfigurations
                ?? throw new ArgumentNullException(nameof(buildingConfigurations));
        }

        public void Register(HostCommandPlannerRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            builder.Add(WorldContractIds.AssignmentProposal,
                new AssignmentPlanner(_revisions));
            builder.Add(WorldContractIds.BuildingConfigProposal,
                new BuildingConfigPlanner(_revisions, _buildingConfigurations));
            builder.Add(WorldContractIds.EntityNameProposal,
                new EntityNamePlanner(_revisions));
            builder.Add(WorldContractIds.ResearchProposal,
                new ResearchPlanner(_revisions));
            builder.Add(WorldContractIds.RedAlertProposal,
                new RedAlertPlanner(_revisions));
            builder.Add(WorldContractIds.GameplaySpeedProposal,
                new SpeedPlanner(_revisions));
        }

        private static HostCommandPlan Plan(
            RegistryId id,
            SyncTargetId target,
            ICommandPayload payload)
            => new(new[] { new PreparedCommand(id, target, payload) });

        private sealed class AssignmentPlanner : IHostCommandPlanner<AssignmentProposal>
        {
            private readonly IWorldRevisionPlanningPort _revisions;
            internal AssignmentPlanner(IWorldRevisionPlanningPort revisions) => _revisions = revisions;
            public HostCommandPlan Plan(TrustedProposalIngress ingress, AssignmentProposal p, HostPlanningSnapshot snapshot, IAuthorityPlanReservationCollector reservations)
            {
                StateRevisionTransition revision = _revisions.Reserve("assignment/" + p.Target.NetId, reservations);
                var commit = new AssignmentCommit(p.Target, p.Cell, p.AssigneeKind, p.Assignee, p.GroupId, p.SlotId, revision);
                return WorldStatePlannerCatalog.Plan(WorldContractIds.AssignmentCommit, p.Target, commit);
            }
        }

        private sealed class BuildingConfigPlanner : IHostCommandPlanner<BuildingConfigurationProposal>
        {
            private readonly IWorldRevisionPlanningPort _revisions;
            private readonly IBuildingConfigurationAdmissionPort _admission;
            internal BuildingConfigPlanner(
                IWorldRevisionPlanningPort revisions,
                IBuildingConfigurationAdmissionPort admission)
            {
                _revisions = revisions;
                _admission = admission;
            }
            public HostCommandPlan Plan(TrustedProposalIngress ingress, BuildingConfigurationProposal p, HostPlanningSnapshot snapshot, IAuthorityPlanReservationCollector reservations)
            {
                _admission.RequireSupported(p);
                StateRevisionTransition revision = _revisions.Reserve("building-config/" + p.Target.NetId, reservations);
                var commit = new BuildingConfigurationCommit(p.Target, p.Cell, p.ConfigurationId, p.Kind, p.SliderIndex, p.NumberValue, p.TextValue, p.SecondaryTextValue, p.ReferenceTarget, revision);
                return WorldStatePlannerCatalog.Plan(WorldContractIds.BuildingConfigCommit, p.Target, commit);
            }
        }

        private sealed class EntityNamePlanner : IHostCommandPlanner<EntityNameProposal>
        {
            private readonly IWorldRevisionPlanningPort _revisions;
            internal EntityNamePlanner(IWorldRevisionPlanningPort revisions) => _revisions = revisions;
            public HostCommandPlan Plan(TrustedProposalIngress ingress, EntityNameProposal p, HostPlanningSnapshot snapshot, IAuthorityPlanReservationCollector reservations)
            {
                StateRevisionTransition revision = _revisions.Reserve("entity-name/" + p.Target.NetId, reservations);
                return WorldStatePlannerCatalog.Plan(WorldContractIds.EntityNameCommit, p.Target, new EntityNameCommit(p.Target, p.Name, revision));
            }
        }

        private sealed class ResearchPlanner : IHostCommandPlanner<ResearchProposal>
        {
            private readonly IWorldRevisionPlanningPort _revisions;
            internal ResearchPlanner(IWorldRevisionPlanningPort revisions) => _revisions = revisions;
            public HostCommandPlan Plan(TrustedProposalIngress ingress, ResearchProposal p, HostPlanningSnapshot snapshot, IAuthorityPlanReservationCollector reservations)
            {
                StateRevisionTransition revision = _revisions.Reserve("research", reservations);
                return WorldStatePlannerCatalog.Plan(WorldContractIds.ResearchCommit, SyncTargetId.Global(), new ResearchCommit(p.TechnologyId, revision, p.ClearQueue));
            }
        }

        private sealed class RedAlertPlanner : IHostCommandPlanner<RedAlertProposal>
        {
            private readonly IWorldRevisionPlanningPort _revisions;
            internal RedAlertPlanner(IWorldRevisionPlanningPort revisions) => _revisions = revisions;
            public HostCommandPlan Plan(TrustedProposalIngress ingress, RedAlertProposal p, HostPlanningSnapshot snapshot, IAuthorityPlanReservationCollector reservations)
            {
                StateRevisionTransition revision = _revisions.Reserve("red-alert/" + p.WorldId, reservations);
                return WorldStatePlannerCatalog.Plan(WorldContractIds.RedAlertCommit, SyncTargetId.World(p.WorldId), new RedAlertCommit(p.WorldId, p.Enabled, revision));
            }
        }

        private sealed class SpeedPlanner : IHostCommandPlanner<GameplaySpeedProposal>
        {
            private readonly IWorldRevisionPlanningPort _revisions;
            internal SpeedPlanner(IWorldRevisionPlanningPort revisions) => _revisions = revisions;
            public HostCommandPlan Plan(TrustedProposalIngress ingress, GameplaySpeedProposal p, HostPlanningSnapshot snapshot, IAuthorityPlanReservationCollector reservations)
            {
                StateRevisionTransition revision = _revisions.Reserve("gameplay-speed", reservations);
                return WorldStatePlannerCatalog.Plan(WorldContractIds.GameplaySpeedCommit, SyncTargetId.Global(), new GameplaySpeedCommit(p.Speed, revision, p.PreservePause));
            }
        }
    }
}
