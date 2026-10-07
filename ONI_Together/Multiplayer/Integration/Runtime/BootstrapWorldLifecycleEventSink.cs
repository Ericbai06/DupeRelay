using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class FreshHostWorldRandomFact
    {
        internal NativeWorldLoadCompletion Completion { get; }
        public WorldLoadOperationGeneration OperationGeneration { get; }
        public ImmutablePayload RandomState { get; }

        internal FreshHostWorldRandomFact(
            NativeWorldLoadCompletion completion,
            ImmutablePayload randomState)
        {
            Completion = completion ?? throw new ArgumentNullException(nameof(completion));
            OperationGeneration = completion.OperationGeneration;
            RandomState = randomState == null
                ? throw new ArgumentNullException(nameof(randomState))
                : new ImmutablePayload(randomState.ToArray());
        }
    }

    public interface IFreshHostWorldRandomFactSource
    {
        bool TryClaimExact(
            NativeWorldLoadCompletion completion,
            out BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim);
    }

    public interface IFreshHostRandomBindingPort
    {
        bool TryBindFreshHostRandom(FreshHostWorldRandomFact fact);
    }

    public sealed class BootstrapWorldLifecycleEventSink :
        INativeWorldLoadCompletionSink,
        IFreshHostWorldRandomFactSource
    {
        private readonly object _gate = new object();
        private IFreshHostCanonicalRandomSource _freshHostRandom;
        private long _lastOperationGeneration;
        private FreshHostWorldRandomFact _freshHostFact;
        private FreshHostWorldRandomClaim _activeClaim;

        public sealed class FreshHostWorldRandomClaim : IDisposable
        {
            private BootstrapWorldLifecycleEventSink _owner;
            internal FreshHostWorldRandomFact Fact { get; }
            internal NativeWorldLoadCompletion Completion => Fact.Completion;

            internal FreshHostWorldRandomClaim(
                BootstrapWorldLifecycleEventSink owner,
                FreshHostWorldRandomFact fact)
            {
                _owner = owner;
                Fact = fact;
            }

            public void Commit()
            {
                BootstrapWorldLifecycleEventSink owner = RequireOwner();
                owner.Commit(this);
                _owner = null;
            }

            public void Dispose()
            {
                BootstrapWorldLifecycleEventSink owner = _owner;
                if (owner == null) return;
                owner.Release(this);
                _owner = null;
            }

            private BootstrapWorldLifecycleEventSink RequireOwner()
                => _owner ?? throw new InvalidOperationException(
                    "Fresh-host random claim is no longer active.");
        }

        public void Bind(IFreshHostCanonicalRandomSource freshHostRandom)
        {
            if (freshHostRandom == null)
                throw new ArgumentNullException(nameof(freshHostRandom));
            lock (_gate)
            {
                if (_freshHostRandom != null || _lastOperationGeneration != 0)
                {
                    throw new InvalidOperationException(
                        "Fresh-host world random source must bind before lifecycle events.");
                }
                _freshHostRandom = freshHostRandom;
            }
        }

        public void OnWorldSpawned(NativeWorldLoadCompletion completion)
        {
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));
            IFreshHostCanonicalRandomSource source = Advance(completion);
            if (source == null)
                return;
            ImmutablePayload randomState = source.CaptureAfterLoadedWorld(
                completion);
            var fact = new FreshHostWorldRandomFact(
                completion,
                randomState);
            lock (_gate)
            {
                if (_lastOperationGeneration
                    != completion.OperationGeneration.Value)
                {
                    throw new InvalidOperationException(
                        "Fresh-host world random fact belongs to a stale operation.");
                }
                if (_freshHostFact != null || _activeClaim != null)
                {
                    throw new InvalidOperationException(
                        "Fresh-host world random fact is already recorded for this operation.");
                }
                _freshHostFact = fact;
            }
        }

        public bool TryClaimExact(
            NativeWorldLoadCompletion completion,
            out FreshHostWorldRandomClaim claim)
        {
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));
            lock (_gate)
            {
                if (_freshHostFact == null
                    || _activeClaim != null
                    || !ReferenceEquals(_freshHostFact.Completion, completion))
                {
                    claim = null;
                    return false;
                }
                claim = new FreshHostWorldRandomClaim(this, _freshHostFact);
                _activeClaim = claim;
                return true;
            }
        }

        internal void ReplaceUnclaimedRandomForRecovery(
            NativeWorldLoadCompletion completion,
            ImmutablePayload restoredRandom)
        {
            if (completion == null) throw new ArgumentNullException(nameof(completion));
            if (restoredRandom == null) throw new ArgumentNullException(nameof(restoredRandom));
            lock (_gate)
            {
                if (_activeClaim != null || _freshHostFact == null
                    || !ReferenceEquals(_freshHostFact.Completion, completion))
                    throw new InvalidOperationException(
                        "Recovery random state requires the exact unclaimed host world completion.");
                _freshHostFact = new FreshHostWorldRandomFact(completion, restoredRandom);
            }
        }

        private void Commit(FreshHostWorldRandomClaim claim)
        {
            lock (_gate)
            {
                RequireActiveClaim(claim);
                _activeClaim = null;
                _freshHostFact = null;
            }
        }

        private void Release(FreshHostWorldRandomClaim claim)
        {
            lock (_gate)
            {
                RequireActiveClaim(claim);
                _activeClaim = null;
            }
        }

        private void RequireActiveClaim(FreshHostWorldRandomClaim claim)
        {
            if (!ReferenceEquals(_activeClaim, claim)
                || !ReferenceEquals(_freshHostFact, claim.Fact))
            {
                throw new InvalidOperationException(
                    "Only the exact active fresh-host random claim may complete.");
            }
        }

        private IFreshHostCanonicalRandomSource Advance(
            NativeWorldLoadCompletion completion)
        {
            lock (_gate)
            {
                long operation = completion.OperationGeneration.Value;
                if (operation < _lastOperationGeneration)
                {
                    throw new InvalidOperationException(
                        "Stale native world lifecycle event was rejected.");
                }
                if (operation > _lastOperationGeneration)
                {
                    if (_activeClaim != null)
                        throw new InvalidOperationException(
                            "A fresh-host random claim is active for the prior operation.");
                    _lastOperationGeneration = operation;
                    _freshHostFact = null;
                }
                if (!HostGenesisOriginRoles.IsHostGenesisOrigin(
                        completion.Capability.Role))
                {
                    return null;
                }
                // Purpose, not role: a mid-session join point reloads under the
                // same HostCanonicalReload role, and capturing a fresh-host
                // random state for it would record a fact for a genesis that
                // has already happened and that nobody will ever claim. The
                // operation-generation bookkeeping above still runs, so the
                // next genuine genesis is not refused as stale.
                if (completion.Request.Purpose
                    == NativeWorldLoadPurpose.JoinPoint)
                {
                    Diagnostics.ProductionLog.Log(
                        "[join-point] mid-session reload at operation "
                        + operation + " captures no fresh-host random state;"
                        + " this session's genesis is already sealed.");
                    return null;
                }
                HostGenesisOriginRoles.RequireConsistentNativeShape(
                    completion.Capability.Role,
                    completion.Request.Kind,
                    completion.Capability.SnapshotGeneration.HasValue);
                return _freshHostRandom ?? throw new InvalidOperationException(
                    "Fresh-host random source is not bound to the native lifecycle.");
            }
        }
    }
}
