using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed partial class ProductionSessionActivationOwner
    {
        private Presentation.RecoveryViewPosition _sharedClientReloadView;
        private bool _sharedClientReloadViewCaptured;

        internal bool TryPrepareSharedClientReload(string operationId, long round,
            CanonicalEpochGeneration generation, long tick, long sequence,
            ImmutableDigest stateHash, JournalPrefixCommitment required, out string failure)
        {
            failure = string.Empty;
            if (_state != SessionState.ClientLive || _runtime == null)
            {
                failure = "Shared reload preparation requires a live client session.";
                return false;
            }
            if (_runtime.Simulation.Driver.HasActiveLease) return false;
            ClientSessionRuntime client = _root.ReadLiveClientRuntime();
            if (client == null)
            {
                failure = "The live client command plane is unavailable.";
                return false;
            }
            try
            {
                bool prepared = client.TryPrepareSharedReload(new ClientSharedReloadBoundary(
                    operationId, round, generation, tick, sequence, stateHash, required), out failure);
                if (prepared && !_sharedClientReloadViewCaptured)
                {
                    _sharedClientReloadView = Presentation.RecoveryViewPosition.Capture();
                    _sharedClientReloadViewCaptured = true;
                }
                return prepared;
            }
            catch (ArgumentException error)
            {
                failure = error.Message;
                return false;
            }
        }

        internal string BeginSharedClientReload(string operationId, long round,
            CanonicalSnapshot snapshot, SnapshotGeneration snapshotGeneration,
            Action<string> completion)
        {
            if (_state != SessionState.ClientLive || _runtime == null)
                return "Shared snapshot loading requires a live client session.";
            if (_runtime.Simulation.Driver.HasActiveLease)
                return "The client is still executing a native tick.";
            if (_runtime.Simulation.DeterministicState is not CanonicalDeterministicStatePort state)
                return "The client does not own canonical deterministic restore state.";
            ClientSessionRuntime client = _root.ReadLiveClientRuntime();
            if (client == null) return "The live client command plane is unavailable.";
            if (!client.HasAcceptedSharedReload(operationId, round)
                && _nativeRuntime.NativeSimulationState.CreateInvocation()
                    is NativeSimulationInvocation.ArmedCanonicalPlan)
                return "The client still owns an armed native tick at the reload boundary.";
            var restore = new CanonicalSnapshotRestorePort(_worldLoads,
                new ProductionLifecycleSnapshotRestorePort(_recoveryLifecycles,
                    state.CreatePostNativeRestorePort(), _restoreIdentities));
            return client.BeginSharedReload(operationId, round, snapshot, snapshotGeneration,
                restore, state, _recoveryLifecycles, completion);
        }

        internal bool ReleaseSharedClientReload(string operationId, long round)
        {
            if (_state != SessionState.ClientLive
                || _root.ReadLiveClientRuntime()?.ReleaseSharedReload(operationId, round) != true)
                return false;
            Presentation.RecoveryViewPosition view = _sharedClientReloadView;
            ClearSharedClientReloadView();
            view?.Restore();
            return true;
        }

        private void ClearSharedClientReloadView()
        {
            _sharedClientReloadView = null;
            _sharedClientReloadViewCaptured = false;
        }
    }
}
