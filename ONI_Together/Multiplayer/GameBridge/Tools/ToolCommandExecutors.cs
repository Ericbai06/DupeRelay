using System;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.Tools
{
    public sealed class AttackToolCommandExecutor
        : ITypedCommandExecutor<AreaToolCommit, ResolvedCellRangeTarget>
    {
        private readonly IAttackToolNativePort _port;

        public AttackToolCommandExecutor(IAttackToolNativePort port)
            => _port = port ?? throw new ArgumentNullException(nameof(port));

        public CommandExecutionResult Execute(
            AreaToolCommit payload,
            ResolvedCellRangeTarget target,
            CommandExecutionContext context)
        {
            Require(payload, target, context);
            _port.Apply(payload);
            return CommandExecutionResult.Success;
        }

        private static void Require(
            AreaToolCommit payload,
            ResolvedCellRangeTarget target,
            CommandExecutionContext context)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (context == null) throw new ArgumentNullException(nameof(context));
        }
    }

    public sealed class CaptureToolCommandExecutor
        : ITypedCommandExecutor<AreaToolCommit, ResolvedCellRangeTarget>
    {
        private readonly ICaptureToolNativePort _port;

        public CaptureToolCommandExecutor(ICaptureToolNativePort port)
            => _port = port ?? throw new ArgumentNullException(nameof(port));

        public CommandExecutionResult Execute(
            AreaToolCommit payload,
            ResolvedCellRangeTarget target,
            CommandExecutionContext context)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (context == null) throw new ArgumentNullException(nameof(context));
            _port.Apply(payload);
            return CommandExecutionResult.Success;
        }
    }

    public sealed class CellDragCommandExecutor
        : ITypedCommandExecutor<CellDragCommit, ResolvedCellRangeTarget>
    {
        private readonly ICellDragToolNativePort _port;
        private readonly CellDragToolKind _expectedKind;
        public CellDragCommandExecutor(
            ICellDragToolNativePort port,
            CellDragToolKind expectedKind)
        {
            _port = port ?? throw new ArgumentNullException(nameof(port));
            if (!Enum.IsDefined(typeof(CellDragToolKind), expectedKind))
                throw new ArgumentOutOfRangeException(nameof(expectedKind));
            _expectedKind = expectedKind;
        }
        public CommandExecutionResult Execute(CellDragCommit payload,
            ResolvedCellRangeTarget target, CommandExecutionContext context)
        {
            Require.All(payload, target, context);
            if (payload.Kind != _expectedKind)
                throw new InvalidOperationException(
                    "Cell-drag payload does not match its execution registration.");
            _port.Apply(payload);
            return CommandExecutionResult.Success;
        }
    }

    public sealed class DisconnectCommandExecutor
        : ITypedCommandExecutor<DisconnectCommit, ResolvedCellRangeTarget>
    {
        private readonly IDisconnectToolNativePort _port;
        public DisconnectCommandExecutor(IDisconnectToolNativePort port)
            => _port = port ?? throw new ArgumentNullException(nameof(port));
        public CommandExecutionResult Execute(DisconnectCommit payload,
            ResolvedCellRangeTarget target, CommandExecutionContext context)
        {
            Require.All(payload, target, context); _port.Apply(payload);
            return CommandExecutionResult.Success;
        }
    }

    public sealed class DigCommandExecutor
        : ITypedCommandExecutor<DigCommit, ResolvedCellRangeTarget>
    {
        private readonly IDigToolNativePort _port;
        public DigCommandExecutor(IDigToolNativePort port)
            => _port = port ?? throw new ArgumentNullException(nameof(port));
        public CommandExecutionResult Execute(DigCommit payload,
            ResolvedCellRangeTarget target, CommandExecutionContext context)
        {
            Require.All(payload, target, context); _port.Apply(payload);
            return CommandExecutionResult.Success;
        }
    }

    public sealed class BuildingLifecycleCommandExecutor
        : ITypedCommandExecutor<BuildingLifecycleCommit, ResolvedEntityTarget>
    {
        private readonly IBuildingLifecycleNativePort _port;
        private readonly BuildingLifecycleAction _expectedAction;
        public BuildingLifecycleCommandExecutor(
            IBuildingLifecycleNativePort port,
            BuildingLifecycleAction expectedAction)
        {
            _port = port ?? throw new ArgumentNullException(nameof(port));
            if (!Enum.IsDefined(typeof(BuildingLifecycleAction), expectedAction))
                throw new ArgumentOutOfRangeException(nameof(expectedAction));
            _expectedAction = expectedAction;
        }
        public CommandExecutionResult Execute(BuildingLifecycleCommit payload,
            ResolvedEntityTarget target, CommandExecutionContext context)
        {
            Require.All(payload, target, context);
            if (payload.Action != _expectedAction)
                throw new InvalidOperationException(
                    "Building lifecycle payload does not match its execution registration.");
            _port.Apply(payload, target);
            return CommandExecutionResult.Success;
        }
    }

    public sealed class CopySettingsCommandExecutor
        : ITypedCommandExecutor<CopySettingsCommit, ResolvedEntityTarget>
    {
        private readonly ICopySettingsNativePort _port;
        public CopySettingsCommandExecutor(ICopySettingsNativePort port)
            => _port = port ?? throw new ArgumentNullException(nameof(port));
        public CommandExecutionResult Execute(CopySettingsCommit payload,
            ResolvedEntityTarget target, CommandExecutionContext context)
        {
            Require.All(payload, target, context); _port.Apply(payload, target);
            return CommandExecutionResult.Success;
        }
    }

    public sealed class MoveCommandExecutor
        : ITypedCommandExecutor<MoveCommit, ResolvedEntityTarget>
    {
        private readonly IMoveNativePort _port;
        private readonly MoveNativeRoute _route;
        public MoveCommandExecutor(IMoveNativePort port, MoveNativeRoute route)
        {
            _port = port ?? throw new ArgumentNullException(nameof(port));
            if (!Enum.IsDefined(typeof(MoveNativeRoute), route))
                throw new ArgumentOutOfRangeException(nameof(route));
            _route = route;
        }
        public CommandExecutionResult Execute(MoveCommit payload,
            ResolvedEntityTarget target, CommandExecutionContext context)
        {
            Require.All(payload, target, context);
            _port.Apply(payload, target, _route);
            return CommandExecutionResult.Success;
        }
    }

    public sealed class EntityPriorityCommandExecutor
        : ITypedCommandExecutor<EntityPriorityCommit, ResolvedEntityTarget>
    {
        private readonly IEntityPriorityNativePort _port;
        public EntityPriorityCommandExecutor(IEntityPriorityNativePort port)
            => _port = port ?? throw new ArgumentNullException(nameof(port));
        public CommandExecutionResult Execute(EntityPriorityCommit payload,
            ResolvedEntityTarget target, CommandExecutionContext context)
        {
            Require.All(payload, target, context); _port.Apply(payload, target);
            return CommandExecutionResult.Success;
        }
    }

    internal static class Require
    {
        public static void All<TPayload, TTarget>(
            TPayload payload, TTarget target, CommandExecutionContext context)
            where TPayload : class where TTarget : class
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (context == null) throw new ArgumentNullException(nameof(context));
        }
    }
}
