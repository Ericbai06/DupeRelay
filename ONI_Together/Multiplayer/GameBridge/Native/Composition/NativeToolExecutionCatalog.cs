using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Tools;

namespace ONI_Together.Multiplayer.GameBridge.Native.Composition
{
    internal sealed class NativeToolExecutionCatalog
    {
        private readonly NativeBuildToolProductionPorts _ports;
        private readonly NativeMutationGate _mutationGate;

        internal NativeToolExecutionCatalog(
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
                NativeToolRegistrationIds.BuildCommit,
                NativeToolExecutionKinds.Build,
                CommandScope.Building,
                new BuildCommitCodec(),
                _ports.BuildTargets,
                _ports.BuildExecutor));

        private void RegisterAreaTools(SyncRegistryBuilder builder)
        {
            builder.Add(Create(
                NativeToolRegistrationIds.AreaAttackCommit,
                NativeToolExecutionKinds.AreaAttack,
                CommandScope.CellRange,
                new AreaToolCommitCodec(),
                _ports.CellRangeTargets,
                new AttackToolCommandExecutor(_ports.ToolCommands)));
            builder.Add(Create(
                NativeToolRegistrationIds.AreaCaptureCommit,
                NativeToolExecutionKinds.AreaCapture,
                CommandScope.CellRange,
                new AreaToolCommitCodec(),
                _ports.CellRangeTargets,
                new CaptureToolCommandExecutor(_ports.ToolCommands)));
        }

        private void RegisterCellDragTools(SyncRegistryBuilder builder)
        {
            RegisterCellDrag(builder, NativeToolRegistrationIds.CellDragCancelCommit,
                NativeToolExecutionKinds.CellDragCancel, CellDragToolKind.Cancel);
            RegisterCellDrag(builder, NativeToolRegistrationIds.CellDragClearCommit,
                NativeToolExecutionKinds.CellDragClear, CellDragToolKind.Clear);
            RegisterCellDrag(builder, NativeToolRegistrationIds.CellDragDeconstructCommit,
                NativeToolExecutionKinds.CellDragDeconstruct, CellDragToolKind.Deconstruct);
            RegisterCellDrag(builder, NativeToolRegistrationIds.CellDragDisinfectCommit,
                NativeToolExecutionKinds.CellDragDisinfect, CellDragToolKind.Disinfect);
            RegisterCellDrag(builder, NativeToolRegistrationIds.CellDragEmptyPipeCommit,
                NativeToolExecutionKinds.CellDragEmptyPipe, CellDragToolKind.EmptyPipe);
            RegisterCellDrag(builder, NativeToolRegistrationIds.CellDragHarvestCommit,
                NativeToolExecutionKinds.CellDragHarvest, CellDragToolKind.Harvest);
            RegisterCellDrag(builder, NativeToolRegistrationIds.CellDragMopCommit,
                NativeToolExecutionKinds.CellDragMop, CellDragToolKind.Mop);
            RegisterCellDrag(builder, NativeToolRegistrationIds.CellDragPrioritizeCommit,
                NativeToolExecutionKinds.CellDragPrioritize, CellDragToolKind.Prioritize);
        }

        private void RegisterCellUtilityTools(SyncRegistryBuilder builder)
        {
            builder.Add(Create(
                NativeToolRegistrationIds.DisconnectCommit,
                NativeToolExecutionKinds.Disconnect,
                CommandScope.CellRange,
                new DisconnectCommitCodec(),
                _ports.CellRangeTargets,
                new DisconnectCommandExecutor(_ports.ToolCommands)));
            builder.Add(Create(
                NativeToolRegistrationIds.DigCommit,
                NativeToolExecutionKinds.Dig,
                CommandScope.CellRange,
                new DigCommitCodec(),
                _ports.CellRangeTargets,
                new DigCommandExecutor(_ports.ToolCommands)));
        }

        private void RegisterBuildingLifecycleTools(SyncRegistryBuilder builder)
        {
            RegisterBuildingLifecycle(builder,
                NativeToolRegistrationIds.BuildingQueueDeconstructionCommit,
                NativeToolExecutionKinds.BuildingQueueDeconstruction,
                BuildingLifecycleAction.QueueDeconstruction);
            RegisterBuildingLifecycle(builder,
                NativeToolRegistrationIds.BuildingCancelDeconstructionCommit,
                NativeToolExecutionKinds.BuildingCancelDeconstruction,
                BuildingLifecycleAction.CancelDeconstruction);
            RegisterBuildingLifecycle(builder,
                NativeToolRegistrationIds.BuildingCancelConstructionCommit,
                NativeToolExecutionKinds.BuildingCancelConstruction,
                BuildingLifecycleAction.CancelConstruction);
            builder.Add(Create(
                NativeToolRegistrationIds.CopySettingsCommit,
                NativeToolExecutionKinds.CopySettings,
                CommandScope.Building,
                new CopySettingsCommitCodec(),
                _ports.CopySettingsTargets,
                new CopySettingsCommandExecutor(_ports.ToolCommands)));
        }

        private void RegisterEntityTools(SyncRegistryBuilder builder)
        {
            RegisterMove(builder, NativeToolRegistrationIds.MoveMonitorCommit,
                NativeToolExecutionKinds.MoveMonitor, MoveNativeRoute.Monitor);
            RegisterMove(builder, NativeToolRegistrationIds.MoveMovableCommit,
                NativeToolExecutionKinds.MoveMovable, MoveNativeRoute.Movable);
            builder.Add(Create(
                NativeToolRegistrationIds.EntityPriorityCommit,
                NativeToolExecutionKinds.EntityPriority,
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
            SyncCommandDescriptor descriptor = NativeToolExecutionContracts.Require(id);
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
