using System;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public sealed partial class MultiplayerPersistentRoot : IHostSharedAdmissionBarrier, IRoomReloadWorld
    {
        private NetworkRoomReloadChannel _roomReload;
        private bool _sharedHostLoadFailed;
        private CanonicalSnapshot _sharedHostSnapshot;
        private Presentation.RecoveryViewPosition _sharedHostView;

        internal void BindRoomReload(ProductionProcessTransportBindingSlot transport)
            => _roomReload = new NetworkRoomReloadChannel(() => transport.PresenceDirectory, transport, this);

        internal ClientSessionRuntime ReadLiveClientRuntime()
            => (_planes.ClientSessions as ClientSessionSlot)?.ReadRuntimeForSharedReload();

        public bool ShouldDeferSharedAdmission()
        {
            if (_roomReload?.IsActive == true || SessionRecovery.IsHoldingWorld) return false;
            HostAuthorityCoordinator coordinator = _planes.Host.ReadCoordinator();
            HostRoomReloadPoint state = coordinator?.ReadRoomReloadPoint();
            if (state == null || state.LivePeers.Count == 0) return false;
            // Existing proposals drain normally. Only new world mutations are
            // held while the next actual hash-sealed boundary is reached.
            SharedWorldReloadStatus.WaitingForBoundary = true;
            SessionLoadingProgress.Begin(SessionLoadingStage.Synchronizing);
            return coordinator.ReadRecoveryCheckpointPoint(0) == null;
        }

        public void ClearSharedAdmissionWait()
        {
            SharedWorldReloadStatus.WaitingForBoundary = false;
            if (_roomReload?.IsActive != true && !SessionRecovery.IsHoldingWorld)
                SessionLoadingProgress.SetStage(SessionLoadingStage.Complete);
        }

        private bool TryBeginSharedHostReload(HostAuthorityCoordinator coordinator,
            SealedCanonicalArtifact artifact, HostRoomReloadPoint point)
        {
            if (_roomReload == null || point?.Receipt == null) return false;
            _sharedHostLoadFailed = false;
            _sharedHostView = Presentation.RecoveryViewPosition.Capture();
            try
            {
                return _roomReload.TryBeginHost(artifact, point.Receipt, point.LivePeers,
                    () => coordinator.TryScheduleSharedJoinPoint(artifact.Snapshot,
                        artifact.SnapshotGeneration, point.LivePeers, out _));
            }
            catch (HostAuthorityTerminalException failure)
            {
                // The cut may already be published even though TryBeginHost
                // has not installed its active operation. That channel cannot
                // contain this fault yet; a false preflight result would hide
                // a terminal authority and leave the healthy-looking UI stuck.
                _sharedHostLoadFailed = true;
                WorldLoadDispatchGate.FailClosed();
                GameBridge.Native.Harmony.NativeHarmonyBootstrap
                    .StopLoadedWorldAfterTerminalFailure(failure);
                ProductionLog.LogError("[room-reload] authority publication failed: " + failure);
                try
                {
                    if (SessionActivation is ProductionSessionActivationOwner owner
                        && owner.RequestRecovery(failure))
                        return false;
                }
                catch (Exception recoveryFailure)
                {
                    ProductionLog.LogError("[room-reload] recovery dispatch failed: " + recoveryFailure);
                }
                SessionRecovery.Pause("Shared world reload could not publish its authority cut: "
                    + failure.Message);
                SessionRecovery.BindActions(null,
                    SessionActivation == null ? null : () => SessionActivation.TryTerminate());
                return false;
            }
        }

        internal bool NoteSharedHostReloadCompleted(RoomReloadIdentity expected, string failure)
        {
            if (expected == null) return false;
            if (_roomReload?.IsCurrentHostOperation(expected) != true) return true;
            if (string.IsNullOrEmpty(failure))
                failure = (SessionActivation as ProductionSessionActivationOwner)
                    ?.ValidateSharedHostSnapshot(_sharedHostSnapshot)
                    ?? "The shared host validation owner is unavailable.";
            if (!string.IsNullOrEmpty(failure))
            {
                _sharedHostLoadFailed = true;
                _roomReload.ReportHostFailure(expected, failure);
                return true;
            }
            _roomReload.NoteHostLoaded(expected);
            return true;
        }

        bool IRoomReloadWorld.IsHost
            => _roles.TryGet(out var role) && role == MultiplayerRuntimeRole.Host;

        CanonicalEpochGeneration? IRoomReloadWorld.Generation
            => _roles.TryGet(out var role) && role == MultiplayerRuntimeRole.Host
                ? _planes.Host.ReadCoordinator()?.ReadRoomReloadPoint()?.Receipt?.CanonicalGeneration
                : _planes.ClientStatus.ReadAppliedReceipt()?.CanonicalGeneration;

        bool IRoomReloadWorld.TryPrepareClient(RoomReloadIdentity identity, out string failure)
        {
            failure = "The active client reload owner is unavailable.";
            return SessionActivation is ProductionSessionActivationOwner owner
                && owner.TryPrepareSharedClientReload(identity.OperationId, identity.Round,
                    identity.CanonicalGeneration, identity.Tick, identity.Sequence, identity.StateHash,
                    identity.RequiredCommitment, out failure);
        }

        string IRoomReloadWorld.BeginClientReload(RoomReloadIdentity identity, CanonicalSnapshot snapshot,
            System.Action<string> completed)
            => SessionActivation is ProductionSessionActivationOwner owner
                ? owner.BeginSharedClientReload(identity.OperationId, identity.Round, snapshot,
                    identity.SnapshotGeneration, completed)
                : "The active client reload owner is unavailable.";

        bool IRoomReloadWorld.ReleaseClient(RoomReloadIdentity identity)
            => SessionActivation is ProductionSessionActivationOwner owner
                && owner.ReleaseSharedClientReload(identity.OperationId, identity.Round);

        string IRoomReloadWorld.BeginHostReload(SealedCanonicalArtifact artifact, RoomReloadIdentity identity)
        {
            _simulationLoop.SuspendHostPacing();
            if (SessionActivation is not ProductionSessionActivationOwner owner)
                return "The host reload owner is unavailable.";
            if (owner.HasSharedHostLoadInFlight) return "A previous host world load is still finishing.";
            _sharedHostSnapshot = artifact.Snapshot;
            string failure = owner.BeginSharedHostJoinPointReload(artifact, identity);
            _sharedHostLoadFailed = !string.IsNullOrEmpty(failure);
            return failure;
        }

        bool IRoomReloadWorld.JoiningPeersReady
            => _planes.Host.ReadCoordinator()?.JoiningPeersReadyForRoomReload == true;

        void IRoomReloadWorld.CloseHostQuorum() => CloseHostJoinPointReloadQuorum();

        void IRoomReloadWorld.ReportProgress(string stage, int completed, int total)
        {
            if (SharedWorldReloadStatus.Failed && stage == "preparing") SessionRecovery.Clear();
            SharedWorldReloadStatus.Report(stage, completed, total);
            if (!SessionLoadingProgress.Read().IsActive)
                SessionLoadingProgress.Begin(SessionLoadingStage.Synchronizing);
        }

        void IRoomReloadWorld.CompletePresentation()
        {
            _sharedHostView?.Restore();
            _sharedHostView = null;
            SharedWorldReloadStatus.Clear();
            SessionLoadingProgress.SetStage(SessionLoadingStage.Complete);
            ProductionLog.Log("[room-reload] all required participants validated the current snapshot; continuing the same generation.");
        }

        void IRoomReloadWorld.Pause(string reason)
        {
            SharedWorldReloadStatus.Fail();
            SessionRecovery.Pause(reason);
            bool host = ((IRoomReloadWorld)this).IsHost;
            SessionRecovery.BindActions(host ? (System.Action)RetrySharedRoomReload : null,
                () =>
                {
                    if (Transport.Steamworks.SteamLobby.InLobby) Transport.Steamworks.SteamLobby.LeaveLobby();
                    SessionActivation?.TryTerminate();
                });
            ProductionLog.LogError("[room-reload] paused: " + reason);
        }

        private void RetrySharedRoomReload()
        {
            if (!SharedWorldReloadStatus.Failed || _roomReload == null) return;
            if (SessionActivation is ProductionSessionActivationOwner loadingOwner
                && loadingOwner.HasSharedHostLoadInFlight)
            {
                SessionRecovery.Pause("The previous host world load is still finishing; retry after it completes.");
                return;
            }
            if (_sharedHostLoadFailed)
            {
                SessionRecovery.Clear();
                (SessionActivation as ProductionSessionActivationOwner)?.RequestRecovery(
                    new HostAuthorityTerminalException(HostAuthorityFailureCode.SimulationFailure,
                        "The host's current-cut reload failed its restore validation."));
                return;
            }
            var point = _planes.Host.ReadCoordinator()?.ReadRoomReloadPoint();
            if (point == null || !_roomReload.TryRetryHost(point.LivePeers)) return;
            SessionRecovery.Clear();
        }

        internal bool AbandonSharedReloadAfterCarrierLoss()
        {
            if (!SharedWorldReloadStatus.Active) return false;
            _roomReload?.Reset(); SharedWorldReloadStatus.Clear();
            return true;
        }
    }
}
