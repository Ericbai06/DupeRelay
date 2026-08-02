using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;

namespace ONI_Together.Multiplayer.GameBridge.Tools
{
    public sealed class ToolPriority
    {
        public int PriorityClass { get; }
        public int PriorityValue { get; }

        public ToolPriority(int priorityClass, int priorityValue)
        {
            PriorityClass = priorityClass;
            PriorityValue = priorityValue;
        }
    }

    public sealed class AreaToolCommit : ICommandPayload
    {
        public int WorldId { get; }
        public int CellStart { get; }
        public int CellEnd { get; }
        public WorldPosition Min { get; }
        public WorldPosition Max { get; }
        public ToolPriority Priority { get; }

        public AreaToolCommit(
            int worldId,
            int cellStart,
            int cellEnd,
            WorldPosition min,
            WorldPosition max,
            ToolPriority priority)
        {
            if (worldId < 0 || cellStart < 0 || cellEnd < cellStart)
                throw new ArgumentOutOfRangeException(nameof(worldId));
            WorldId = worldId;
            CellStart = cellStart;
            CellEnd = cellEnd;
            Min = min;
            Max = max;
            Priority = priority ?? throw new ArgumentNullException(nameof(priority));
        }
    }

    public enum CellDragToolKind
    {
        Cancel = 1,
        Clear = 2,
        Deconstruct = 3,
        Disinfect = 4,
        EmptyPipe = 5,
        Harvest = 6,
        Mop = 7,
        Prioritize = 8
    }

    public sealed class CellDragCommit : ICommandPayload
    {
        private readonly string[] _enabledFilters;

        public CellDragToolKind Kind { get; }
        public int WorldId { get; }
        public int Cell { get; }
        public int DistanceFromOrigin { get; }
        public ToolPriority Priority { get; }
        public IReadOnlyList<string> EnabledFilters => Array.AsReadOnly(_enabledFilters);

        public CellDragCommit(
            CellDragToolKind kind,
            int worldId,
            int cell,
            int distanceFromOrigin,
            ToolPriority priority,
            IEnumerable<string> enabledFilters)
        {
            if (!Enum.IsDefined(typeof(CellDragToolKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (worldId < 0 || cell < 0 || distanceFromOrigin < 0)
                throw new ArgumentOutOfRangeException(nameof(worldId));
            Kind = kind;
            WorldId = worldId;
            Cell = cell;
            DistanceFromOrigin = distanceFromOrigin;
            Priority = priority ?? throw new ArgumentNullException(nameof(priority));
            _enabledFilters = enabledFilters?.ToArray()
                ?? throw new ArgumentNullException(nameof(enabledFilters));
            if (_enabledFilters.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("Filter ids cannot be empty.", nameof(enabledFilters));
        }
    }

    public sealed class DisconnectCommit : ICommandPayload
    {
        public int WorldId { get; }
        public int CellStart { get; }
        public int CellEnd { get; }
        public WorldPosition DownPosition { get; }
        public WorldPosition UpPosition { get; }

        public DisconnectCommit(
            int worldId,
            int cellStart,
            int cellEnd,
            WorldPosition downPosition,
            WorldPosition upPosition)
        {
            if (worldId < 0 || cellStart < 0 || cellEnd < cellStart)
                throw new ArgumentOutOfRangeException(nameof(worldId));
            WorldId = worldId;
            CellStart = cellStart;
            CellEnd = cellEnd;
            DownPosition = downPosition;
            UpPosition = upPosition;
        }
    }

    public sealed class DigCommit : ICommandPayload
    {
        public int WorldId { get; }
        public int Cell { get; }
        public int AnimationDelay { get; }
        public ToolPriority Priority { get; }

        public DigCommit(
            int worldId,
            int cell,
            int animationDelay,
            ToolPriority priority)
        {
            if (worldId < 0 || cell < 0 || animationDelay < 0)
                throw new ArgumentOutOfRangeException(nameof(worldId));
            WorldId = worldId;
            Cell = cell;
            AnimationDelay = animationDelay;
            Priority = priority ?? throw new ArgumentNullException(nameof(priority));
        }
    }

    public enum BuildingLifecycleAction
    {
        QueueDeconstruction = 1,
        CancelDeconstruction = 2,
        CancelConstruction = 3
    }

    public sealed class BuildingLifecycleCommit : ICommandPayload
    {
        public BuildingLifecycleAction Action { get; }

        public BuildingLifecycleCommit(BuildingLifecycleAction action)
        {
            if (!Enum.IsDefined(typeof(BuildingLifecycleAction), action))
                throw new ArgumentOutOfRangeException(nameof(action));
            Action = action;
        }
    }

    public sealed class CopySettingsCommit : ICommandPayload
    {
        public SyncTargetId SourceTargetId { get; }

        public CopySettingsCommit(SyncTargetId sourceTargetId)
        {
            SourceTargetId = sourceTargetId
                ?? throw new ArgumentNullException(nameof(sourceTargetId));
            if (sourceTargetId.Scope != CommandScope.Building)
                throw new ArgumentException(
                    "Copy-settings source must use Building scope.",
                    nameof(sourceTargetId));
        }
    }

    public sealed class MoveCommit : ICommandPayload
    {
        public int DestinationWorldId { get; }
        public int Cell { get; }

        public MoveCommit(int destinationWorldId, int cell)
        {
            if (destinationWorldId < 0 || cell < 0)
                throw new ArgumentOutOfRangeException(nameof(destinationWorldId));
            DestinationWorldId = destinationWorldId;
            Cell = cell;
        }
    }

    public enum MoveNativeRoute
    {
        Monitor = 1,
        Movable = 2
    }

    public sealed class MovePlanningResult
    {
        public MoveNativeRoute Route { get; }
        public RegistryId ExecutionRegistrationId { get; }

        public MovePlanningResult(MoveNativeRoute route)
        {
            if (!Enum.IsDefined(typeof(MoveNativeRoute), route))
                throw new ArgumentOutOfRangeException(nameof(route));
            Route = route;
            ExecutionRegistrationId = new RegistryId(route switch
            {
                MoveNativeRoute.Monitor => ToolContractIds.MoveMonitorCommit,
                MoveNativeRoute.Movable => ToolContractIds.MoveMovableCommit,
                _ => throw new ArgumentOutOfRangeException(nameof(route))
            });
        }
    }

    public interface IMovePlanningReadPort
    {
        MovePlanningResult Plan(SyncTargetId target);
    }

    public sealed class EntityPriorityCommit : ICommandPayload
    {
        public ToolPriority Priority { get; }

        public EntityPriorityCommit(ToolPriority priority)
        {
            Priority = priority ?? throw new ArgumentNullException(nameof(priority));
        }
    }

    public interface IAttackToolNativePort { void Apply(AreaToolCommit commit); }
    public interface ICaptureToolNativePort { void Apply(AreaToolCommit commit); }
    public interface ICellDragToolNativePort { void Apply(CellDragCommit commit); }
    public interface IDisconnectToolNativePort { void Apply(DisconnectCommit commit); }
    public interface IDigToolNativePort { void Apply(DigCommit commit); }
    public interface IBuildingLifecycleNativePort
    {
        void Apply(BuildingLifecycleCommit commit, IResolvedSyncTarget target);
    }
    public interface ICopySettingsNativePort
    {
        void Apply(CopySettingsCommit commit, IResolvedSyncTarget destination);
    }
    public interface ICopySettingsPresentationPort
    {
        void Refresh(IResolvedSyncTarget destination);
    }
    public interface IMoveNativePort
    {
        void Apply(
            MoveCommit commit,
            IResolvedSyncTarget target,
            MoveNativeRoute route);
    }
    public interface IEntityPriorityNativePort
    {
        void Apply(EntityPriorityCommit commit, IResolvedSyncTarget target);
    }
}
