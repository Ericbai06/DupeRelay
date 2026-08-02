using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;

namespace ONI_Together.Multiplayer.GameBridge.Tools
{
    public static class ToolContractIds
    {
        public const string BuildProposal = "tools.build.proposal.v1";
        public const string CellRangeProposal = "tools.cell-range.proposal.v1";
        public const string BuildingLifecycleProposal = "tools.building-lifecycle.proposal.v1";
        public const string CopySettingsProposal = "tools.copy-settings.proposal.v1";
        public const string MoveProposal = "tools.move.proposal.v1";
        public const string EntityPriorityProposal = "tools.entity-priority.proposal.v1";
        public const string DigProposalReturnAdapter =
            "tools.dig.proposal-return.v1";

        public const string AreaAttackCommit = "tools.area.attack.commit.v1";
        public const string AreaCaptureCommit = "tools.area.capture.commit.v1";
        public const string CellDragCancelCommit = "tools.cell-drag.cancel.commit.v1";
        public const string CellDragClearCommit = "tools.cell-drag.clear.commit.v1";
        public const string CellDragDeconstructCommit = "tools.cell-drag.deconstruct.commit.v1";
        public const string CellDragDisinfectCommit = "tools.cell-drag.disinfect.commit.v1";
        public const string CellDragEmptyPipeCommit = "tools.cell-drag.empty-pipe.commit.v1";
        public const string CellDragHarvestCommit = "tools.cell-drag.harvest.commit.v1";
        public const string CellDragMopCommit = "tools.cell-drag.mop.commit.v1";
        public const string CellDragPrioritizeCommit = "tools.cell-drag.prioritize.commit.v1";
        public const string DisconnectCommit = "tools.disconnect.commit.v1";
        public const string DigCommit = "tools.dig.commit.v1";
        public const string BuildingQueueDeconstructionCommit =
            "tools.building.queue-deconstruction.commit.v1";
        public const string BuildingCancelDeconstructionCommit =
            "tools.building.cancel-deconstruction.commit.v1";
        public const string BuildingCancelConstructionCommit =
            "tools.building.cancel-construction.commit.v1";
        public const string CopySettingsCommit = "tools.copy-settings.commit.v1";
        public const string MoveMonitorCommit = "tools.move.monitor.commit.v1";
        public const string MoveMovableCommit = "tools.move.movable.commit.v1";
        public const string EntityPriorityCommit = "tools.entity-priority.commit.v1";
        public const string BuildCommit = "tools.build.commit.v1";
    }

    public enum CellRangeToolAction
    {
        Attack = 1,
        Capture = 2,
        Cancel = 3,
        Clear = 4,
        Dig = 5,
        Disconnect = 6,
        Disinfect = 7,
        EmptyPipe = 8,
        Harvest = 9,
        Mop = 10,
        CellPriority = 11,
        Deconstruct = 12
    }

    public sealed class CellRangeToolProposal : ICommandProposal
    {
        private readonly string[] _enabledFilters;

        public CellRangeToolAction Action { get; }
        public int WorldId { get; }
        public int CellStart { get; }
        public int CellEnd { get; }
        public WorldPosition Min { get; }
        public WorldPosition Max { get; }
        public int DistanceFromOrigin { get; }
        public int AnimationDelay { get; }
        public ToolPriority Priority { get; }
        public IReadOnlyList<string> EnabledFilters => Array.AsReadOnly(_enabledFilters);

        public CellRangeToolProposal(
            CellRangeToolAction action,
            int worldId,
            int cellStart,
            int cellEnd,
            WorldPosition min,
            WorldPosition max,
            int distanceFromOrigin,
            int animationDelay,
            ToolPriority priority,
            IEnumerable<string> enabledFilters)
        {
            if (!Enum.IsDefined(typeof(CellRangeToolAction), action))
                throw new ArgumentOutOfRangeException(nameof(action));
            if (worldId < 0 || cellStart < 0 || cellEnd < cellStart)
                throw new ArgumentOutOfRangeException(nameof(worldId));
            if (distanceFromOrigin < 0 || animationDelay < 0)
                throw new ArgumentOutOfRangeException(nameof(distanceFromOrigin));
            _enabledFilters = enabledFilters?.ToArray()
                ?? throw new ArgumentNullException(nameof(enabledFilters));
            if (_enabledFilters.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("Filter ids cannot be empty.", nameof(enabledFilters));
            Action = action;
            WorldId = worldId;
            CellStart = cellStart;
            CellEnd = cellEnd;
            Min = min;
            Max = max;
            DistanceFromOrigin = distanceFromOrigin;
            AnimationDelay = animationDelay;
            Priority = priority ?? throw new ArgumentNullException(nameof(priority));
        }

        public SyncTargetId ToProposalTarget()
            => SyncTargetId.Cells(WorldId, CellStart, CellEnd);
    }

    public sealed class BuildingLifecycleProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public BuildingLifecycleAction Action { get; }

        public BuildingLifecycleProposal(
            SyncTargetId target,
            BuildingLifecycleAction action)
        {
            Target = ToolProposalValidation.RequireEntityTarget(target, nameof(target));
            if (!Enum.IsDefined(typeof(BuildingLifecycleAction), action))
                throw new ArgumentOutOfRangeException(nameof(action));
            Action = action;
        }
    }

    public sealed class CopySettingsProposal : ICommandProposal
    {
        public SyncTargetId Source { get; }
        public SyncTargetId Destination { get; }

        public CopySettingsProposal(SyncTargetId source, SyncTargetId destination)
        {
            Source = ToolProposalValidation.RequireBuildingTarget(source, nameof(source));
            Destination = ToolProposalValidation.RequireBuildingTarget(
                destination, nameof(destination));
        }
    }

    public sealed class MoveProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public int DestinationWorldId { get; }
        public int Cell { get; }

        public MoveProposal(SyncTargetId target, int destinationWorldId, int cell)
        {
            Target = ToolProposalValidation.RequireEntityTarget(target, nameof(target));
            if (destinationWorldId < 0 || cell < 0)
                throw new ArgumentOutOfRangeException(nameof(destinationWorldId));
            DestinationWorldId = destinationWorldId;
            Cell = cell;
        }
    }

    public sealed class EntityPriorityProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public ToolPriority Priority { get; }

        public EntityPriorityProposal(SyncTargetId target, ToolPriority priority)
        {
            Target = ToolProposalValidation.RequireEntityTarget(target, nameof(target));
            Priority = priority ?? throw new ArgumentNullException(nameof(priority));
        }
    }

    internal static class ToolProposalValidation
    {
        public static SyncTargetId RequireEntityTarget(
            SyncTargetId target,
            string parameterName)
        {
            if (target == null)
                throw new ArgumentNullException(parameterName);
            if (target.Scope != CommandScope.Entity
                && target.Scope != CommandScope.Building)
                throw new ArgumentException(
                    "Tool target must be lifecycle-bound.", parameterName);
            return target;
        }

        public static SyncTargetId RequireBuildingTarget(
            SyncTargetId target,
            string parameterName)
        {
            if (target == null)
                throw new ArgumentNullException(parameterName);
            if (target.Scope != CommandScope.Building)
                throw new ArgumentException(
                    "Tool target must use Building scope.", parameterName);
            return target;
        }
    }
}
