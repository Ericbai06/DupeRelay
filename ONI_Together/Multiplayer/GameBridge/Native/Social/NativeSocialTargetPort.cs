using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Social;

namespace ONI_Together.Multiplayer.GameBridge.Native.Social
{
    public sealed class NativeSocialTargetPort :
        ISocialEntityTargetPort,
        IImmigrationTargetPort
    {
        private readonly LifecycleRegistry _lifecycles;
        private readonly NativeTargetHandlePort _nativeTargets;

        public NativeSocialTargetPort(
            LifecycleRegistry lifecycles,
            NativeTargetHandlePort nativeTargets)
        {
            _lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            _nativeTargets = nativeTargets ?? throw new ArgumentNullException(nameof(nativeTargets));
        }

        public bool TryResolve(SyncTargetId target, out ResolvedEntityTarget resolved, out TargetResolutionFailure failure)
            => Resolve(target, out resolved, out failure);

        public bool TryResolvePrintingPod(ImmigrantOfferIdentity offer, out ResolvedEntityTarget target, out TargetResolutionFailure failure)
            => Resolve(offer?.PrintingPodTarget ?? throw new ArgumentNullException(nameof(offer)), out target, out failure);

        private bool Resolve(SyncTargetId target, out ResolvedEntityTarget resolved, out TargetResolutionFailure failure)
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
