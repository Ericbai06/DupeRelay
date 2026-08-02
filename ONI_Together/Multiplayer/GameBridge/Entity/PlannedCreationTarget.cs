using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public sealed class PlannedCreationTarget : IResolvedSyncTarget
    {
        public SyncTargetId TargetId { get; }
        public EntityLifecycleIdentity Identity { get; }
        public ExpectedBindingDescriptor ExpectedBinding { get; }

        public PlannedCreationTarget(
            SyncTargetId targetId,
            EntityLifecycleIdentity identity,
            ExpectedBindingDescriptor expectedBinding)
        {
            TargetId = targetId ?? throw new ArgumentNullException(nameof(targetId));
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            ExpectedBinding = expectedBinding
                ?? throw new ArgumentNullException(nameof(expectedBinding));
            if (targetId.Scope != CommandScope.Entity
                && targetId.Scope != CommandScope.Building)
                throw new ArgumentException(
                    "Creation target must use entity or building scope.",
                    nameof(targetId));
            if (!identity.ToTarget(targetId.Scope).Equals(targetId))
                throw new ArgumentException(
                    "Creation target does not exactly match the planned identity.",
                    nameof(targetId));
            if (!expectedBinding.Matches(identity))
                throw new ArgumentException(
                    "Creation binding does not exactly match the planned identity.",
                    nameof(expectedBinding));
        }
    }

    public sealed class BuildPlannedCreationTargetBinding
        : ISyncTargetResolver<BuildCommit, PlannedCreationTarget>
    {
        public bool TryResolve(
            BuildCommit payload,
            SyncTargetId target,
            out PlannedCreationTarget resolvedTarget,
            out TargetResolutionFailure failure)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (payload == null)
                throw new ArgumentNullException(nameof(payload));
            if (target.Scope != CommandScope.Building)
                return Fail(TargetResolutionFailure.ScopeMismatch, out resolvedTarget, out failure);
            if (!payload.Identity.ToTarget(CommandScope.Building).Equals(target)
                || !payload.ExpectedBinding.Matches(payload.Identity))
                return Fail(TargetResolutionFailure.RevisionMismatch, out resolvedTarget, out failure);
            resolvedTarget = new PlannedCreationTarget(
                target, payload.Identity, payload.ExpectedBinding);
            failure = TargetResolutionFailure.None;
            return true;
        }

        private static bool Fail(
            TargetResolutionFailure reason,
            out PlannedCreationTarget target,
            out TargetResolutionFailure failure)
        {
            target = null;
            failure = reason;
            return false;
        }
    }
}
