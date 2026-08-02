using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Genesis;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public enum P13FreshHostGenesisClaimState
    {
        Pending = 1,
        Published = 2,
        Released = 3
    }

    public sealed class P13FreshHostGenesisClaimLease
    {
        private readonly P13FreshHostGenesisOriginFactsSource _owner;
        public FreshHostGenesisOrigin Origin { get; }
        public PreGenerationNativeTickFactsClaimLease NativeTickFactsClaim
            { get; }
        public P13FreshHostGenesisClaimState State { get; private set; }

        internal P13FreshHostGenesisClaimLease(
            P13FreshHostGenesisOriginFactsSource owner,
            FreshHostGenesisOrigin origin,
            PreGenerationNativeTickFactsClaimLease nativeTickFactsClaim)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            Origin = origin ?? throw new ArgumentNullException(nameof(origin));
            NativeTickFactsClaim = nativeTickFactsClaim
                ?? throw new ArgumentNullException(nameof(nativeTickFactsClaim));
            State = P13FreshHostGenesisClaimState.Pending;
        }

        public void CommitPublished() => _owner.CommitPublished(this);
        public void ReleaseUnpublished() => _owner.ReleaseUnpublished(this);
        public void ReleasePublished(CanonicalEpochGeneration generation)
            => _owner.ReleasePublished(this, generation);

        internal void Mark(P13FreshHostGenesisClaimState state) => State = state;
    }
}
