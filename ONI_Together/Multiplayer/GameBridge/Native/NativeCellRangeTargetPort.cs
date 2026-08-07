using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Tools;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeCellRangeTargetPort :
        ICellRangeTargetPort<AreaToolCommit>,
        ICellRangeTargetPort<CellDragCommit>,
        ICellRangeTargetPort<DisconnectCommit>,
        ICellRangeTargetPort<DigCommit>
    {
        public bool TryResolve(
            AreaToolCommit payload,
            SyncTargetId target,
            out ResolvedCellRangeTarget resolvedTarget,
            out TargetResolutionFailure failure)
        {
            if (payload == null)
                throw new System.ArgumentNullException(nameof(payload));
            if (target == null
                || payload.WorldId != target.WorldId
                || payload.CellStart != target.CellStart
                || payload.CellEnd != target.CellEnd
                || PositionCell(payload.Min) != target.CellStart
                || PositionCell(payload.Max) != target.CellEnd)
                return Fail(TargetResolutionFailure.RevisionMismatch,
                    out resolvedTarget, out failure);
            return Resolve(target, out resolvedTarget, out failure);
        }

        public bool TryResolve(
            CellDragCommit payload,
            SyncTargetId target,
            out ResolvedCellRangeTarget resolvedTarget,
            out TargetResolutionFailure failure)
        {
            if (payload == null)
                throw new System.ArgumentNullException(nameof(payload));
            if (target == null
                || payload.WorldId != target.WorldId
                || payload.Cell != target.CellStart
                || payload.Cell != target.CellEnd)
                return Fail(TargetResolutionFailure.RevisionMismatch,
                    out resolvedTarget, out failure);
            return Resolve(target, out resolvedTarget, out failure);
        }

        public bool TryResolve(
            DisconnectCommit payload,
            SyncTargetId target,
            out ResolvedCellRangeTarget resolvedTarget,
            out TargetResolutionFailure failure)
        {
            if (payload == null)
                throw new System.ArgumentNullException(nameof(payload));
            if (target == null
                || payload.WorldId != target.WorldId
                || payload.CellStart != target.CellStart
                || payload.CellEnd != target.CellEnd
                || PositionCell(payload.DownPosition) != target.CellStart
                || PositionCell(payload.UpPosition) != target.CellEnd)
                return Fail(TargetResolutionFailure.RevisionMismatch,
                    out resolvedTarget, out failure);
            return Resolve(target, out resolvedTarget, out failure);
        }

        public bool TryResolve(
            DigCommit payload,
            SyncTargetId target,
            out ResolvedCellRangeTarget resolvedTarget,
            out TargetResolutionFailure failure)
        {
            if (payload == null)
                throw new System.ArgumentNullException(nameof(payload));
            if (target == null
                || payload.WorldId != target.WorldId
                || payload.Cell != target.CellStart
                || payload.Cell != target.CellEnd)
                return Fail(TargetResolutionFailure.RevisionMismatch,
                    out resolvedTarget, out failure);
            return Resolve(target, out resolvedTarget, out failure);
        }

        private static bool Resolve(
            SyncTargetId target,
            out ResolvedCellRangeTarget resolvedTarget,
            out TargetResolutionFailure failure)
        {
            resolvedTarget = null;
            if (target == null || target.Scope != CommandScope.CellRange)
            {
                failure = TargetResolutionFailure.ScopeMismatch;
                return false;
            }
            for (int cell = target.CellStart; cell <= target.CellEnd; cell++)
            {
                if (!Grid.IsValidCell(cell)
                    || Grid.WorldIdx[cell] != target.WorldId)
                {
                    failure = TargetResolutionFailure.Missing;
                    return false;
                }
                if (cell == int.MaxValue)
                    break;
            }
            resolvedTarget = new ResolvedCellRangeTarget(target);
            failure = TargetResolutionFailure.None;
            return true;
        }

        private static bool Fail(
            TargetResolutionFailure reason,
            out ResolvedCellRangeTarget target,
            out TargetResolutionFailure failure)
        {
            target = null;
            failure = reason;
            return false;
        }

        private static int PositionCell(
            ONI_Together.Multiplayer.GameBridge.Build.WorldPosition position)
            => Grid.PosToCell(new UnityEngine.Vector3(
                position.X, position.Y, position.Z));
    }
}
