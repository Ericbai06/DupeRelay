using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.World
{
    public sealed class ResolvedWorldValueTarget : IResolvedSyncTarget
    {
        public SyncTargetId TargetId { get; }
        public ResolvedWorldValueTarget(SyncTargetId targetId)
            => TargetId = targetId ?? throw new ArgumentNullException(nameof(targetId));
    }

    public sealed class WorldExecutionCatalog
    {
        private readonly IWorldStateTargetPort _targets;
        private readonly IAssignmentNativePort _assignments;
        private readonly IBuildingConfigurationNativePort _buildingConfig;
        private readonly IEntityNameNativePort _names;
        private readonly IResearchNativePort _research;
        private readonly IRedAlertNativePort _redAlert;
        private readonly IGameplaySpeedNativePort _speed;
        private readonly INativeEventTargetPort _nativeEventTargets;
        private readonly IncubationMaterializer _incubation;
        private readonly NativeMutationGate _gate;

        public WorldExecutionCatalog(
            IWorldStateTargetPort targets,
            IAssignmentNativePort assignments,
            IBuildingConfigurationNativePort buildingConfig,
            IEntityNameNativePort names,
            IResearchNativePort research,
            IRedAlertNativePort redAlert,
            IGameplaySpeedNativePort speed,
            IIncubationNativePort nativeEvents,
            INativeEventTargetPort nativeEventTargets,
            IncubationMaterializer incubation,
            NativeMutationGate gate)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _assignments = assignments ?? throw new ArgumentNullException(nameof(assignments));
            _buildingConfig = buildingConfig ?? throw new ArgumentNullException(nameof(buildingConfig));
            _names = names ?? throw new ArgumentNullException(nameof(names));
            _research = research ?? throw new ArgumentNullException(nameof(research));
            _redAlert = redAlert ?? throw new ArgumentNullException(nameof(redAlert));
            _speed = speed ?? throw new ArgumentNullException(nameof(speed));
            _ = nativeEvents ?? throw new ArgumentNullException(nameof(nativeEvents));
            _nativeEventTargets = nativeEventTargets ?? throw new ArgumentNullException(nameof(nativeEventTargets));
            _incubation = incubation ?? throw new ArgumentNullException(nameof(incubation));
            _gate = gate ?? throw new ArgumentNullException(nameof(gate));
        }

        public void Register(SyncRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            builder.Add(EntityRegistration(
                WorldContractIds.AssignmentCommit, 2101, CommandScope.Entity,
                new WorldCommandCodec<AssignmentCommit>(), "world.assignment.execute.v1",
                new AssignmentExecutor(_assignments, _targets)));
            builder.Add(EntityRegistration(
                WorldContractIds.BuildingConfigCommit, 2102, CommandScope.Building,
                new WorldCommandCodec<BuildingConfigurationCommit>(), "world.building-config.execute.v1",
                new BuildingConfigExecutor(_buildingConfig)));
            builder.Add(EntityRegistration(
                WorldContractIds.EntityNameCommit, 2103, CommandScope.Entity,
                new WorldCommandCodec<EntityNameCommit>(), "world.entity-name.execute.v1",
                new EntityNameExecutor(_names)));
            builder.Add(ValueRegistration(
                WorldContractIds.ResearchCommit, 2104, CommandScope.Global,
                new WorldCommandCodec<ResearchCommit>(), "world.research.execute.v1",
                new GlobalResolver<ResearchCommit>(), new ResearchExecutor(_research)));
            builder.Add(ValueRegistration(
                WorldContractIds.RedAlertCommit, 2105, CommandScope.World,
                new WorldCommandCodec<RedAlertCommit>(), "world.red-alert.execute.v1",
                new RedAlertResolver(), new RedAlertExecutor(_redAlert)));
            builder.Add(ValueRegistration(
                WorldContractIds.GameplaySpeedCommit, 2106, CommandScope.Global,
                new WorldCommandCodec<GameplaySpeedCommit>(), "world.gameplay-speed.execute.v1",
                new GlobalResolver<GameplaySpeedCommit>(), new SpeedExecutor(_speed)));
            builder.Add(Create(
                WorldContractIds.IncubationTransitionCommit, 2108, CommandScope.Building,
                new WorldCommandCodec<IncubationTransitionCommit>(), "world.incubation-transition.execute.v1",
                AuthorityPolicy.HostOnly,
                new IncubationResolver(_nativeEventTargets),
                new IncubationExecutor(_incubation)));
        }

        private ISyncRegistration EntityRegistration<TPayload>(
            RegistryId id,
            int kind,
            CommandScope scope,
            ICommandPayloadCodec<TPayload> codec,
            string handlerId,
            ITypedCommandExecutor<TPayload, ResolvedEntityTarget> executor)
            where TPayload : ICommandPayload
            => Create(
                id, kind, scope, codec, handlerId, AuthorityPolicy.AnyReadyPeer,
                new EntityResolver<TPayload>(_targets), executor);

        private ISyncRegistration ValueRegistration<TPayload>(
            RegistryId id,
            int kind,
            CommandScope scope,
            ICommandPayloadCodec<TPayload> codec,
            string handlerId,
            ISyncTargetResolver<TPayload, ResolvedWorldValueTarget> resolver,
            ITypedCommandExecutor<TPayload, ResolvedWorldValueTarget> executor)
            where TPayload : ICommandPayload
            => Create(id, kind, scope, codec, handlerId,
                AuthorityPolicy.AnyReadyPeer, resolver, executor);

        private ISyncRegistration Create<TPayload, TTarget>(
            RegistryId id,
            int kind,
            CommandScope scope,
            ICommandPayloadCodec<TPayload> codec,
            string handlerId,
            AuthorityPolicy authorityPolicy,
            ISyncTargetResolver<TPayload, TTarget> resolver,
            ITypedCommandExecutor<TPayload, TTarget> executor)
            where TPayload : ICommandPayload
            where TTarget : IResolvedSyncTarget
        {
            string executionSchemaId = "world.execution.v1/"
                + typeof(TPayload).FullName + "/" + typeof(TTarget).FullName;
            var descriptor = new SyncCommandDescriptor(
                handlerId,
                executionSchemaId,
                "world.binding.v1/" + handlerId + "/native.2025.759664");
            var bindings = new SyncHandlerBinding<TPayload, TTarget>(
                authorityPolicy,
                new SyncPayloadBinding<TPayload>(new SyncCodecBinding<TPayload>(
                    "world.command.canonical-json.v1/" + typeof(TPayload).Name, codec)),
                new SyncExecutionBinding<TPayload, TTarget>(
                    new SyncTargetBinding<TPayload, TTarget>(
                        "world.target.v1/" + typeof(TPayload).Name, resolver),
                    new SyncExecutorBinding<TPayload, TTarget>(
                        "world.executor.v1/" + typeof(TPayload).Name,
                        new NativeMutationCommandExecutor<TPayload, TTarget>(_gate, executor))));
            return new SyncRegistration<TPayload, TTarget>(
                new SyncRegistrationIdentity(id, new CommandKind(kind), scope),
                descriptor,
                bindings);
        }

        private sealed class EntityResolver<TPayload>
            : ISyncTargetResolver<TPayload, ResolvedEntityTarget>
            where TPayload : ICommandPayload
        {
            private readonly IWorldStateTargetPort _targets;
            internal EntityResolver(IWorldStateTargetPort targets) => _targets = targets;
            public bool TryResolve(TPayload payload, SyncTargetId target, out ResolvedEntityTarget resolvedTarget, out TargetResolutionFailure failure)
                => _targets.TryResolve(target, out resolvedTarget, out failure);
        }

        private sealed class GlobalResolver<TPayload>
            : ISyncTargetResolver<TPayload, ResolvedWorldValueTarget>
            where TPayload : ICommandPayload
        {
            public bool TryResolve(TPayload payload, SyncTargetId target, out ResolvedWorldValueTarget resolvedTarget, out TargetResolutionFailure failure)
                => ResolveExact(target, SyncTargetId.Global(), out resolvedTarget, out failure);
        }

        private sealed class RedAlertResolver
            : ISyncTargetResolver<RedAlertCommit, ResolvedWorldValueTarget>
        {
            public bool TryResolve(RedAlertCommit payload, SyncTargetId target, out ResolvedWorldValueTarget resolvedTarget, out TargetResolutionFailure failure)
                => ResolveExact(target, SyncTargetId.World(payload.WorldId), out resolvedTarget, out failure);
        }

        private sealed class IncubationResolver
            : ISyncTargetResolver<IncubationTransitionCommit, ResolvedEntityTarget>
        {
            private readonly INativeEventTargetPort _targets;
            internal IncubationResolver(INativeEventTargetPort targets) => _targets = targets;
            public bool TryResolve(IncubationTransitionCommit payload, SyncTargetId target, out ResolvedEntityTarget resolvedTarget, out TargetResolutionFailure failure)
            {
                if (!payload.IncubatorTarget.Equals(target))
                {
                    resolvedTarget = null;
                    failure = TargetResolutionFailure.RevisionMismatch;
                    return false;
                }
                return _targets.TryResolveIncubator(payload, out resolvedTarget, out failure);
            }
        }

        private static bool ResolveExact(
            SyncTargetId actual,
            SyncTargetId expected,
            out ResolvedWorldValueTarget resolved,
            out TargetResolutionFailure failure)
        {
            if (actual != null && actual.Equals(expected))
            {
                resolved = new ResolvedWorldValueTarget(actual);
                failure = TargetResolutionFailure.None;
                return true;
            }
            resolved = null;
            failure = TargetResolutionFailure.ScopeMismatch;
            return false;
        }

        private sealed class AssignmentExecutor : ITypedCommandExecutor<AssignmentCommit, ResolvedEntityTarget>
        {
            private readonly IAssignmentNativePort _port;
            private readonly IWorldStateTargetPort _targets;
            internal AssignmentExecutor(IAssignmentNativePort port, IWorldStateTargetPort targets) { _port = port; _targets = targets; }
            public CommandExecutionResult Execute(AssignmentCommit payload, ResolvedEntityTarget target, CommandExecutionContext context)
            {
                ResolvedEntityTarget assignee = null;
                if (payload.Assignee != null && !_targets.TryResolve(payload.Assignee, out assignee, out TargetResolutionFailure failure))
                    return CommandExecutionResult.Failure("Assignment assignee resolution failed: " + failure);
                _port.Apply(payload, target, assignee);
                return CommandExecutionResult.Success;
            }
        }

        private sealed class BuildingConfigExecutor : ITypedCommandExecutor<BuildingConfigurationCommit, ResolvedEntityTarget>
        {
            private readonly IBuildingConfigurationNativePort _port;
            internal BuildingConfigExecutor(IBuildingConfigurationNativePort port) => _port = port;
            public CommandExecutionResult Execute(BuildingConfigurationCommit payload, ResolvedEntityTarget target, CommandExecutionContext context) { _port.Apply(payload, target); return CommandExecutionResult.Success; }
        }

        private sealed class EntityNameExecutor : ITypedCommandExecutor<EntityNameCommit, ResolvedEntityTarget>
        {
            private readonly IEntityNameNativePort _port;
            internal EntityNameExecutor(IEntityNameNativePort port) => _port = port;
            public CommandExecutionResult Execute(EntityNameCommit payload, ResolvedEntityTarget target, CommandExecutionContext context) { _port.Apply(payload, target); return CommandExecutionResult.Success; }
        }

        private sealed class ResearchExecutor : ITypedCommandExecutor<ResearchCommit, ResolvedWorldValueTarget>
        {
            private readonly IResearchNativePort _port;
            internal ResearchExecutor(IResearchNativePort port) => _port = port;
            public CommandExecutionResult Execute(ResearchCommit payload, ResolvedWorldValueTarget target, CommandExecutionContext context) { _port.Apply(payload); return CommandExecutionResult.Success; }
        }

        private sealed class RedAlertExecutor : ITypedCommandExecutor<RedAlertCommit, ResolvedWorldValueTarget>
        {
            private readonly IRedAlertNativePort _port;
            internal RedAlertExecutor(IRedAlertNativePort port) => _port = port;
            public CommandExecutionResult Execute(RedAlertCommit payload, ResolvedWorldValueTarget target, CommandExecutionContext context) { _port.Apply(payload); return CommandExecutionResult.Success; }
        }

        private sealed class SpeedExecutor : ITypedCommandExecutor<GameplaySpeedCommit, ResolvedWorldValueTarget>
        {
            private readonly IGameplaySpeedNativePort _port;
            internal SpeedExecutor(IGameplaySpeedNativePort port) => _port = port;
            public CommandExecutionResult Execute(GameplaySpeedCommit payload, ResolvedWorldValueTarget target, CommandExecutionContext context) { _port.Apply(payload); return CommandExecutionResult.Success; }
        }

        private sealed class IncubationExecutor
            : ITypedCommandExecutor<IncubationTransitionCommit, ResolvedEntityTarget>
        {
            private readonly IncubationMaterializer _materializer;
            internal IncubationExecutor(IncubationMaterializer materializer) => _materializer = materializer;
            public CommandExecutionResult Execute(IncubationTransitionCommit payload, ResolvedEntityTarget target, CommandExecutionContext context)
            {
                _materializer.Apply(payload, target);
                return CommandExecutionResult.Success;
            }
        }
    }
}
