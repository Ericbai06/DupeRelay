using System;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed partial class ProductionSessionActivationOwner
    {
        private readonly LifecycleRegistry _recoveryLifecycles;
        private HostActivationRequest _lastHostRecoveryRequest;
        private CanonicalDeterministicStatePort _hostRecoveryDeterministic;
        private CanonicalSnapshotRestorePort _hostRecoveryRestore;
        private CanonicalSnapshot _hostRecoverySnapshot;

        internal CanonicalSnapshot CaptureHostRecoveryCheckpoint()
        {
            // Keep the restore dependencies before retirement releases the
            // generation slot. They own native/lifecycle state, not a lease
            // that may execute a tick of the retired authority.
            _hostRecoveryDeterministic = _runtime?.Simulation.DeterministicState
                as CanonicalDeterministicStatePort
                ?? _hostRecoveryDeterministic;
            return _root.TryReadRecoveryCheckpoint(out CanonicalSnapshot snapshot)
                ? snapshot : null;
        }

        internal string BeginHostCheckpointRecovery(CanonicalSnapshot checkpoint)
        {
            if (checkpoint == null)
                return "No verified host checkpoint is available.";
            if (_lastHostRecoveryRequest == null || _hostRecoveryDeterministic == null)
                return "The host recovery configuration or canonical restore state is unavailable.";
            try
            {
                HostActivationRequest request = _lastHostRecoveryRequest;
                // Retirement stops the old carriers and journal. It does not
                // leave the Steam lobby. Every returning peer receives fresh
                // transport credentials and the new canonical generation.
                RetireSessionForRecovery();
                _hostRecoveryRestore = null;
                _hostRecoverySnapshot = checkpoint;
                _root.ClearTransportFault();
                _transport = request.Transport;
                _lobbyPasswordRequired = request.LobbyPassword.IsRequired;
                SetState(SessionState.HostArming, "restoring the verified host checkpoint");
                CanonicalEpochGeneration generation =
                    _canonicalGenerationAllocator.ReserveCanonicalGeneration();
                _hostCanonicalGeneration = generation;
                _bootstrap = _sessions.PrepareAuthenticatedBootstrap();
                _bootstrap.ArmLobbyPassword(request.LobbyPassword);
                NativeTransportActivationResult started = _bootstrap.TryActivateHost(
                    CreateHostTransportConfiguration(request, generation));
                if (started != NativeTransportActivationResult.Started)
                    throw new InvalidOperationException("Recovery host transport did not start: " + started);
                _localAuthority = CaptureLocalHostAuthority(_bootstrap);
                SnapshotGeneration snapshotGeneration = _snapshotGenerations.Next();
                RequireApplied(_hostReloadFence.Begin(snapshotGeneration), "begin checkpoint recovery");
                _recoveryLifecycles.ResetForCanonicalRecovery(
                    EntitySnapshotCodec.DecodeAllocator(checkpoint.DeterministicState.EntityAllocatorState));
                _nativeRuntime.NativeSimulationState.Clear();
                RequireRecoveryLayout().ResetSessionLayout();
                RequireRecoveryLayout().RequireClientLayout(
                    checkpoint.Manifest.PrefixAnchor.CanonicalGeneration,
                    checkpoint.DeterministicState.NativeSimulationState);
                _hostRecoveryRestore = new CanonicalSnapshotRestorePort(
                    _worldLoads,
                    new ProductionLifecycleSnapshotRestorePort(
                        _recoveryLifecycles,
                        _hostRecoveryDeterministic.CreatePostNativeRestorePort(),
                        _restoreIdentities));
                SetState(SessionState.HostLoading, "loading the verified host checkpoint");
                NativeWorldLoadResult loaded = _hostRecoveryRestore.LoadNative(
                    checkpoint, snapshotGeneration, _hostReloadFence.Capability);
                if (loaded == null || !loaded.Succeeded)
                    throw new InvalidOperationException("Checkpoint world load failed: "
                        + (loaded?.FailureDetail ?? "no result"));
                ProductionLog.Log("[recovery] loading verified checkpoint tick "
                    + checkpoint.Manifest.PrefixAnchor.CutTick
                    + " into canonical generation " + generation.Value
                    + "; the retired generation's journal tail is excluded.");
                return string.Empty;
            }
            catch (Exception error)
            {
                _lastAttemptFailure = "Host checkpoint recovery failed: " + error.Message;
                SetState(SessionState.Terminated, _lastAttemptFailure);
                ProductionLog.LogError("[recovery] " + _lastAttemptFailure);
                return _lastAttemptFailure;
            }
        }

        private void RestoreHostCheckpointAfterSpawn(NativeWorldLoadCompletion completion)
        {
            if (_hostRecoveryRestore == null) return;
            CanonicalSnapshot checkpoint = _hostRecoverySnapshot
                ?? throw new InvalidOperationException("Recovery lost its exact checkpoint.");
            // This validates the exact native completion and restores object
            // identities, random streams, native scheduler clocks, sim state
            // and pending lifecycle work. Semantic seals must agree before a
            // new authority may be assembled or the world may resume.
            bool validated = false;
            try
            {
                _hostRecoveryRestore.RestoreDeterministicState(checkpoint, completion);
                CanonicalSnapshotStateObservation restored =
                    _hostRecoveryDeterministic.Observe();
                if (!restored.Matches(checkpoint.Manifest))
                    throw new InvalidOperationException(
                        "Host checkpoint readback validation failed: "
                        + restored.DescribeMismatch(checkpoint.Manifest));
                _sessions.ReplaceFreshHostRandomForRecovery(
                    completion, checkpoint.DeterministicState.RandomState);
                // Fresh genesis requires an unbound random slot. Its exact fact
                // now carries the restored streams, so binding preserves them.
                _root.ResetRandomBindingForRecoveryGenesis();
                // Replace ownership records for genesis, retaining the restored
                // native clock/cursor values and the player's pause state.
                bool gameplayPaused = CanonicalGameplayPause.IsPaused;
                _nativeRuntime.NativeSimulationState.Clear();
                CanonicalGameplayPause.Set(gameplayPaused);
                RequireRecoveryLayout().ResetSessionLayout();
                _hostRecoveryRestore = null;
                _hostRecoverySnapshot = null;
                validated = true;
                ProductionLog.Log("[recovery] checkpoint deterministic restore and semantic validation completed.");
            }
            finally
            {
                if (!validated && _nativeRuntime.PreGenerationNativeTickFacts
                    is NativePreGenerationNativeTickFactsSource timing)
                    timing.AbandonUnclaimedRecoveryWorld(completion);
            }
        }

        private ICanonicalNativeLayoutPort RequireRecoveryLayout()
            => _nativeRuntime.NativeSimulationState as ICanonicalNativeLayoutPort
                ?? throw new InvalidOperationException(
                    "Host recovery requires the canonical native layout port.");

        private void AbandonHostRecoveryLoad()
        {
            _hostRecoveryRestore?.AbandonPendingForRecovery();
            _hostRecoveryRestore = null;
            _hostRecoverySnapshot = null;
            _joinPointReload.AbandonInFlight("session retirement abandoned the interrupted host reload");
        }
    }
}
