using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.GameBridge.Loading
{
    public sealed class CanonicalSnapshotRestorePort
    {
        private readonly object _gate = new object();
        private readonly INativeWorldLoadPort _nativeLoads;
        private readonly ICanonicalSnapshotPreloadRestorePort _restore;
        private NativeWorldLoadRequest _pendingRequest;
        private CanonicalSnapshot _pendingSnapshot;
        private SnapshotGeneration? _pendingSnapshotGeneration;

        public CanonicalSnapshotRestorePort(
            INativeWorldLoadPort nativeLoads,
            ICanonicalDeterministicStatePort deterministicState)
            : this(
                nativeLoads,
                MissingCanonicalSnapshotPreloadRestorePort.Create(
                    deterministicState))
        {
        }

        public CanonicalSnapshotRestorePort(
            INativeWorldLoadPort nativeLoads,
            ICanonicalSnapshotPreloadRestorePort restore)
        {
            _nativeLoads = nativeLoads
                ?? throw new ArgumentNullException(nameof(nativeLoads));
            _restore = restore ?? throw new ArgumentNullException(nameof(restore));
        }

        public NativeWorldLoadResult LoadNative(
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration,
            WorldLoadCapability capability,
            NativeWorldLoadPurpose purpose = NativeWorldLoadPurpose.Genesis)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            if (capability == null)
                throw new ArgumentNullException(nameof(capability));
            if (!capability.SnapshotGeneration.HasValue
                || !capability.SnapshotGeneration.Value.Equals(snapshotGeneration))
            {
                throw new ArgumentException(
                    "Native snapshot capability does not match the transfer generation.",
                    nameof(capability));
            }
            var identity = new SnapshotArtifactIdentity(
                snapshot.Manifest.SnapshotId,
                snapshot.Manifest.PrefixAnchor.CanonicalGeneration,
                snapshot.Manifest.NativeSaveDigest);
            var request = new NativeWorldLoadRequest(
                capability,
                NativeWorldLoadKind.SnapshotArtifact,
                identity,
                purpose);
            BeginPending(snapshot, snapshotGeneration, request);
            try
            {
                NativeWorldLoadResult result = _nativeLoads.Load(
                    request,
                    new CanonicalArtifactReadPort(
                        identity, snapshot.NativeSaveArtifact));
                if (result == null || !result.Succeeded)
                    AbortBeforeNativeLoad(request);
                return result;
            }
            catch
            {
                AbortBeforeNativeLoad(request);
                throw;
            }
        }

        public void RestoreDeterministicState(
            CanonicalSnapshot snapshot,
            NativeWorldLoadCompletion completion)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            lock (_gate)
            {
                RequireExactCompletion(snapshot, completion);
                SessionLoadingProgress.SetStage(SessionLoadingStage.RestoringState);
                try
                {
                    _restore.RestoreAfterNativeLoad(snapshot.DeterministicState);
                }
                finally
                {
                    _restore.ReleaseAfterNativeLoad(snapshot.DeterministicState);
                    ClearPending();
                }
                SessionLoadingProgress.SetStage(SessionLoadingStage.Synchronizing);
            }
        }

        /// <summary>
        /// Releases this loader's exact interrupted snapshot authority before
        /// its retired generation is replaced by a recovery world.
        /// </summary>
        internal void AbandonPendingForRecovery()
        {
            lock (_gate)
            {
                if (_pendingSnapshot == null) return;
                CanonicalDeterministicSnapshotState state = _pendingSnapshot.DeterministicState;
                try { _restore.ReleaseAfterNativeLoad(state); }
                finally { ClearPending(); }
            }
        }

        private void RequireExactCompletion(
            CanonicalSnapshot snapshot,
            NativeWorldLoadCompletion completion)
        {
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));
            NativeWorldLoadRequest request = completion.Request;
            SnapshotArtifactIdentity artifact = request.Artifact;
            CanonicalSnapshotManifest manifest = snapshot.Manifest;
            if (!ReferenceEquals(_pendingSnapshot, snapshot)
                || !ReferenceEquals(_pendingRequest, request)
                || request.Kind != NativeWorldLoadKind.SnapshotArtifact
                || artifact == null
                || artifact.ArtifactId != manifest.SnapshotId
                || !artifact.CanonicalGeneration.Equals(
                    manifest.PrefixAnchor.CanonicalGeneration)
                || !_pendingSnapshotGeneration.HasValue
                || !request.Capability.SnapshotGeneration.HasValue
                || !request.Capability.SnapshotGeneration.Value.Equals(
                    _pendingSnapshotGeneration.Value)
                || !artifact.Digest.Equals(manifest.NativeSaveDigest))
            {
                throw new InvalidOperationException(
                    "Deterministic restore requires the exact completed native snapshot load.");
            }
        }

        private void BeginPending(
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration,
            NativeWorldLoadRequest request)
        {
            lock (_gate)
            {
                if (_pendingRequest != null)
                {
                    throw new InvalidOperationException(
                        "A canonical native snapshot load is already awaiting world spawn.");
                }
                _restore.PrepareBeforeNativeLoad(snapshot.DeterministicState);
                _pendingSnapshot = snapshot;
                _pendingSnapshotGeneration = snapshotGeneration;
                _pendingRequest = request;
            }
        }

        private void AbortBeforeNativeLoad(NativeWorldLoadRequest request)
        {
            CanonicalDeterministicSnapshotState state;
            lock (_gate)
            {
                if (!ReferenceEquals(_pendingRequest, request)) return;
                state = _pendingSnapshot.DeterministicState;
                ClearPending();
            }
            _restore.AbortBeforeNativeLoad(state);
        }

        private void ClearPending()
        {
            _pendingRequest = null;
            _pendingSnapshot = null;
            _pendingSnapshotGeneration = null;
        }

        private sealed class CanonicalArtifactReadPort
            : ISnapshotArtifactReadPort
        {
            private readonly SnapshotArtifactIdentity _identity;
            private readonly ImmutablePayload _payload;

            internal CanonicalArtifactReadPort(
                SnapshotArtifactIdentity identity,
                ImmutablePayload payload)
            {
                _identity = identity
                    ?? throw new ArgumentNullException(nameof(identity));
                _payload = payload
                    ?? throw new ArgumentNullException(nameof(payload));
            }

            public byte[] ReadAllBytes(SnapshotArtifactIdentity artifact)
            {
                if (artifact == null
                    || artifact.ArtifactId != _identity.ArtifactId
                    || !artifact.CanonicalGeneration.Equals(
                        _identity.CanonicalGeneration)
                    || !artifact.Digest.Equals(_identity.Digest))
                {
                    throw new InvalidOperationException(
                        "Native load requested a different canonical artifact.");
                }
                return _payload.ToArray();
            }
        }

    }

    public sealed class CanonicalSnapshotValidationResult
    {
        public bool IsValid { get; }
        public string FailureDetail { get; }

        private CanonicalSnapshotValidationResult(
            bool isValid,
            string failureDetail)
        {
            IsValid = isValid;
            FailureDetail = failureDetail;
        }

        public static CanonicalSnapshotValidationResult Valid { get; }
            = new(true, string.Empty);

        public static CanonicalSnapshotValidationResult Failure(string detail)
            => new(
                false,
                string.IsNullOrWhiteSpace(detail)
                    ? "Canonical snapshot validation failed."
                    : detail);
    }

    public sealed class CanonicalSnapshotReadOnlyValidator
    {
        public CanonicalSnapshotValidationResult Validate(
            CanonicalSnapshotManifest manifest,
            ImmutableDigest observedNativeSaveDigest,
            CanonicalSnapshotStateObservation observedState)
        {
            if (manifest == null)
                throw new ArgumentNullException(nameof(manifest));
            if (observedNativeSaveDigest == null)
                throw new ArgumentNullException(nameof(observedNativeSaveDigest));
            if (observedState == null)
                throw new ArgumentNullException(nameof(observedState));
            if (!observedNativeSaveDigest.Equals(manifest.NativeSaveDigest))
                return CanonicalSnapshotValidationResult.Failure(
                    "Native save digest does not match the canonical snapshot.");
            return observedState.Matches(manifest)
                ? CanonicalSnapshotValidationResult.Valid
                : CanonicalSnapshotValidationResult.Failure(
                    "Deterministic state digests do not match the canonical"
                    + " snapshot. " + observedState.DescribeMismatch(manifest));
        }
    }
}
