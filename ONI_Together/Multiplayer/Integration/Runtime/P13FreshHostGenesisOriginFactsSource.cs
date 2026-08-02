using System;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Host.Simulation;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class P13FreshHostGenesisRuntimeSources
    {
        internal IHostStateHashPort StateHashes { get; }
        internal ISessionRandomStatePort RandomState { get; }
        internal IPreGenerationNativeTickFactsSource NativeTickFacts { get; }

        public P13FreshHostGenesisRuntimeSources(
            IHostStateHashPort stateHashes,
            ISessionRandomStatePort randomState,
            IPreGenerationNativeTickFactsSource nativeTickFacts)
        {
            StateHashes = stateHashes
                ?? throw new ArgumentNullException(nameof(stateHashes));
            RandomState = randomState
                ?? throw new ArgumentNullException(nameof(randomState));
            NativeTickFacts = nativeTickFacts
                ?? throw new ArgumentNullException(nameof(nativeTickFacts));
        }
    }

    public sealed class P13FreshHostGenesisProductionIdentity
    {
        internal ProductionBuildFacts Build { get; }
        internal FrozenProductionCommandCatalog Catalogs { get; }

        public P13FreshHostGenesisProductionIdentity(
            ProductionBuildFacts build,
            FrozenProductionCommandCatalog catalogs)
        {
            Build = build ?? throw new ArgumentNullException(nameof(build));
            Catalogs = catalogs ?? throw new ArgumentNullException(nameof(catalogs));
        }
    }

    internal sealed class P13FreshHostGenesisAllocation
    {
        internal CanonicalEpochGeneration CanonicalGeneration { get; }
        internal SnapshotGeneration SnapshotGeneration { get; }

        internal P13FreshHostGenesisAllocation(
            CanonicalEpochGeneration canonicalGeneration,
            SnapshotGeneration snapshotGeneration)
        {
            CanonicalGeneration = canonicalGeneration;
            SnapshotGeneration = snapshotGeneration;
        }
    }

    internal sealed class P13FreshHostGenesisCutState
    {
        internal long CutTick { get; }
        internal ImmutableDigest StateHash { get; }

        internal P13FreshHostGenesisCutState(
            long cutTick,
            ImmutableDigest stateHash)
        {
            CutTick = cutTick;
            StateHash = stateHash
                ?? throw new ArgumentNullException(nameof(stateHash));
        }
    }


    public sealed class P13FreshHostGenesisIdentityAllocator
    {
        private readonly object _gate = new object();
        private NativeWorldLoadCompletion _completion;
        private WorldLoadCapability _capability;
        private P13FreshHostGenesisAllocation _sealed;
        private long _nextCanonical;
        private long _nextSnapshot;

        internal P13FreshHostGenesisAllocation Allocate(
            NativeWorldLoadCompletion completion)
        {
            ValidateCompletion(completion);
            lock (_gate)
            {
                if (_sealed != null)
                    return RequireExact(completion);
                _completion = completion;
                _capability = completion.Capability;
                _sealed = new P13FreshHostGenesisAllocation(
                    AllocateCanonical(),
                    AllocateSnapshot());
                return _sealed;
            }
        }

        internal void ReleaseExact(
            NativeWorldLoadCompletion completion,
            CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (_sealed == null
                    || !ReferenceEquals(_completion, completion)
                    || _sealed.CanonicalGeneration != generation)
                {
                    throw new InvalidOperationException(
                        "Fresh-host genesis allocation rejects a stale release.");
                }
                _completion = null;
                _capability = null;
                _sealed = null;
            }
        }

        private P13FreshHostGenesisAllocation RequireExact(
            NativeWorldLoadCompletion completion)
        {
            if (!ReferenceEquals(_completion, completion)
                || !ReferenceEquals(_capability, completion.Capability))
            {
                throw new InvalidOperationException(
                    "Fresh-host genesis allocation rejects a different or stale native completion.");
            }
            return _sealed;
        }

        private CanonicalEpochGeneration AllocateCanonical()
            => new CanonicalEpochGeneration(checked(++_nextCanonical));

        private SnapshotGeneration AllocateSnapshot()
            => new SnapshotGeneration(checked(++_nextSnapshot));

        internal static void ValidateCompletion(
            NativeWorldLoadCompletion completion)
        {
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));
            if (completion.Request.Kind != NativeWorldLoadKind.GeneratedWorld
                || completion.Capability.Role
                    != WorldLoadLifecycleRole.HostBootstrap
                || completion.Capability.SnapshotGeneration.HasValue
                || !ReferenceEquals(
                    completion.Request.Capability,
                    completion.Capability))
            {
                throw new ArgumentException(
                    "Allocation requires the exact generated host-bootstrap completion.",
                    nameof(completion));
            }
        }
    }

    public sealed class P13FreshHostGenesisOriginFactsSource
        : IFreshHostGenesisOriginFactsSource,
          IFreshHostGenerationRandomStateSource,
          IP13FreshHostGenesisActivationSource
    {
        private const long GenesisSequence = 1;
        private const long InitialCutTick = 1;
        private const string RootDomain = "oni-together/p13/fresh-host-genesis-root/v1";
        private const string SnapshotDomain = "oni-together/p13/fresh-host-snapshot-id/v1";
        private readonly object _gate = new object();
        private readonly P13FreshHostGenesisRuntimeSources _runtime;
        private readonly P13FreshHostGenesisProductionIdentity _identity;
        private readonly P13FreshHostGenesisIdentityAllocator _allocator;
        private NativeWorldLoadCompletion _completion;
        private HostBootstrapWorldLoadCompletion _hostCompletion;
        private FreshHostGenesisOriginFacts _sealedFacts;
        private ImmutablePayload _randomState;
        private PreGenerationNativeTickFactsClaimLease _nativeTickFactsClaim;
        private P13FreshHostGenesisClaimLease _activeClaim;

        public P13FreshHostGenesisOriginFactsSource(
            P13FreshHostGenesisRuntimeSources runtime,
            P13FreshHostGenesisProductionIdentity identity,
            P13FreshHostGenesisIdentityAllocator allocator)
        {
            _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            _identity = identity ?? throw new ArgumentNullException(nameof(identity));
            _allocator = allocator ?? throw new ArgumentNullException(nameof(allocator));
        }

        public FreshHostGenesisOriginFacts Capture(
            BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim,
            HostBootstrapWorldLoadCompletion hostCompletion)
        {
            NativeWorldLoadCompletion completion = RequireCompletion(
                claim, hostCompletion);
            lock (_gate)
            {
                if (_sealedFacts != null)
                    return RequireExact(completion, hostCompletion);
                if (_runtime.RandomState.IsBound)
                    throw new InvalidOperationException(
                        "Fresh-host origin requires an unbound session random root.");
                P13FreshHostGenesisAllocation allocation =
                    _allocator.Allocate(completion);
                var randomState = new ImmutablePayload(
                    claim.Fact.RandomState.ToArray());
                bool randomRestored = false;
                try
                {
                    _runtime.RandomState.RestoreCanonicalSnapshotState(randomState);
                    randomRestored = true;
                    FreshHostGenesisOriginFacts facts =
                        CaptureOnce(completion, allocation);
                    _nativeTickFactsClaim =
                        _runtime.NativeTickFacts.Claim(
                            completion,
                            allocation.CanonicalGeneration,
                            facts.CutTick);
                    _sealedFacts = facts;
                    _completion = completion;
                    _hostCompletion = hostCompletion;
                    _randomState = randomState;
                    return _sealedFacts;
                }
                catch
                {
                    ReleaseFailedCapture(completion, allocation);
                    if (randomRestored)
                        _runtime.RandomState.ResetSessionBinding();
                    throw;
                }
            }
        }

        public FreshHostGenesisOrigin Create(
            BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim,
            HostBootstrapWorldLoadCompletion hostCompletion)
            => FreshHostGenesisOrigin.Create(
                claim,
                hostCompletion,
                Capture(claim, hostCompletion));

        public FreshHostGenesisOrigin CreateWithNativeFacts(
            BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim,
            HostBootstrapWorldLoadCompletion hostCompletion,
            out P13FreshHostGenesisClaimLease genesisClaim)
        {
            FreshHostGenesisOrigin origin = Create(claim, hostCompletion);
            lock (_gate)
            {
                PreGenerationNativeTickFactsClaimLease nativeTickFactsClaim =
                    _nativeTickFactsClaim
                    ?? throw new InvalidOperationException(
                        "Fresh-host origin has no exact native timing claim.");
                PreGenerationNativeTickFacts nativeTickFacts =
                    nativeTickFactsClaim.Facts;
                if (!ReferenceEquals(
                        nativeTickFacts.WorldCompletion,
                        origin.NativeCompletion)
                    || nativeTickFacts.CanonicalGeneration
                        != origin.CanonicalGeneration
                    || nativeTickFacts.CutTick != origin.CutTick)
                {
                    throw new InvalidOperationException(
                        "Fresh-host origin and native timing facts diverged.");
                }
                _activeClaim ??= new P13FreshHostGenesisClaimLease(
                    this, origin, nativeTickFactsClaim);
                if (!ReferenceEquals(_activeClaim.Origin, origin)
                    || _activeClaim.State != P13FreshHostGenesisClaimState.Pending)
                {
                    throw new InvalidOperationException(
                        "Fresh-host origin claim is stale or already consumed.");
                }
                genesisClaim = _activeClaim;
                return origin;
            }
        }

        private void ReleaseFailedCapture(
            NativeWorldLoadCompletion completion,
            P13FreshHostGenesisAllocation allocation)
        {
            if (_nativeTickFactsClaim?.State
                == PreGenerationNativeTickFactsClaimState.Pending)
            {
                _nativeTickFactsClaim.ReleaseUnpublished();
            }
            _nativeTickFactsClaim = null;
            _allocator.ReleaseExact(
                completion,
                allocation.CanonicalGeneration);
        }

        internal void CommitPublished(P13FreshHostGenesisClaimLease claim)
        {
            lock (_gate)
            {
                RequireActiveClaim(claim, P13FreshHostGenesisClaimState.Pending);
                claim.NativeTickFactsClaim.CommitPublished();
                claim.Mark(P13FreshHostGenesisClaimState.Published);
            }
        }

        internal void ReleaseUnpublished(P13FreshHostGenesisClaimLease claim)
        {
            lock (_gate)
            {
                RequireActiveClaim(claim, P13FreshHostGenesisClaimState.Pending);
                claim.NativeTickFactsClaim.ReleaseUnpublished();
                ReleaseExactClaim(claim);
            }
        }

        internal void ReleasePublished(
            P13FreshHostGenesisClaimLease claim,
            CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                RequireActiveClaim(claim, P13FreshHostGenesisClaimState.Published);
                if (generation != claim.Origin.CanonicalGeneration)
                    throw new InvalidOperationException(
                        "Fresh-host origin rejects a different generation release.");
                claim.NativeTickFactsClaim.ReleasePublished(generation);
                ReleaseExactClaim(claim);
            }
        }

        private void RequireActiveClaim(
            P13FreshHostGenesisClaimLease claim,
            P13FreshHostGenesisClaimState expected)
        {
            if (!ReferenceEquals(_activeClaim, claim) || claim.State != expected)
                throw new InvalidOperationException(
                    "Fresh-host origin claim is stale or in the wrong state.");
        }

        private void ReleaseExactClaim(P13FreshHostGenesisClaimLease claim)
        {
            _allocator.ReleaseExact(
                claim.Origin.NativeCompletion,
                claim.Origin.CanonicalGeneration);
            claim.Mark(P13FreshHostGenesisClaimState.Released);
            _completion = null;
            _hostCompletion = null;
            _sealedFacts = null;
            _randomState = null;
            _nativeTickFactsClaim = null;
            _activeClaim = null;
        }

        public ImmutablePayload Capture(FreshHostGenesisOrigin origin)
        {
            if (origin == null) throw new ArgumentNullException(nameof(origin));
            lock (_gate)
            {
                if (!ReferenceEquals(origin.NativeCompletion, _completion)
                    || _randomState == null)
                {
                    throw new InvalidOperationException(
                        "Fresh generation random state rejects a stale origin.");
                }
                return new ImmutablePayload(_randomState.ToArray());
            }
        }

        private FreshHostGenesisOriginFacts CaptureOnce(
            NativeWorldLoadCompletion completion,
            P13FreshHostGenesisAllocation allocation)
        {
            long cutTick = InitialCutTick;
            ImmutableDigest stateHash = _runtime.StateHashes.ComputeStateHash(
                new HostTickExecution(
                    allocation.CanonicalGeneration,
                    cutTick,
                    GenesisSequence,
                    Array.Empty<ONIScheduledCommand>()));
            if (stateHash == null)
                throw new InvalidOperationException(
                    "The host state hash port returned no pre-CUT hash.");
            return CreateFacts(
                completion,
                allocation,
                new P13FreshHostGenesisCutState(cutTick, stateHash));
        }

        private FreshHostGenesisOriginFacts CreateFacts(
            NativeWorldLoadCompletion completion,
            P13FreshHostGenesisAllocation allocation,
            P13FreshHostGenesisCutState cut)
        {
            ImmutableDigest root = ComputeRoot(completion, allocation, cut);
            var lineage = new FreshHostGenesisLineageFacts(
                allocation.CanonicalGeneration,
                allocation.SnapshotGeneration,
                cut.CutTick);
            var j0 = new JournalPrefixCommitment(
                allocation.CanonicalGeneration, 0, 0, root);
            var state = new FreshHostGenesisStateFacts(
                j0, root, cut.StateHash);
            var catalogs = new FreshHostGenesisCatalogFacts(
                _identity.Catalogs.Proposals.Fingerprint,
                _identity.Catalogs.Executions.Fingerprint);
            var artifact = new FreshHostGenesisArtifactFacts(
                ComputeSnapshotId(completion, allocation.SnapshotGeneration),
                _identity.Build.GameBuildId,
                catalogs);
            return new FreshHostGenesisOriginFacts(lineage, state, artifact);
        }

        private ImmutableDigest ComputeRoot(
            NativeWorldLoadCompletion completion,
            P13FreshHostGenesisAllocation allocation,
            P13FreshHostGenesisCutState cut)
        {
            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, Encoding.UTF8, true))
            {
                writer.Write(RootDomain);
                WriteCapability(writer, completion);
                writer.Write(allocation.CanonicalGeneration.Value);
                writer.Write(allocation.SnapshotGeneration.Value);
                writer.Write(cut.CutTick);
                writer.Write(cut.StateHash.ToArray());
                writer.Write(_identity.Build.GameBuildId);
                writer.Write(_identity.Catalogs.Proposals.Fingerprint.Digest.ToArray());
                writer.Write(_identity.Catalogs.Executions.Fingerprint.Digest.ToArray());
            }
            return StableDigest.Sha256(bytes.ToArray());
        }

        private static string ComputeSnapshotId(
            NativeWorldLoadCompletion completion,
            SnapshotGeneration generation)
        {
            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, Encoding.UTF8, true))
            {
                writer.Write(SnapshotDomain);
                WriteCapability(writer, completion);
                writer.Write(generation.Value);
            }
            return "fresh-host-" + StableDigest.Sha256(bytes.ToArray()).ToHex();
        }

        private static void WriteCapability(
            BinaryWriter writer,
            NativeWorldLoadCompletion completion)
        {
            writer.Write(completion.Capability.Identity);
            writer.Write(completion.OperationGeneration.Value);
            writer.Write((int)completion.Capability.Role);
            writer.Write((int)completion.Request.Kind);
        }

        private FreshHostGenesisOriginFacts RequireExact(
            NativeWorldLoadCompletion completion,
            HostBootstrapWorldLoadCompletion hostCompletion)
        {
            if (!ReferenceEquals(_completion, completion)
                || !ReferenceEquals(_hostCompletion, hostCompletion))
                throw new InvalidOperationException(
                    "Fresh-host genesis facts reject a different or stale completion pair.");
            return _sealedFacts;
        }

        private static NativeWorldLoadCompletion RequireCompletion(
            BootstrapWorldLifecycleEventSink.FreshHostWorldRandomClaim claim,
            HostBootstrapWorldLoadCompletion hostCompletion)
        {
            if (claim == null) throw new ArgumentNullException(nameof(claim));
            if (hostCompletion == null)
                throw new ArgumentNullException(nameof(hostCompletion));
            NativeWorldLoadCompletion completion = claim.Completion;
            P13FreshHostGenesisIdentityAllocator.ValidateCompletion(completion);
            if (!ReferenceEquals(
                hostCompletion.Capability,
                completion.Capability))
            {
                throw new ArgumentException(
                    "Fresh-host facts require the exact host completion capability.",
                    nameof(hostCompletion));
            }
            return completion;
        }
    }
}
