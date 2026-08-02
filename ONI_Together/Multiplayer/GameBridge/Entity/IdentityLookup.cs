using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public enum IdentityLookupStatus
    {
        Found = 1,
        Missing = 2,
        RevisionMismatch = 3,
        Tombstoned = 4,
        ScopeMismatch = 5
    }

    public sealed class IdentityLookupResult
    {
        public IdentityLookupStatus Status { get; }
        public EntityLifecycleIdentity Identity { get; }

        private IdentityLookupResult(
            IdentityLookupStatus status,
            EntityLifecycleIdentity identity)
        {
            Status = status;
            Identity = identity;
        }

        public static IdentityLookupResult Found(EntityLifecycleIdentity identity)
            => new(IdentityLookupStatus.Found,
                identity ?? throw new ArgumentNullException(nameof(identity)));

        public static IdentityLookupResult Failure(
            IdentityLookupStatus status,
            EntityLifecycleIdentity identity = null)
        {
            if (status == IdentityLookupStatus.Found)
                throw new ArgumentOutOfRangeException(nameof(status));
            return new IdentityLookupResult(status, identity);
        }
    }

    public sealed class ResolvedEntityTarget : IResolvedSyncTarget
    {
        public SyncTargetId TargetId { get; }
        public EntityLifecycleIdentity Identity { get; }

        public ResolvedEntityTarget(
            SyncTargetId targetId,
            EntityLifecycleIdentity identity)
        {
            TargetId = targetId ?? throw new ArgumentNullException(nameof(targetId));
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        }
    }

    public interface INativeTargetHandlePort
    {
        TargetResolutionFailure ValidateBoundTarget(IResolvedSyncTarget target);
        void Forget(EntityLifecycleIdentity identity);
    }

    public interface IIdentityLookup
    {
        IdentityLookupResult Lookup(SyncTargetId target);
    }

    public interface IEntityLifecycleOperationLookup
    {
        IdentityLookupResult Lookup(
            EntityLifecycleOperation operation,
            SyncTargetId target);
    }

    public sealed class IdentityLookupTargetResolver<TPayload>
        : ISyncTargetResolver<TPayload, ResolvedEntityTarget>
        where TPayload : ICommandPayload
    {
        private readonly IIdentityLookup _lookup;
        private readonly INativeTargetHandlePort _nativeTargets;

        public IdentityLookupTargetResolver(
            IIdentityLookup lookup,
            INativeTargetHandlePort nativeTargets)
        {
            _lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
            _nativeTargets = nativeTargets
                ?? throw new ArgumentNullException(nameof(nativeTargets));
        }

        public bool TryResolve(
            TPayload payload,
            SyncTargetId target,
            out ResolvedEntityTarget resolvedTarget,
            out TargetResolutionFailure failure)
        {
            if (payload == null)
                throw new ArgumentNullException(nameof(payload));
            IdentityLookupResult result = _lookup.Lookup(target);
            failure = result.Status switch
            {
                IdentityLookupStatus.Found => TargetResolutionFailure.None,
                IdentityLookupStatus.Missing => TargetResolutionFailure.Missing,
                IdentityLookupStatus.RevisionMismatch => TargetResolutionFailure.RevisionMismatch,
                IdentityLookupStatus.Tombstoned => TargetResolutionFailure.Tombstoned,
                IdentityLookupStatus.ScopeMismatch => TargetResolutionFailure.ScopeMismatch,
                _ => throw new ArgumentOutOfRangeException()
            };
            if (failure != TargetResolutionFailure.None)
            {
                resolvedTarget = null;
                return false;
            }
            resolvedTarget = new ResolvedEntityTarget(target, result.Identity);
            failure = _nativeTargets.ValidateBoundTarget(resolvedTarget);
            if (failure == TargetResolutionFailure.None)
                return true;
            resolvedTarget = null;
            return false;
        }
    }
}
