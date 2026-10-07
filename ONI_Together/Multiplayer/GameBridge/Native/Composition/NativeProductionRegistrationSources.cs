using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.Native.Social;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.Multiplayer.GameBridge.Native.Composition
{
    internal sealed class NativeEntityLifecycleExecutionSource
        : IProductionExecutionRegistrationSource
    {
        private readonly EntityLifecycleExecutionCatalog _catalog;

        internal NativeEntityLifecycleExecutionSource(
            EntityLifecycleExecutionCatalog catalog)
            => _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public string SourceId => "native.entity.lifecycle.execution.v1";

        public void RegisterExecutions(SyncRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class NativeWorldRegistrationDependencies
    {
        internal NativeEntityMaterializationComposition Entities { get; }
        internal NativeWorldTargetPorts Targets { get; }
        internal NativeWorldStateCommandPorts State { get; }

        internal NativeWorldRegistrationDependencies(
            NativeEntityMaterializationComposition entities)
        {
            Entities = entities ?? throw new ArgumentNullException(nameof(entities));
            Targets = new NativeWorldTargetPorts(entities.Lifecycles, entities.NativeTargets);
            State = new NativeWorldStateCommandPorts(
                entities.NativeTargets,
                entities.PermitIssuer,
                entities.WorldIngress);
        }
    }

    internal sealed class NativeWorldProposalRegistrationSource
        : IProductionProposalRegistrationSource
    {
        private readonly WorldProposalCatalog _catalog = new();

        public string SourceId => "native.world.proposal.v1";

        public void RegisterProposals(ProposalRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class NativeWorldExecutionRegistrationSource
        : IProductionExecutionRegistrationSource
    {
        private readonly WorldExecutionCatalog _catalog;

        internal NativeWorldExecutionRegistrationSource(
            NativeWorldRegistrationDependencies dependencies)
        {
            if (dependencies == null)
                throw new ArgumentNullException(nameof(dependencies));
            _catalog = new WorldExecutionCatalog(
                dependencies.Targets,
                dependencies.State,
                dependencies.State,
                dependencies.State,
                dependencies.State,
                dependencies.State,
                dependencies.State,
                dependencies.Entities.NativeEvents,
                dependencies.Targets,
                dependencies.Entities.Incubation,
                dependencies.Entities.MutationGate);
        }

        public string SourceId => "native.world.execution.v1";

        public void RegisterExecutions(SyncRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class NativeWorldPlannerRegistrationSource
        : IProductionPlannerRegistrationSource
    {
        private readonly WorldStatePlannerCatalog _catalog;

        internal NativeWorldPlannerRegistrationSource(
            NativeWorldRegistrationDependencies dependencies)
        {
            if (dependencies == null)
                throw new ArgumentNullException(nameof(dependencies));
            _catalog = new WorldStatePlannerCatalog(
                new AuthoritativeWorldRevisionPlanningPort(),
                new NativeBuildingConfigurationAdmissionPort(
                    dependencies.Targets,
                    dependencies.Entities.NativeTargets));
        }

        public string SourceId => "native.world.planner.v1";

        public void RegisterHostPlanners(HostCommandPlannerRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class NativeToolsRegistrationDependencies
    {
        internal NativeBuildToolProductionPorts Ports { get; }
        internal NativeMutationGate MutationGate { get; }

        internal NativeToolsRegistrationDependencies(
            NativeEntityMaterializationComposition entities,
            ToolHarmonyIngressBindings ingressBindings)
        {
            if (entities == null) throw new ArgumentNullException(nameof(entities));
            if (ingressBindings == null)
                throw new ArgumentNullException(nameof(ingressBindings));
            Ports = NativeBuildToolProductionPorts.Create(
                entities.NativeTargets,
                new NativeBuildToolProductionDependencies(
                    new NativeBuildLifecycleDependencies(
                        entities.Lifecycles,
                        entities.Building,
                        new BuildingIdentityReservationPort(
                            entities.Lifecycles.CreateIdentityReservationPort())),
                    entities.MutationGate,
                    new NativeToolHarmonyDependencies(
                        ingressBindings,
                        entities.PermitIssuer)));
            MutationGate = entities.MutationGate;
        }
    }

    internal sealed class NativeToolsProposalRegistrationSource
        : IProductionProposalRegistrationSource
    {
        public string SourceId => "native.tools.proposal.v1";

        public void RegisterProposals(ProposalRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            Add<BuildProposal>(builder, NativeToolRegistrationIds.BuildProposal,
                CommandScope.CellRange, "tools.proposal.v1/build",
                new BuildProposalCodec(), new[] { NativeToolRegistrationIds.BuildCommit });
            Add<CellRangeToolProposal>(builder, NativeToolRegistrationIds.CellRangeProposal,
                CommandScope.CellRange, "tools.proposal.v1/cell-range",
                new CellRangeToolProposalCodec(), CellRangeOutputs());
            Add<BuildingLifecycleProposal>(builder,
                NativeToolRegistrationIds.BuildingLifecycleProposal,
                CommandScope.Building, "tools.proposal.v1/building-lifecycle",
                new BuildingLifecycleProposalCodec(), BuildingLifecycleOutputs());
            Add<CopySettingsProposal>(builder,
                NativeToolRegistrationIds.CopySettingsProposal,
                CommandScope.Building, "tools.proposal.v1/copy-settings",
                new CopySettingsProposalCodec(),
                new[] { NativeToolRegistrationIds.CopySettingsCommit });
            Add<MoveProposal>(builder, NativeToolRegistrationIds.MoveProposal,
                CommandScope.Entity, "tools.proposal.v1/move",
                new MoveProposalCodec(), new[]
                {
                    NativeToolRegistrationIds.MoveMonitorCommit,
                    NativeToolRegistrationIds.MoveMovableCommit
                });
            Add<EntityPriorityProposal>(builder,
                NativeToolRegistrationIds.EntityPriorityProposal,
                CommandScope.Entity, "tools.proposal.v1/entity-priority",
                new EntityPriorityProposalCodec(),
                new[] { NativeToolRegistrationIds.EntityPriorityCommit });
        }

        private static void Add<TProposal>(
            ProposalRegistryBuilder builder,
            ProposalRegistryId id,
            CommandScope scope,
            string codecId,
            IProposalDecoder<TProposal> decoder,
            IEnumerable<RegistryId> outputs)
            where TProposal : ICommandProposal
            => builder.Add(new ProposalRegistration<TProposal>(
                id,
                scope,
                AuthorityPolicy.AnyReadyPeer,
                new ProposalCodecBinding<TProposal>(
                    codecId,
                    ToolProposalProtocol.SchemaVersion,
                    ToolProposalProtocol.MaximumBytes,
                    decoder),
                outputs));

        private static IEnumerable<RegistryId> CellRangeOutputs()
            => new[]
            {
                NativeToolRegistrationIds.AreaAttackCommit,
                NativeToolRegistrationIds.AreaCaptureCommit,
                NativeToolRegistrationIds.CellDragCancelCommit,
                NativeToolRegistrationIds.CellDragClearCommit,
                NativeToolRegistrationIds.CellDragDeconstructCommit,
                NativeToolRegistrationIds.CellDragDisinfectCommit,
                NativeToolRegistrationIds.CellDragEmptyPipeCommit,
                NativeToolRegistrationIds.CellDragHarvestCommit,
                NativeToolRegistrationIds.CellDragMopCommit,
                NativeToolRegistrationIds.CellDragPrioritizeCommit,
                NativeToolRegistrationIds.DisconnectCommit,
                NativeToolRegistrationIds.DigCommit
            };

        private static IEnumerable<RegistryId> BuildingLifecycleOutputs()
            => new[]
            {
                NativeToolRegistrationIds.BuildingQueueDeconstructionCommit,
                NativeToolRegistrationIds.BuildingCancelDeconstructionCommit,
                NativeToolRegistrationIds.BuildingCancelConstructionCommit
            };
    }

    internal sealed class NativeToolsExecutionRegistrationSource
        : IProductionExecutionRegistrationSource
    {
        private readonly NativeToolExecutionCatalog _catalog;

        internal NativeToolsExecutionRegistrationSource(
            NativeToolsRegistrationDependencies dependencies)
        {
            if (dependencies == null)
                throw new ArgumentNullException(nameof(dependencies));
            _catalog = new NativeToolExecutionCatalog(
                dependencies.Ports,
                dependencies.MutationGate);
        }

        public string SourceId => "native.tools.execution.v1";

        public void RegisterExecutions(SyncRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class NativeToolsPlannerRegistrationSource
        : IProductionPlannerRegistrationSource
    {
        private readonly NativeToolPlannerCatalog _catalog;

        internal NativeToolsPlannerRegistrationSource(
            NativeToolsRegistrationDependencies dependencies)
            => _catalog = new NativeToolPlannerCatalog(
                (dependencies ?? throw new ArgumentNullException(nameof(dependencies))).Ports);

        public string SourceId => "native.tools.planner.v1";

        public void RegisterHostPlanners(HostCommandPlannerRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class NativeSocialProposalRegistrationSource
        : IProductionProposalRegistrationSource
    {
        private readonly SocialProposalCatalog _catalog;

        internal NativeSocialProposalRegistrationSource(SocialProposalCatalog catalog)
            => _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public string SourceId => "native.social.proposal.v1";

        public void RegisterProposals(ProposalRegistryBuilder builder)
            => _catalog.RegisterSchedules(
                builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class NativeSocialExecutionRegistrationSource
        : IProductionExecutionRegistrationSource
    {
        private readonly SocialExecutionCatalog _catalog;

        internal NativeSocialExecutionRegistrationSource(SocialExecutionCatalog catalog)
            => _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public string SourceId => "native.social.execution.v1";

        public void RegisterExecutions(SyncRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class NativeSocialPlannerRegistrationSource
        : IProductionPlannerRegistrationSource
    {
        private readonly SchedulePlannerCatalog _catalog;

        internal NativeSocialPlannerRegistrationSource(IPolicyRevisionPlanningPort revisions)
            => _catalog = new SchedulePlannerCatalog(
                revisions ?? throw new ArgumentNullException(nameof(revisions)));

        public string SourceId => "native.social.planner.v1";

        public void RegisterHostPlanners(HostCommandPlannerRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class NativePolicyProposalRegistrationSource
        : IProductionProposalRegistrationSource
    {
        private readonly SocialProposalCatalog _catalog;

        internal NativePolicyProposalRegistrationSource(SocialProposalCatalog catalog)
            => _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public string SourceId => "native.policy.proposal.v1";

        public void RegisterProposals(ProposalRegistryBuilder builder)
            => _catalog.RegisterPolicies(
                builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class NativePolicyExecutionRegistrationSource
        : IProductionExecutionRegistrationSource
    {
        private readonly PolicyExecutionCatalog _catalog;

        internal NativePolicyExecutionRegistrationSource(PolicyExecutionCatalog catalog)
            => _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public string SourceId => "native.policy.execution.v1";

        public void RegisterExecutions(SyncRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class NativePolicyPlannerRegistrationSource
        : IProductionPlannerRegistrationSource
    {
        private readonly PolicyPlannerCatalog _catalog;

        internal NativePolicyPlannerRegistrationSource(
            IPolicyRevisionPlanningPort revisions, ISkillMasteryPlanningPort skills)
            => _catalog = new PolicyPlannerCatalog(
                revisions ?? throw new ArgumentNullException(nameof(revisions)),
                skills ?? throw new ArgumentNullException(nameof(skills)));

        public string SourceId => "native.policy.planner.v1";

        public void RegisterHostPlanners(HostCommandPlannerRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }
}
