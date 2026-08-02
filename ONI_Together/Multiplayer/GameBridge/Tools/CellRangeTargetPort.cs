using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.Tools
{
    public sealed class ResolvedCellRangeTarget : IResolvedSyncTarget
    {
        public SyncTargetId TargetId { get; }

        public ResolvedCellRangeTarget(SyncTargetId targetId)
        {
            TargetId = targetId ?? throw new ArgumentNullException(nameof(targetId));
            if (targetId.Scope != CommandScope.CellRange)
                throw new ArgumentException(
                    "Resolved cell target must use CellRange scope.", nameof(targetId));
        }
    }

    public interface ICellRangeTargetPort<TPayload>
        : ISyncTargetResolver<TPayload, ResolvedCellRangeTarget>
        where TPayload : ICommandPayload { }

    public sealed class CopySettingsTargetResolver
        : ISyncTargetResolver<CopySettingsCommit, ResolvedEntityTarget>
    {
        private readonly IdentityLookupTargetResolver<CopySettingsCommit> _existing;

        public CopySettingsTargetResolver(
            IIdentityLookup lookup,
            INativeTargetHandlePort nativeTargets)
        {
            _existing = new IdentityLookupTargetResolver<CopySettingsCommit>(
                lookup ?? throw new ArgumentNullException(nameof(lookup)),
                nativeTargets ?? throw new ArgumentNullException(nameof(nativeTargets)));
        }

        public bool TryResolve(
            CopySettingsCommit payload,
            SyncTargetId target,
            out ResolvedEntityTarget resolvedTarget,
            out TargetResolutionFailure failure)
        {
            if (!_existing.TryResolve(
                    payload, target, out resolvedTarget, out failure))
                return false;
            if (_existing.TryResolve(
                    payload,
                    payload.SourceTargetId,
                    out ResolvedEntityTarget _,
                    out failure))
                return true;
            resolvedTarget = null;
            return false;
        }
    }
}
