using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public enum SealedArtifactLifecycleState
    {
        Empty = 0,
        Published = 1,
        Terminated = 2
    }

    public interface IArtifactCurrentness
    {
        bool IsCurrent { get; }
    }

    public sealed class SealedCanonicalArtifact
    {
        private readonly SealedArtifactLifecycle _owner;

        internal CoordinatorProgressRevision CurrentnessRevision { get; }
        public SnapshotGeneration SnapshotGeneration { get; }
        public CanonicalSnapshot Snapshot { get; }
        public CanonicalSnapshotManifest Manifest => Snapshot.Manifest;
        public CommandPrefixAnchor PrefixAnchor => Manifest.PrefixAnchor;
        public ImmutablePayload NativeSaveArtifact => Snapshot.NativeSaveArtifact;
        public CanonicalDeterministicSnapshotState DeterministicState
            => Snapshot.DeterministicState;

        internal SealedCanonicalArtifact(
            SealedArtifactLifecycle owner,
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration,
            CoordinatorProgressRevision currentnessRevision)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            SnapshotGeneration = snapshotGeneration;
            CurrentnessRevision = currentnessRevision;
        }

        internal bool IsCurrent()
            => _owner.IsCurrent(this);
    }

    public sealed class ArtifactCurrentness : IArtifactCurrentness
    {
        private readonly SealedCanonicalArtifact _artifact;

        internal ArtifactCurrentness(SealedCanonicalArtifact artifact)
        {
            _artifact = artifact ?? throw new ArgumentNullException(nameof(artifact));
        }

        public bool IsCurrent => _artifact.IsCurrent();
    }

    public sealed class SealedArtifactLifecycle
    {
        private readonly object _gate = new object();
        private CanonicalSnapshot _published;
        private SnapshotGeneration _publishedSnapshotGeneration;
        private SnapshotGeneration _lastSnapshotGeneration;
        private CoordinatorProgressRevision _revision =
            new CoordinatorProgressRevision(0);
        private SealedArtifactLifecycleState _state;
        private object _publicationAuthority;
        private object _transferAuthority;

        public SealedArtifactLifecycleState State
        {
            get
            {
                lock (_gate)
                    return _state;
            }
        }

        public SealedArtifactCaptureHandoff CreateCaptureHandoff(
            ICanonicalSnapshotCaptureSource capture)
        {
            if (capture == null) throw new ArgumentNullException(nameof(capture));
            lock (_gate)
            {
                if (_publicationAuthority != null
                    || _state != SealedArtifactLifecycleState.Empty)
                {
                    throw new InvalidOperationException(
                        "Canonical artifact capture handoff is already created.");
                }
                _publicationAuthority = new object();
                return new SealedArtifactCaptureHandoff(
                    capture,
                    this,
                    _publicationAuthority);
            }
        }

        public SealedArtifactTransferHandoff CreateTransferHandoff()
        {
            lock (_gate)
            {
                if (_state == SealedArtifactLifecycleState.Terminated
                    || _transferAuthority != null)
                    throw new InvalidOperationException(
                        "Canonical artifact transfer handoff is already created.");
                _transferAuthority = new object();
                return new SealedArtifactTransferHandoff(this, _transferAuthority);
            }
        }

        /// <summary>
        /// The snapshot generation a refreshed capture must carry.
        /// </summary>
        public SnapshotGeneration NextSnapshotGeneration
        {
            get
            {
                lock (_gate)
                    return new SnapshotGeneration(
                        checked(_lastSnapshotGeneration.Value + 1));
            }
        }

        /// <summary>
        /// Drops the published artifact so a fresher capture can take its place.
        /// </summary>
        /// <remarks>
        /// Publication is otherwise once-per-generation, which suits a snapshot
        /// taken at genesis and never revisited. A joiner has to be admitted
        /// onto the state the host is in when it knocks, so the artifact is
        /// re-cut on demand; the generation still only ever moves forward, so
        /// anything holding the old artifact stops being current.
        /// </remarks>
        public bool TryBeginRefresh()
        {
            lock (_gate)
            {
                if (_state != SealedArtifactLifecycleState.Published
                    || _published == null)
                    return false;
                _published = null;
                _publishedSnapshotGeneration = default;
                AdvanceRevision();
                _state = SealedArtifactLifecycleState.Empty;
                return true;
            }
        }

        /// <summary>
        /// Publishes a capture the host took itself, after
        /// <see cref="TryBeginRefresh"/> cleared the previous one.
        /// </summary>
        /// <remarks>
        /// Deliberately not gated on the capture handoff. That handoff exists
        /// so exactly one caller can perform the genesis capture; a refresh is
        /// the host re-cutting its own already-published world for a joiner,
        /// and routing it through the same one-shot authority would only mean
        /// handing that authority around.
        /// </remarks>
        public SealedCanonicalArtifact PublishRefreshed(
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            lock (_gate)
            {
                if (_state != SealedArtifactLifecycleState.Empty
                    || snapshotGeneration.Value <= _lastSnapshotGeneration.Value)
                    throw new InvalidOperationException(
                        "A refreshed canonical artifact needs a cleared"
                        + " lifecycle and a later snapshot generation.");
                _published = snapshot;
                _publishedSnapshotGeneration = snapshotGeneration;
                _lastSnapshotGeneration = snapshotGeneration;
                AdvanceRevision();
                _state = SealedArtifactLifecycleState.Published;
                return new SealedCanonicalArtifact(
                    this, snapshot, snapshotGeneration, _revision);
            }
        }

        internal SealedCanonicalArtifact PublishFromHandoff(
            object authority,
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            lock (_gate)
            {
                if (!ReferenceEquals(_publicationAuthority, authority)
                    || _state != SealedArtifactLifecycleState.Empty
                    || snapshotGeneration.Value
                        <= _lastSnapshotGeneration.Value)
                {
                    throw new InvalidOperationException(
                        "Canonical artifact publication lacks the exact capture handoff.");
                }
                _published = snapshot;
                _publishedSnapshotGeneration = snapshotGeneration;
                _lastSnapshotGeneration = snapshotGeneration;
                AdvanceRevision();
                _state = SealedArtifactLifecycleState.Published;
                return new SealedCanonicalArtifact(
                    this, snapshot, snapshotGeneration, _revision);
            }
        }

        internal SealedCanonicalArtifact PublishFromTransferHandoff(
            object authority,
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            lock (_gate)
            {
                if (!ReferenceEquals(_transferAuthority, authority)
                    || _state != SealedArtifactLifecycleState.Empty
                    || snapshotGeneration.Value <= _lastSnapshotGeneration.Value)
                    throw new InvalidOperationException(
                        "Canonical artifact transfer lacks the exact handoff.");
                _published = snapshot;
                _publishedSnapshotGeneration = snapshotGeneration;
                _lastSnapshotGeneration = snapshotGeneration;
                AdvanceRevision();
                _state = SealedArtifactLifecycleState.Published;
                return new SealedCanonicalArtifact(
                    this, snapshot, snapshotGeneration, _revision);
            }
        }

        public bool TryReadPublished(out SealedCanonicalArtifact artifact)
        {
            lock (_gate)
            {
                if (_state != SealedArtifactLifecycleState.Published
                    || _published == null)
                {
                    artifact = null;
                    return false;
                }
                artifact = new SealedCanonicalArtifact(
                    this, _published, _publishedSnapshotGeneration, _revision);
                return true;
            }
        }

        public bool IsCurrent(SealedCanonicalArtifact artifact)
        {
            if (artifact == null)
                return false;
            lock (_gate)
            {
                return _state == SealedArtifactLifecycleState.Published
                    && ReferenceEquals(_published, artifact.Snapshot)
                    && _publishedSnapshotGeneration
                        == artifact.SnapshotGeneration
                    && _revision == artifact.CurrentnessRevision;
            }
        }

        public bool TryInvalidate(CanonicalEpochGeneration canonicalGeneration)
        {
            lock (_gate)
            {
                if (_state != SealedArtifactLifecycleState.Published
                    || _published == null
                    || _published.Manifest.PrefixAnchor.CanonicalGeneration
                        != canonicalGeneration)
                    return false;
                _published = null;
                _publishedSnapshotGeneration = default;
                AdvanceRevision();
                _state = SealedArtifactLifecycleState.Empty;
                return true;
            }
        }

        /// <summary>
        /// Forgets the snapshot generations of a session that has ended.
        /// </summary>
        /// <remarks>
        /// Snapshot generations only count up inside one host's session; the
        /// allocator starts over in the next one. This lifecycle outlives the
        /// session -- it is a process-lifetime slot -- so carrying the previous
        /// session's high-water mark into the next one made
        /// <see cref="PublishFromTransferHandoff"/> refuse a perfectly good
        /// snapshot with "Canonical artifact transfer lacks the exact handoff":
        /// a client that had joined once could not accept a second world until
        /// the game was restarted. Same shape as the bucket-cursor desync --
        /// a per-process counter used as if it were a cross-machine invariant.
        ///
        /// Called only from the session reset, where the previous lineage is
        /// over by definition.
        /// </remarks>
        public void ResetTransferLineage()
        {
            lock (_gate)
            {
                if (_state == SealedArtifactLifecycleState.Published) return;
                _lastSnapshotGeneration = default;
            }
        }

        public void Terminate()
        {
            lock (_gate)
            {
                if (_state == SealedArtifactLifecycleState.Terminated)
                    return;
                _published = null;
                _publishedSnapshotGeneration = default;
                AdvanceRevision();
                _state = SealedArtifactLifecycleState.Terminated;
            }
        }

        private void AdvanceRevision()
        {
            _revision = new CoordinatorProgressRevision(
                checked(_revision.Value + 1));
        }
    }

    public sealed class SealedArtifactCaptureHandoff
    {
        private readonly ICanonicalSnapshotCaptureSource _capture;
        private readonly SealedArtifactLifecycle _lifecycle;
        private readonly object _publicationAuthority;

        internal SealedArtifactCaptureHandoff(
            ICanonicalSnapshotCaptureSource capture,
            SealedArtifactLifecycle lifecycle,
            object publicationAuthority)
        {
            _capture = capture ?? throw new ArgumentNullException(nameof(capture));
            _lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
            _publicationAuthority = publicationAuthority
                ?? throw new ArgumentNullException(nameof(publicationAuthority));
        }

        public SealedCanonicalArtifact CaptureAndPublish(
            CanonicalSnapshotCaptureRequest request,
            SnapshotGeneration snapshotGeneration)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            CanonicalSnapshotCaptureSections sections = _capture.Capture(request)
                ?? throw new InvalidOperationException(
                    "Canonical snapshot capture returned no sections.");
            CanonicalSnapshot snapshot = CanonicalSnapshot.Create(request, sections);
            return _lifecycle.PublishFromHandoff(
                _publicationAuthority,
                snapshot,
                snapshotGeneration);
        }
    }

    public sealed class SealedArtifactTransferHandoff
    {
        private readonly SealedArtifactLifecycle _lifecycle;
        private readonly object _authority;

        internal SealedArtifactTransferHandoff(
            SealedArtifactLifecycle lifecycle,
            object authority)
        {
            _lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
            _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        }

        public SealedCanonicalArtifact PublishTransferred(
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration)
            => _lifecycle.PublishFromTransferHandoff(
                _authority,
                snapshot ?? throw new ArgumentNullException(nameof(snapshot)),
                snapshotGeneration);
    }
}
