using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Client
{
    public sealed partial class ClientSessionRuntime
    {
        private SnapshotGeneration _lastReloadedSnapshotGeneration;
        private ClientSharedReloadBoundary _sharedReloadBoundary;
        private CanonicalSnapshot _sharedReloadSnapshot;
        private SnapshotGeneration _sharedReloadSnapshotGeneration;
        private CanonicalSnapshotRestorePort _sharedReloadRestore;
        private CanonicalDeterministicStatePort _sharedReloadState;
        private Action<string> _sharedReloadCompletion;
        private string _sharedReloadFailure;
        private bool _sharedReloadValidated;
        private CanonicalSnapshot _sharedReloadRetrySnapshot;
        private SnapshotGeneration _sharedReloadRetrySnapshotGeneration;
        private string _lastReleasedSharedOperation;
        private long _lastReleasedSharedRound;
        private ClientSharedReloadBoundary _lastReleasedSharedBoundary;
        private CanonicalSnapshot _lastReleasedSharedSnapshot;
        private SnapshotGeneration _lastReleasedSharedSnapshotGeneration;

        internal bool TryPrepareSharedReload(ClientSharedReloadBoundary boundary, out string failure)
        {
            if (boundary == null) throw new ArgumentNullException(nameof(boundary));
            lock (_loadGate)
            using (StateGate.EnterRestore())
            {
                failure = string.Empty;
                if (CommandPlane.IsTerminal || Epoch.Binding == null)
                    return RejectShared("The client session is no longer live.", out failure);
                bool superseding = _sharedReloadBoundary != null
                    && !_sharedReloadBoundary.ExactlyEquals(boundary);
                if (superseding && (Epoch.State != ClientEpochState.ReloadingAtJoinPoint
                        || boundary.Round <= _sharedReloadBoundary.Round
                        || !_sharedReloadBoundary.HasSameFrontier(boundary)))
                    return RejectShared("A shared reload retry requires a later round at the exact same parked frontier.", out failure);
                if (_lastReleasedSharedOperation == boundary.OperationId
                    && boundary.Round <= _lastReleasedSharedRound)
                    return RejectShared("This shared reload operation has already been released.", out failure);
                if (Epoch.State != ClientEpochState.Gameplay
                    && !(Epoch.State == ClientEpochState.ReloadingAtJoinPoint
                        && _sharedReloadBoundary != null))
                    return RejectShared("The client is not in gameplay or this shared reload.", out failure);
                if (!boundary.TryMatch(CommandPlane.Simulator.AppliedReceipt,
                        CommandPlane.Simulator.PendingTickCount, out failure))
                    return false;
                JournalPrefixCommitment received = CommandPlane.ReceivedCommitment;
                if (received.CanonicalGeneration != boundary.Generation
                    || received.FrameOrdinal < boundary.Required.FrameOrdinal)
                    return RejectShared("The client has not received the prepared journal prefix.", out failure);
                if (superseding)
                {
                    WorldLoadLifecyclePhase phase = _worldLoadFence.State.Phase;
                    // A world load already handed to ONI must settle first;
                    // resetting its fence cannot cancel native deserialization.
                    if (phase != WorldLoadLifecyclePhase.Completed
                        && phase != WorldLoadLifecyclePhase.Failed)
                        return false;
                    try { _sharedReloadRestore?.AbandonPendingForRecovery(); }
                    catch (Exception error)
                    { return RejectShared("The prior shared restore could not release: " + error.Message, out failure); }
                    if (_sharedReloadSnapshot != null)
                    {
                        _sharedReloadRetrySnapshot = _sharedReloadSnapshot;
                        _sharedReloadRetrySnapshotGeneration = _sharedReloadSnapshotGeneration;
                    }
                    _sharedReloadBoundary = boundary;
                    _sharedReloadSnapshot = null;
                    _sharedReloadRestore = null;
                    _sharedReloadState = null;
                    _sharedReloadCompletion = null;
                    _sharedReloadFailure = null;
                    _sharedReloadValidated = false;
                    return true;
                }
                if (_sharedReloadBoundary != null)
                    return string.IsNullOrEmpty(_sharedReloadFailure)
                        || RejectShared(_sharedReloadFailure, out failure);
                ClientStepResult parked = Epoch.Transition(Epoch.Binding,
                    ClientEpochState.Gameplay, ClientEpochState.ReloadingAtJoinPoint);
                if (parked.Status != ClientStepStatus.Accepted)
                    return RejectShared(parked.Detail, out failure);
                // A peer may have accepted Release while another peer's
                // release acknowledgement was lost. The host then retries the
                // same held cut. Preserve one immutable released snapshot so
                // this peer can join that later round without rewinding T.
                if (_lastReleasedSharedBoundary != null
                    && boundary.Round > _lastReleasedSharedBoundary.Round
                    && boundary.HasSameFrontier(_lastReleasedSharedBoundary))
                {
                    _sharedReloadRetrySnapshot = _lastReleasedSharedSnapshot;
                    _sharedReloadRetrySnapshotGeneration = _lastReleasedSharedSnapshotGeneration;
                }
                _sharedReloadBoundary = boundary;
                _sharedReloadFailure = null;
                _sharedReloadValidated = false;
                return true;
            }
        }

        internal string BeginSharedReload(string operationId, long round,
            CanonicalSnapshot snapshot, SnapshotGeneration snapshotGeneration,
            CanonicalSnapshotRestorePort restore, CanonicalDeterministicStatePort state,
            LifecycleRegistry lifecycles, Action<string> completion)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (restore == null) throw new ArgumentNullException(nameof(restore));
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (lifecycles == null) throw new ArgumentNullException(nameof(lifecycles));
            if (completion == null) throw new ArgumentNullException(nameof(completion));
            bool duplicateCompleted = false;
            lock (_loadGate)
            using (StateGate.EnterRestore())
            {
                if (!OwnsSharedReload(operationId, round))
                    return "The shared snapshot does not own the prepared client operation.";
                if (_sharedReloadFailure != null) return _sharedReloadFailure;
                if (_sharedReloadSnapshot != null)
                {
                    if (_sharedReloadSnapshotGeneration != snapshotGeneration
                        || !SameSharedSnapshot(_sharedReloadSnapshot, snapshot))
                        return "A shared reload operation cannot replace its accepted snapshot.";
                    if (!_sharedReloadValidated) return string.Empty;
                    duplicateCompleted = true;
                }
                else
                {
                    string mismatch = ValidateSharedSnapshot(snapshot, snapshotGeneration);
                    if (mismatch.Length != 0) return mismatch;
                    if (!_sharedReloadBoundary.TryMatch(CommandPlane.Simulator.AppliedReceipt,
                            CommandPlane.Simulator.PendingTickCount, out mismatch))
                        return mismatch.Length == 0
                            ? "The prepared client left its completed tick boundary." : mismatch;
                    string recycled = _worldLoadFence.CompleteAndResetForSharedReload();
                    if (recycled.Length != 0) return recycled;
                    WorldLoadTransitionResult begun = _worldLoadFence.BeginSnapshot(
                        snapshotGeneration, new SharedReloadContinuation(this));
                    if (!begun.Succeeded) return begun.Failure;
                    _sharedReloadSnapshot = snapshot;
                    _sharedReloadSnapshotGeneration = snapshotGeneration;
                    _sharedReloadRestore = restore;
                    _sharedReloadState = state;
                    _sharedReloadCompletion = completion;
                    try
                    {
                        // The old objects are about to disappear. The next
                        // preload owns their exact identities and frontier.
                        lifecycles.ResetForCanonicalRecovery(EntitySnapshotCodec.DecodeAllocator(
                            snapshot.DeterministicState.EntityAllocatorState));
                        NativeWorldLoadResult loaded = restore.LoadNative(snapshot,
                            snapshotGeneration, begun.Capability, NativeWorldLoadPurpose.JoinPoint);
                        if (loaded == null || !loaded.Succeeded)
                            return FailSharedReload("Shared snapshot load failed: "
                                + (loaded?.FailureDetail ?? "no result"));
                    }
                    catch (Exception error)
                    {
                        return FailSharedReload("Shared snapshot load failed: " + error.Message);
                    }
                }
            }
            if (duplicateCompleted) completion(string.Empty);
            return string.Empty;
        }

        private void CompleteSharedReload(NativeWorldLoadCompletion completion)
        {
            Action<string> callback;
            string failure = string.Empty;
            lock (_loadGate)
            using (StateGate.EnterRestore())
            {
                callback = _sharedReloadCompletion;
                try
                {
                    if (_sharedReloadBoundary == null || _sharedReloadSnapshot == null
                        || _sharedReloadRestore == null || _sharedReloadValidated
                        || Epoch.State != ClientEpochState.ReloadingAtJoinPoint)
                        throw new InvalidOperationException("The shared reload completion is stale or duplicated.");
                    if (!_sharedReloadBoundary.TryMatch(CommandPlane.Simulator.AppliedReceipt,
                            CommandPlane.Simulator.PendingTickCount, out string moved))
                        throw new InvalidOperationException("The client left the shared reload boundary: " + moved);
                    _sharedReloadRestore.RestoreDeterministicState(_sharedReloadSnapshot, completion);
                    CanonicalSnapshotStateObservation observed = _sharedReloadState.Observe();
                    if (!observed.Matches(_sharedReloadSnapshot.Manifest))
                        throw new InvalidOperationException("Shared snapshot readback failed: "
                            + observed.DescribeMismatch(_sharedReloadSnapshot.Manifest));
                    RequireSharedTransition(_worldLoadFence.AdvanceToTailReplay());
                    RequireSharedTransition(_worldLoadFence.CompleteTailReplay());
                    _lastReloadedSnapshotGeneration = _sharedReloadSnapshotGeneration;
                    _sharedReloadValidated = true;
                    _sharedReloadRestore = null;
                    _sharedReloadState = null;
                }
                catch (Exception error)
                {
                    failure = FailSharedReload("Shared snapshot validation failed: " + error.Message);
                }
                _sharedReloadCompletion = null;
            }
            // The world remains parked until the host releases the quorum.
            callback?.Invoke(failure);
        }

        internal bool ReleaseSharedReload(string operationId, long round)
        {
            lock (_loadGate)
            using (StateGate.EnterRestore())
            {
                if (_sharedReloadBoundary == null && Epoch.State == ClientEpochState.Gameplay
                    && !CommandPlane.IsTerminal
                    && _lastReleasedSharedOperation == operationId && _lastReleasedSharedRound == round)
                    return true;
                if (!OwnsSharedReload(operationId, round) || !_sharedReloadValidated
                    || _sharedReloadFailure != null || CommandPlane.IsTerminal)
                    return false;
                // A reliable transport may deliver the first new TickStart
                // before Release. It stays queued; only receipt must remain T.
                if (!_sharedReloadBoundary.TryMatch(CommandPlane.Simulator.AppliedReceipt,
                        pendingTickCount: 0, out _))
                    return false;
                ClientStepResult resumed = Epoch.Transition(Epoch.Binding,
                    ClientEpochState.ReloadingAtJoinPoint, ClientEpochState.Gameplay);
                if (resumed.Status != ClientStepStatus.Accepted) return false;
                _lastReleasedSharedOperation = operationId;
                _lastReleasedSharedRound = round;
                _lastReleasedSharedBoundary = _sharedReloadBoundary;
                _lastReleasedSharedSnapshot = _sharedReloadSnapshot;
                _lastReleasedSharedSnapshotGeneration = _sharedReloadSnapshotGeneration;
                ClearSharedReload();
            }
            _localWorldResume.ResumeAfterWorldLoad();
            return true;
        }

        private string ValidateSharedSnapshot(CanonicalSnapshot snapshot, SnapshotGeneration generation)
        {
            CanonicalSnapshotManifest manifest = snapshot.Manifest;
            CanonicalSnapshotManifest original = _snapshot.Manifest;
            bool exactRetry = _sharedReloadRetrySnapshot != null
                && generation == _sharedReloadRetrySnapshotGeneration
                && SameSharedSnapshot(_sharedReloadRetrySnapshot, snapshot);
            // A newcomer can finish its original admission on S before the
            // cohort needs another round. It has no shared-release history,
            // but that validated initial snapshot is an equally exact proof
            // of S, provided no newer physical snapshot has replaced it.
            bool exactInitialAdmission = generation == _snapshotGeneration
                && generation == _lastReloadedSnapshotGeneration
                && SameSharedSnapshot(_snapshot, snapshot);
            if (_sharedReloadRetrySnapshot != null && !exactRetry)
                return "A shared reload retry must use the exact previously accepted snapshot and generation.";
            if (generation.Value < _lastReloadedSnapshotGeneration.Value
                || (generation == _lastReloadedSnapshotGeneration
                    && !exactRetry && !exactInitialAdmission))
                return "The shared snapshot generation is stale.";
            if (manifest.ProtocolVersion != original.ProtocolVersion
                || !string.Equals(manifest.GameBuildId, original.GameBuildId, StringComparison.Ordinal)
                || !manifest.ProposalRegistryFingerprint.Equals(original.ProposalRegistryFingerprint)
                || !manifest.RegistryFingerprint.Equals(original.RegistryFingerprint)
                || manifest.NativeSimulationStateSchemaVersion != original.NativeSimulationStateSchemaVersion)
                return "The shared snapshot is incompatible with the running game and command registries.";
            CommandPrefixAnchor anchor = manifest.PrefixAnchor;
            if (anchor.CanonicalGeneration != _sharedReloadBoundary.Generation
                || anchor.CutTick != _sharedReloadBoundary.Tick
                || anchor.CutSequence != _sharedReloadBoundary.Sequence
                || !anchor.PrefixCommitment.Equals(_sharedReloadBoundary.Required))
                return "The shared snapshot does not describe the exact prepared tick and journal prefix.";
            return string.Empty;
        }

        private string FailSharedReload(string failure)
        {
            _sharedReloadFailure = failure;
            try { _sharedReloadRestore?.AbandonPendingForRecovery(); }
            catch (Exception cleanup) { _sharedReloadFailure += "; restore cleanup failed: " + cleanup.Message; }
            _sharedReloadRestore = null;
            _sharedReloadState = null;
            _worldLoadFence.Fail(_sharedReloadFailure);
            return _sharedReloadFailure;
        }

        private void AbandonSharedReload()
        {
            lock (_loadGate)
            {
                _sharedReloadRestore?.AbandonPendingForRecovery();
                ClearSharedReload();
                _lastReleasedSharedBoundary = null;
                _lastReleasedSharedSnapshot = null;
                _lastReleasedSharedSnapshotGeneration = default;
                _lastReleasedSharedOperation = null;
                _lastReleasedSharedRound = 0;
            }
        }

        private void ClearSharedReload()
        {
            _sharedReloadBoundary = null;
            _sharedReloadSnapshot = null;
            _sharedReloadRestore = null;
            _sharedReloadState = null;
            _sharedReloadCompletion = null;
            _sharedReloadFailure = null;
            _sharedReloadValidated = false;
            _sharedReloadRetrySnapshot = null;
            _sharedReloadRetrySnapshotGeneration = default;
        }

        private bool OwnsSharedReload(string operationId, long round)
            => _sharedReloadBoundary != null
                && _sharedReloadBoundary.OperationId == operationId
                && _sharedReloadBoundary.Round == round
                && Epoch.State == ClientEpochState.ReloadingAtJoinPoint;

        internal bool HasAcceptedSharedReload(string operationId, long round)
        {
            lock (_loadGate)
                return OwnsSharedReload(operationId, round) && _sharedReloadSnapshot != null;
        }

        private static bool RejectShared(string reason, out string failure)
        {
            failure = reason;
            return false;
        }

        private static void RequireSharedTransition(WorldLoadTransitionResult result)
        {
            if (result == null || !result.Succeeded)
                throw new InvalidOperationException(result?.Failure ?? "Shared world-load transition returned no result.");
        }

        private static bool SameSharedSnapshot(CanonicalSnapshot left, CanonicalSnapshot right)
        {
            CanonicalSnapshotManifest a = left.Manifest, b = right.Manifest;
            return a.SnapshotId == b.SnapshotId && a.ProtocolVersion == b.ProtocolVersion
                && a.GameBuildId == b.GameBuildId && a.PrefixAnchor.Equals(b.PrefixAnchor)
                && a.RegistryFingerprint.Equals(b.RegistryFingerprint)
                && a.ProposalRegistryFingerprint.Equals(b.ProposalRegistryFingerprint)
                && a.NativeSimulationStateSchemaVersion == b.NativeSimulationStateSchemaVersion
                && a.NativeSaveDigest.Equals(b.NativeSaveDigest)
                && a.SchedulerStateDigest.Equals(b.SchedulerStateDigest)
                && a.RandomStateDigest.Equals(b.RandomStateDigest)
                && a.EntityAllocatorStateDigest.Equals(b.EntityAllocatorStateDigest)
                && a.LifecycleStateDigest.Equals(b.LifecycleStateDigest)
                && a.NativeSimulationStateDigest.Equals(b.NativeSimulationStateDigest)
                && a.SemanticSealsDigest.Equals(b.SemanticSealsDigest)
                && a.PendingCommandsDigest.Equals(b.PendingCommandsDigest)
                && left.NativeSaveArtifact.Equals(right.NativeSaveArtifact)
                && left.DeterministicState.SchedulerState.Equals(right.DeterministicState.SchedulerState)
                && left.DeterministicState.RandomState.Equals(right.DeterministicState.RandomState)
                && left.DeterministicState.EntityAllocatorState.Equals(right.DeterministicState.EntityAllocatorState)
                && left.DeterministicState.LifecycleState.Equals(right.DeterministicState.LifecycleState)
                && left.DeterministicState.NativeSimulationState.Payload.Equals(right.DeterministicState.NativeSimulationState.Payload)
                && left.DeterministicState.SemanticSeals.Equals(right.DeterministicState.SemanticSeals)
                && left.DeterministicState.PendingCommands.Equals(right.DeterministicState.PendingCommands);
        }

        private sealed class SharedReloadContinuation : IClientWorldLoadContinuation
        {
            private readonly ClientSessionRuntime _owner;
            internal SharedReloadContinuation(ClientSessionRuntime owner) => _owner = owner;
            public void ContinueAfterWorldSpawned(NativeWorldLoadCompletion completion)
                => _owner.CompleteSharedReload(completion);
        }
    }
}
