using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.Native;

namespace ONI_Together.Multiplayer.Integration.Modules.Tools
{
    internal sealed class ToolsExecutionCatalog
    {
        private readonly NativeBuildToolProductionPorts _ports;
        private readonly NativeMutationGate _mutationGate;

        internal ToolsExecutionCatalog(
            NativeBuildToolProductionPorts ports,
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
                ToolRegistrationIds.BuildCommit,
                ToolExecutionKinds.Build,
                CommandScope.Building,
                new BuildCommitCodec(),
                _ports.BuildTargets,
                _ports.BuildExecutor));

        private void RegisterAreaTools(SyncRegistryBuilder builder)
        {
            builder.Add(Create(
                ToolRegistrationIds.AreaAttackCommit,
                ToolExecutionKinds.AreaAttack,
                CommandScope.CellRange,
                new AreaToolCommitCodec(),
                _ports.CellRangeTargets,
                new AttackToolCommandExecutor(_ports.ToolCommands)));
            builder.Add(Create(
                ToolRegistrationIds.AreaCaptureCommit,
                ToolExecutionKinds.AreaCapture,
                CommandScope.CellRange,
                new AreaToolCommitCodec(),
                _ports.CellRangeTargets,
                new CaptureToolCommandExecutor(_ports.ToolCommands)));
        }

        private void RegisterCellDragTools(SyncRegistryBuilder builder)
        {
            RegisterCellDrag(builder, ToolRegistrationIds.CellDragCancelCommit,
                ToolExecutionKinds.CellDragCancel, CellDragToolKind.Cancel);
            RegisterCellDrag(builder, ToolRegistrationIds.CellDragClearCommit,
                ToolExecutionKinds.CellDragClear, CellDragToolKind.Clear);
            RegisterCellDrag(builder, ToolRegistrationIds.CellDragDeconstructCommit,
                ToolExecutionKinds.CellDragDeconstruct, CellDragToolKind.Deconstruct);
            RegisterCellDrag(builder, ToolRegistrationIds.CellDragDisinfectCommit,
                ToolExecutionKinds.CellDragDisinfect, CellDragToolKind.Disinfect);
            RegisterCellDrag(builder, ToolRegistrationIds.CellDragEmptyPipeCommit,
                ToolExecutionKinds.CellDragEmptyPipe, CellDragToolKind.EmptyPipe);
            RegisterCellDrag(builder, ToolRegistrationIds.CellDragHarvestCommit,
                ToolExecutionKinds.CellDragHarvest, CellDragToolKind.Harvest);
            RegisterCellDrag(builder, ToolRegistrationIds.CellDragMopCommit,
                ToolExecutionKinds.CellDragMop, CellDragToolKind.Mop);
            RegisterCellDrag(builder, ToolRegistrationIds.CellDragPrioritizeCommit,
                ToolExecutionKinds.CellDragPrioritize, CellDragToolKind.Prioritize);
        }

        private void RegisterCellUtilityTools(SyncRegistryBuilder builder)
        {
            builder.Add(Create(
                ToolRegistrationIds.DisconnectCommit,
                ToolExecutionKinds.Disconnect,
                CommandScope.CellRange,
                new DisconnectCommitCodec(),
                _ports.CellRangeTargets,
                new DisconnectCommandExecutor(_ports.ToolCommands)));
            builder.Add(Create(
                ToolRegistrationIds.DigCommit,
                ToolExecutionKinds.Dig,
                CommandScope.CellRange,
                new DigCommitCodec(),
                _ports.CellRangeTargets,
                new DigCommandExecutor(_ports.ToolCommands)));
        }

        private void RegisterBuildingLifecycleTools(SyncRegistryBuilder builder)
        {
            RegisterBuildingLifecycle(builder,
                ToolRegistrationIds.BuildingQueueDeconstructionCommit,
                ToolExecutionKinds.BuildingQueueDeconstruction,
                BuildingLifecycleAction.QueueDeconstruction);
            RegisterBuildingLifecycle(builder,
                ToolRegistrationIds.BuildingCancelDeconstructionCommit,
                ToolExecutionKinds.BuildingCancelDeconstruction,
                BuildingLifecycleAction.CancelDeconstruction);
            RegisterBuildingLifecycle(builder,
                ToolRegistrationIds.BuildingCancelConstructionCommit,
                ToolExecutionKinds.BuildingCancelConstruction,
                BuildingLifecycleAction.CancelConstruction);
            builder.Add(Create(
                ToolRegistrationIds.CopySettingsCommit,
                ToolExecutionKinds.CopySettings,
                CommandScope.Building,
                new CopySettingsCommitCodec(),
                _ports.CopySettingsTargets,
                new CopySettingsCommandExecutor(_ports.ToolCommands)));
        }

        private void RegisterEntityTools(SyncRegistryBuilder builder)
        {
            RegisterMove(builder, ToolRegistrationIds.MoveMonitorCommit,
                ToolExecutionKinds.MoveMonitor, MoveNativeRoute.Monitor);
            RegisterMove(builder, ToolRegistrationIds.MoveMovableCommit,
                ToolExecutionKinds.MoveMovable, MoveNativeRoute.Movable);
            builder.Add(Create(
                ToolRegistrationIds.EntityPriorityCommit,
                ToolExecutionKinds.EntityPriority,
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
            SyncCommandDescriptor descriptor = ToolsExecutionContracts.Require(id);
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
