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
using ONI_Together.Multiplayer.GameBridge.U59.Social;
using ONI_Together.Multiplayer.GameBridge.U59.World;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.Multiplayer.GameBridge.U59.Composition
{
    internal sealed class U59EntityLifecycleExecutionSource
        : IProductionExecutionRegistrationSource
    {
        private readonly EntityLifecycleExecutionCatalog _catalog;

        internal U59EntityLifecycleExecutionSource(
            EntityLifecycleExecutionCatalog catalog)
            => _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public string SourceId => "u59.entity.lifecycle.execution.v1";

        public void RegisterExecutions(SyncRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class U59WorldRegistrationDependencies
    {
        internal U59EntityMaterializationComposition Entities { get; }
        internal U59WorldTargetPorts Targets { get; }
        internal U59WorldStateCommandPorts State { get; }

        internal U59WorldRegistrationDependencies(
            U59EntityMaterializationComposition entities)
        {
            Entities = entities ?? throw new ArgumentNullException(nameof(entities));
            Targets = new U59WorldTargetPorts(entities.Lifecycles, entities.NativeTargets);
            State = new U59WorldStateCommandPorts(
                entities.NativeTargets,
                entities.PermitIssuer,
                entities.WorldIngress);
        }
    }

    internal sealed class U59WorldProposalRegistrationSource
        : IProductionProposalRegistrationSource
    {
        private readonly WorldProposalCatalog _catalog = new();

        public string SourceId => "u59.world.proposal.v1";

        public void RegisterProposals(ProposalRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class U59WorldExecutionRegistrationSource
        : IProductionExecutionRegistrationSource
    {
        private readonly WorldExecutionCatalog _catalog;

        internal U59WorldExecutionRegistrationSource(
            U59WorldRegistrationDependencies dependencies)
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

        public string SourceId => "u59.world.execution.v1";

        public void RegisterExecutions(SyncRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class U59WorldPlannerRegistrationSource
        : IProductionPlannerRegistrationSource
    {
        private readonly WorldStatePlannerCatalog _catalog;

        internal U59WorldPlannerRegistrationSource(
            U59WorldRegistrationDependencies dependencies)
        {
            if (dependencies == null)
                throw new ArgumentNullException(nameof(dependencies));
            _catalog = new WorldStatePlannerCatalog(
                new AuthoritativeWorldRevisionPlanningPort(),
                new U59BuildingConfigurationAdmissionPort(
                    dependencies.Targets,
                    dependencies.Entities.NativeTargets));
        }

        public string SourceId => "u59.world.planner.v1";

        public void RegisterHostPlanners(HostCommandPlannerRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class U59ToolsRegistrationDependencies
    {
        internal U59BuildToolProductionPorts Ports { get; }
        internal NativeMutationGate MutationGate { get; }

        internal U59ToolsRegistrationDependencies(
            U59EntityMaterializationComposition entities,
            ToolHarmonyIngressBindings ingressBindings)
        {
            if (entities == null) throw new ArgumentNullException(nameof(entities));
            if (ingressBindings == null)
                throw new ArgumentNullException(nameof(ingressBindings));
            Ports = U59BuildToolProductionPorts.Create(
                entities.NativeTargets,
                new U59BuildToolProductionDependencies(
                    new U59BuildLifecycleDependencies(
                        entities.Lifecycles,
                        entities.Building,
                        new BuildingIdentityReservationPort(
                            entities.Lifecycles.CreateIdentityReservationPort())),
                    entities.MutationGate,
                    new U59ToolHarmonyDependencies(
                        ingressBindings,
                        entities.PermitIssuer)));
            MutationGate = entities.MutationGate;
        }
    }

    internal sealed class U59ToolsProposalRegistrationSource
        : IProductionProposalRegistrationSource
    {
        public string SourceId => "u59.tools.proposal.v1";

        public void RegisterProposals(ProposalRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            Add<BuildProposal>(builder, U59ToolRegistrationIds.BuildProposal,
                CommandScope.CellRange, "tools.proposal.v1/build",
                new BuildProposalCodec(), new[] { U59ToolRegistrationIds.BuildCommit });
            Add<CellRangeToolProposal>(builder, U59ToolRegistrationIds.CellRangeProposal,
                CommandScope.CellRange, "tools.proposal.v1/cell-range",
                new CellRangeToolProposalCodec(), CellRangeOutputs());
            Add<BuildingLifecycleProposal>(builder,
                U59ToolRegistrationIds.BuildingLifecycleProposal,
                CommandScope.Building, "tools.proposal.v1/building-lifecycle",
                new BuildingLifecycleProposalCodec(), BuildingLifecycleOutputs());
            Add<CopySettingsProposal>(builder,
                U59ToolRegistrationIds.CopySettingsProposal,
                CommandScope.Building, "tools.proposal.v1/copy-settings",
                new CopySettingsProposalCodec(),
                new[] { U59ToolRegistrationIds.CopySettingsCommit });
            Add<MoveProposal>(builder, U59ToolRegistrationIds.MoveProposal,
                CommandScope.Entity, "tools.proposal.v1/move",
                new MoveProposalCodec(), new[]
                {
                    U59ToolRegistrationIds.MoveMonitorCommit,
                    U59ToolRegistrationIds.MoveMovableCommit
                });
            Add<EntityPriorityProposal>(builder,
                U59ToolRegistrationIds.EntityPriorityProposal,
                CommandScope.Entity, "tools.proposal.v1/entity-priority",
                new EntityPriorityProposalCodec(),
                new[] { U59ToolRegistrationIds.EntityPriorityCommit });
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
                U59ToolRegistrationIds.AreaAttackCommit,
                U59ToolRegistrationIds.AreaCaptureCommit,
                U59ToolRegistrationIds.CellDragCancelCommit,
                U59ToolRegistrationIds.CellDragClearCommit,
                U59ToolRegistrationIds.CellDragDeconstructCommit,
                U59ToolRegistrationIds.CellDragDisinfectCommit,
                U59ToolRegistrationIds.CellDragEmptyPipeCommit,
                U59ToolRegistrationIds.CellDragHarvestCommit,
                U59ToolRegistrationIds.CellDragMopCommit,
                U59ToolRegistrationIds.CellDragPrioritizeCommit,
                U59ToolRegistrationIds.DisconnectCommit,
                U59ToolRegistrationIds.DigCommit
            };

        private static IEnumerable<RegistryId> BuildingLifecycleOutputs()
            => new[]
            {
                U59ToolRegistrationIds.BuildingQueueDeconstructionCommit,
                U59ToolRegistrationIds.BuildingCancelDeconstructionCommit,
                U59ToolRegistrationIds.BuildingCancelConstructionCommit
            };
    }

    internal sealed class U59ToolsExecutionRegistrationSource
        : IProductionExecutionRegistrationSource
    {
        private readonly U59ToolExecutionCatalog _catalog;

        internal U59ToolsExecutionRegistrationSource(
            U59ToolsRegistrationDependencies dependencies)
        {
            if (dependencies == null)
                throw new ArgumentNullException(nameof(dependencies));
            _catalog = new U59ToolExecutionCatalog(
                dependencies.Ports,
                dependencies.MutationGate);
        }

        public string SourceId => "u59.tools.execution.v1";

        public void RegisterExecutions(SyncRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class U59ToolsPlannerRegistrationSource
        : IProductionPlannerRegistrationSource
    {
        private readonly U59ToolPlannerCatalog _catalog;

        internal U59ToolsPlannerRegistrationSource(
            U59ToolsRegistrationDependencies dependencies)
            => _catalog = new U59ToolPlannerCatalog(
                (dependencies ?? throw new ArgumentNullException(nameof(dependencies))).Ports);

        public string SourceId => "u59.tools.planner.v1";

        public void RegisterHostPlanners(HostCommandPlannerRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class U59SocialProposalRegistrationSource
        : IProductionProposalRegistrationSource
    {
        private readonly SocialProposalCatalog _catalog;

        internal U59SocialProposalRegistrationSource(SocialProposalCatalog catalog)
            => _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public string SourceId => "u59.social.proposal.v1";

        public void RegisterProposals(ProposalRegistryBuilder builder)
            => _catalog.RegisterSchedules(
                builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class U59SocialExecutionRegistrationSource
        : IProductionExecutionRegistrationSource
    {
        private readonly SocialExecutionCatalog _catalog;

        internal U59SocialExecutionRegistrationSource(SocialExecutionCatalog catalog)
            => _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public string SourceId => "u59.social.execution.v1";

        public void RegisterExecutions(SyncRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class U59SocialPlannerRegistrationSource
        : IProductionPlannerRegistrationSource
    {
        private readonly SchedulePlannerCatalog _catalog;

        internal U59SocialPlannerRegistrationSource(IPolicyRevisionPlanningPort revisions)
            => _catalog = new SchedulePlannerCatalog(
                revisions ?? throw new ArgumentNullException(nameof(revisions)));

        public string SourceId => "u59.social.planner.v1";

        public void RegisterHostPlanners(HostCommandPlannerRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class U59PolicyProposalRegistrationSource
        : IProductionProposalRegistrationSource
    {
        private readonly SocialProposalCatalog _catalog;

        internal U59PolicyProposalRegistrationSource(SocialProposalCatalog catalog)
            => _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public string SourceId => "u59.policy.proposal.v1";

        public void RegisterProposals(ProposalRegistryBuilder builder)
            => _catalog.RegisterPolicies(
                builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class U59PolicyExecutionRegistrationSource
        : IProductionExecutionRegistrationSource
    {
        private readonly PolicyExecutionCatalog _catalog;

        internal U59PolicyExecutionRegistrationSource(PolicyExecutionCatalog catalog)
            => _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public string SourceId => "u59.policy.execution.v1";

        public void RegisterExecutions(SyncRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }

    internal sealed class U59PolicyPlannerRegistrationSource
        : IProductionPlannerRegistrationSource
    {
        private readonly PolicyPlannerCatalog _catalog;

        internal U59PolicyPlannerRegistrationSource(IPolicyRevisionPlanningPort revisions)
            => _catalog = new PolicyPlannerCatalog(
                revisions ?? throw new ArgumentNullException(nameof(revisions)));

        public string SourceId => "u59.policy.planner.v1";

        public void RegisterHostPlanners(HostCommandPlannerRegistryBuilder builder)
            => _catalog.Register(builder ?? throw new ArgumentNullException(nameof(builder)));
    }
}
