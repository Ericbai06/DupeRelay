using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.GameBridge.Native.World
{
    public sealed class NativeWorldTargetPorts : IWorldStateTargetPort, INativeEventTargetPort
    {
        private readonly LifecycleRegistry _lifecycles;
        private readonly NativeTargetHandlePort _nativeTargets;

        public NativeWorldTargetPorts(
            LifecycleRegistry lifecycles,
            NativeTargetHandlePort nativeTargets)
        {
            _lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            _nativeTargets = nativeTargets ?? throw new ArgumentNullException(nameof(nativeTargets));
        }

        public bool TryResolve(
            SyncTargetId target,
            out ResolvedEntityTarget resolved,
            out TargetResolutionFailure failure)
            => TryResolveTarget(target, out resolved, out failure);

        public bool TryResolveIncubator(
            IncubationTransitionCommit commit,
            out ResolvedEntityTarget target,
            out TargetResolutionFailure failure)
        {
            if (commit == null)
                throw new ArgumentNullException(nameof(commit));
            return TryResolveTarget(commit.IncubatorTarget, out target, out failure);
        }

        private bool TryResolveTarget(
            SyncTargetId target,
            out ResolvedEntityTarget resolved,
            out TargetResolutionFailure failure)
        {
            IdentityLookupResult lookup = _lifecycles.Lookup(target);
            failure = Map(lookup.Status);
            if (failure != TargetResolutionFailure.None)
            {
                resolved = null;
                return false;
            }
            resolved = new ResolvedEntityTarget(target, lookup.Identity);
            failure = _nativeTargets.ValidateBoundTarget(resolved);
            if (failure == TargetResolutionFailure.None)
                return true;
            resolved = null;
            return false;
        }

        private static TargetResolutionFailure Map(IdentityLookupStatus status)
            => status switch
            {
                IdentityLookupStatus.Found => TargetResolutionFailure.None,
                IdentityLookupStatus.Missing => TargetResolutionFailure.Missing,
                IdentityLookupStatus.RevisionMismatch => TargetResolutionFailure.RevisionMismatch,
                IdentityLookupStatus.Tombstoned => TargetResolutionFailure.Tombstoned,
                IdentityLookupStatus.ScopeMismatch => TargetResolutionFailure.ScopeMismatch,
                _ => throw new ArgumentOutOfRangeException(nameof(status))
            };
    }
}
