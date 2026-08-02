using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Dlc;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.U59.Dlc
{
    public sealed class U59DlcTargetPort : IDlcTargetPort
    {
        private readonly LifecycleRegistry _lifecycles;
        private readonly U59NativeTargetHandlePort _nativeTargets;

        public U59DlcTargetPort(LifecycleRegistry lifecycles, U59NativeTargetHandlePort nativeTargets)
        {
            _lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            _nativeTargets = nativeTargets ?? throw new ArgumentNullException(nameof(nativeTargets));
        }

        public bool TryResolve(SyncTargetId target, out ResolvedEntityTarget resolved,
            out TargetResolutionFailure failure)
        {
            IdentityLookupResult lookup = _lifecycles.Lookup(target);
            failure = lookup.Status switch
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
                resolved = null;
                return false;
            }
            resolved = new ResolvedEntityTarget(target, lookup.Identity);
            failure = _nativeTargets.ValidateBoundTarget(resolved);
            if (failure == TargetResolutionFailure.None) return true;
            resolved = null;
            return false;
        }
    }
}
