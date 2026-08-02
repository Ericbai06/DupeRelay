using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Tools;

namespace ONI_Together.Multiplayer.GameBridge.U59.Composition
{
    internal sealed class U59ToolExecutionCatalog
    {
        private readonly U59BuildToolProductionPorts _ports;
        private readonly NativeMutationGate _mutationGate;

        internal U59ToolExecutionCatalog(
            U59BuildToolProductionPorts ports,
            NativeMutationGate mutationGate)
        {
            _ports = ports ?? throw new ArgumentNullException(nameof(ports));
            _mutationGate = mutationGate
                ?? throw new ArgumentNullException(nameof(mutationGate));
        }

        internal void Register(SyncRegistryBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            RegisterBuild(builder);
            RegisterAreaTools(builder);
            RegisterCellDragTools(builder);
            RegisterCellUtilityTools(builder);
            RegisterBuildingLifecycleTools(builder);
            RegisterEntityTools(builder);
        }

        private void RegisterBuild(SyncRegistryBuilder builder)
            => builder.Add(Create(
                U59ToolRegistrationIds.BuildCommit,
                U59ToolExecutionKinds.Build,
                CommandScope.Building,
                new BuildCommitCodec(),
                _ports.BuildTargets,
                _ports.BuildExecutor));

        private void RegisterAreaTools(SyncRegistryBuilder builder)
        {
            builder.Add(Create(
                U59ToolRegistrationIds.AreaAttackCommit,
                U59ToolExecutionKinds.AreaAttack,
                CommandScope.CellRange,
                new AreaToolCommitCodec(),
                _ports.CellRangeTargets,
                new AttackToolCommandExecutor(_ports.ToolCommands)));
            builder.Add(Create(
                U59ToolRegistrationIds.AreaCaptureCommit,
                U59ToolExecutionKinds.AreaCapture,
                CommandScope.CellRange,
                new AreaToolCommitCodec(),
                _ports.CellRangeTargets,
                new CaptureToolCommandExecutor(_ports.ToolCommands)));
        }

        private void RegisterCellDragTools(SyncRegistryBuilder builder)
        {
            RegisterCellDrag(builder, U59ToolRegistrationIds.CellDragCancelCommit,
                U59ToolExecutionKinds.CellDragCancel, CellDragToolKind.Cancel);
            RegisterCellDrag(builder, U59ToolRegistrationIds.CellDragClearCommit,
                U59ToolExecutionKinds.CellDragClear, CellDragToolKind.Clear);
            RegisterCellDrag(builder, U59ToolRegistrationIds.CellDragDeconstructCommit,
                U59ToolExecutionKinds.CellDragDeconstruct, CellDragToolKind.Deconstruct);
            RegisterCellDrag(builder, U59ToolRegistrationIds.CellDragDisinfectCommit,
                U59ToolExecutionKinds.CellDragDisinfect, CellDragToolKind.Disinfect);
            RegisterCellDrag(builder, U59ToolRegistrationIds.CellDragEmptyPipeCommit,
                U59ToolExecutionKinds.CellDragEmptyPipe, CellDragToolKind.EmptyPipe);
            RegisterCellDrag(builder, U59ToolRegistrationIds.CellDragHarvestCommit,
                U59ToolExecutionKinds.CellDragHarvest, CellDragToolKind.Harvest);
            RegisterCellDrag(builder, U59ToolRegistrationIds.CellDragMopCommit,
                U59ToolExecutionKinds.CellDragMop, CellDragToolKind.Mop);
            RegisterCellDrag(builder, U59ToolRegistrationIds.CellDragPrioritizeCommit,
                U59ToolExecutionKinds.CellDragPrioritize, CellDragToolKind.Prioritize);
        }

        private void RegisterCellUtilityTools(SyncRegistryBuilder builder)
        {
            builder.Add(Create(
                U59ToolRegistrationIds.DisconnectCommit,
                U59ToolExecutionKinds.Disconnect,
                CommandScope.CellRange,
                new DisconnectCommitCodec(),
                _ports.CellRangeTargets,
                new DisconnectCommandExecutor(_ports.ToolCommands)));
            builder.Add(Create(
                U59ToolRegistrationIds.DigCommit,
                U59ToolExecutionKinds.Dig,
                CommandScope.CellRange,
                new DigCommitCodec(),
                _ports.CellRangeTargets,
                new DigCommandExecutor(_ports.ToolCommands)));
        }

        private void RegisterBuildingLifecycleTools(SyncRegistryBuilder builder)
        {
            RegisterBuildingLifecycle(builder,
                U59ToolRegistrationIds.BuildingQueueDeconstructionCommit,
                U59ToolExecutionKinds.BuildingQueueDeconstruction,
                BuildingLifecycleAction.QueueDeconstruction);
            RegisterBuildingLifecycle(builder,
                U59ToolRegistrationIds.BuildingCancelDeconstructionCommit,
                U59ToolExecutionKinds.BuildingCancelDeconstruction,
                BuildingLifecycleAction.CancelDeconstruction);
            RegisterBuildingLifecycle(builder,
                U59ToolRegistrationIds.BuildingCancelConstructionCommit,
                U59ToolExecutionKinds.BuildingCancelConstruction,
                BuildingLifecycleAction.CancelConstruction);
            builder.Add(Create(
                U59ToolRegistrationIds.CopySettingsCommit,
                U59ToolExecutionKinds.CopySettings,
                CommandScope.Building,
                new CopySettingsCommitCodec(),
                _ports.CopySettingsTargets,
                new CopySettingsCommandExecutor(_ports.ToolCommands)));
        }

        private void RegisterEntityTools(SyncRegistryBuilder builder)
        {
            RegisterMove(builder, U59ToolRegistrationIds.MoveMonitorCommit,
                U59ToolExecutionKinds.MoveMonitor, MoveNativeRoute.Monitor);
            RegisterMove(builder, U59ToolRegistrationIds.MoveMovableCommit,
                U59ToolExecutionKinds.MoveMovable, MoveNativeRoute.Movable);
            builder.Add(Create(
                U59ToolRegistrationIds.EntityPriorityCommit,
                U59ToolExecutionKinds.EntityPriority,
                CommandScope.Entity,
                new EntityPriorityCommitCodec(),
                _ports.EntityPriorityTargets,
                new EntityPriorityCommandExecutor(_ports.ToolCommands)));
        }

        private void RegisterCellDrag(
            SyncRegistryBuilder builder,
            RegistryId id,
            int kind,
            CellDragToolKind expectedKind)
            => builder.Add(Create(
                id,
                kind,
                CommandScope.CellRange,
                new CellDragCommitCodec(),
                _ports.CellRangeTargets,
                new CellDragCommandExecutor(_ports.ToolCommands, expectedKind)));

        private void RegisterBuildingLifecycle(
            SyncRegistryBuilder builder,
            RegistryId id,
            int kind,
            BuildingLifecycleAction expectedAction)
            => builder.Add(Create(
                id,
                kind,
                CommandScope.Building,
                new BuildingLifecycleCommitCodec(),
                _ports.BuildingLifecycleTargets,
                new BuildingLifecycleCommandExecutor(
                    _ports.ToolCommands, expectedAction)));

        private void RegisterMove(
            SyncRegistryBuilder builder,
            RegistryId id,
            int kind,
            MoveNativeRoute route)
            => builder.Add(Create(
                id,
                kind,
                CommandScope.Entity,
                new MoveCommitCodec(),
                _ports.MoveTargets,
                new MoveCommandExecutor(_ports.ToolCommands, route)));

        private SyncRegistration<TPayload, TTarget> Create<TPayload, TTarget>(
            RegistryId id,
            int kind,
            CommandScope scope,
            ICommandPayloadCodec<TPayload> codec,
            ISyncTargetResolver<TPayload, TTarget> target,
            ITypedCommandExecutor<TPayload, TTarget> executor)
            where TPayload : ICommandPayload
            where TTarget : IResolvedSyncTarget
        {
            SyncCommandDescriptor descriptor = U59ToolExecutionContracts.Require(id);
            var bindings = new SyncHandlerBinding<TPayload, TTarget>(
                AuthorityPolicy.AnyReadyPeer,
                new SyncPayloadBinding<TPayload>(
                    new SyncCodecBinding<TPayload>(
                        "tools.command.v1/" + id.Value, codec)),
                new SyncExecutionBinding<TPayload, TTarget>(
                    new SyncTargetBinding<TPayload, TTarget>(
                        "tools.target.v1/" + id.Value, target),
                    new SyncExecutorBinding<TPayload, TTarget>(
                        "tools.executor.v1/" + id.Value,
                        new NativeMutationCommandExecutor<TPayload, TTarget>(
                            _mutationGate, executor))));
            return new SyncRegistration<TPayload, TTarget>(
                new SyncRegistrationIdentity(id, new CommandKind(kind), scope),
                descriptor,
                bindings);
        }
    }
}
