using System;
using System.Diagnostics;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Recovery;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Integration.Transport.Steamworks;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed partial class ProductionSessionActivationOwner
    {
        private ClientActivationRequest _recoveryClientRequest;
        private Presentation.RecoveryViewPosition _recoveryView;
        private CanonicalSnapshot _recoveryCheckpoint;
        private CanonicalSnapshot[] _recoveryCheckpoints = Array.Empty<CanonicalSnapshot>();
        private int _recoveryCheckpointIndex;
        private bool _recoveryIsHost;
        private bool _recoveryRestarting;
        private long _recoveryStartedAt;
        private long _recoveryQueuedAt;
        private double _recoveryDelaySeconds = 1;

        // Only queues work. Native world destruction must never occur inside
        // a Harmony finalizer, transport callback, or an active simulation lease.
        internal bool RequestRecovery(Exception failure)
        {
            if (failure == null) throw new ArgumentNullException(nameof(failure));
            if (failure is NativeTransportTerminalException lost
                && lost.Cause == TransportFaultCause.NativeCarrierClosed
                && _state == SessionState.ClientLive
                && _root.AbandonSharedReloadAfterCarrierLoss())
                SessionRecovery.Clear();
            if (_recoveryRestarting)
            {
                // Retiring a socket can report its expected close reentrantly.
                // A failure after the new attempt starts must remain visible.
                if (!_terminating && _state != SessionState.Idle)
                {
                    _root.WorldLoadDispatchGate.FailClosed();
                    SessionRecovery.Pause("Recovery failed: " + failure.Message);
                }
                return true;
            }
            if (SessionRecovery.IsHoldingWorld)
            {
                if (SessionRecovery.Read().Phase == SessionRecoveryPhase.Restoring)
                {
                    _recoveryQueuedAt = Stopwatch.GetTimestamp();
                    _recoveryDelaySeconds = failure is NativeTransportTerminalException waiting
                        && waiting.Cause == TransportFaultCause.HostTemporarilyUnavailable ? 30 : 3;
                    SessionRecovery.FailAttempt("Recovery failed: " + failure.Message,
                        failure is NativeTransportTerminalException retryTransport
                            && (retryTransport.Cause == TransportFaultCause.NativeCarrierClosed
                                || retryTransport.Cause == TransportFaultCause.HostTemporarilyUnavailable));
                }
                return true;
            }
            bool host = _state == SessionState.HostLive;
            bool joiningBusy = _state == SessionState.ClientJoining
                && failure is NativeTransportTerminalException busy
                && busy.Cause == TransportFaultCause.HostTemporarilyUnavailable;
            bool client = _state == SessionState.ClientLive || joiningBusy;
            if (!host && !client) return false;
            _recoveryIsHost = host;
            _recoveryView = Presentation.RecoveryViewPosition.Capture();
            bool automatic = false;
            string reason = failure.GetType().Name;
            if (client && failure is ClientSimulationTerminalException simulation)
            {
                reason = "client:" + simulation.FailureCode;
                automatic = IsRecoverableClientFailure(simulation.FailureCode);
            }
            else if (host && failure is HostAuthorityTerminalException authority)
            {
                reason = "host:" + authority.Code;
                automatic = authority.Code == HostAuthorityFailureCode.SimulationFailure
                    || authority.Code == HostAuthorityFailureCode.InvalidStateTransition;
            }
            else if (host && failure is GameBridge.Entity.NativeMaterializationTerminalException)
            {
                reason = "host:NativeMaterialization";
                automatic = true;
            }
            else if (client && failure is NativeTransportTerminalException transport)
            {
                reason = "transport:" + transport.Cause;
                automatic = transport.Cause == TransportFaultCause.NativeCarrierClosed
                    || transport.Cause == TransportFaultCause.HostTemporarilyUnavailable;
            }
            if (host)
            {
                _recoveryCheckpoint = CaptureHostRecoveryCheckpoint();
                _recoveryCheckpoints = _root.ReadRecoveryCheckpoints();
                _recoveryCheckpointIndex = 0;
                automatic &= _recoveryCheckpoint != null;
            }
            else automatic &= _recoveryClientRequest != null;
            BindRecoveryActions();
            _root.PrepareRecoveryPresentation();
            _root.WorldLoadDispatchGate.FailClosed();
            NativeHarmonyBootstrap.StopLoadedWorldAfterTerminalFailure(failure);
            _detail = failure.Message;
            _recoveryQueuedAt = Stopwatch.GetTimestamp();
            _recoveryDelaySeconds = joiningBusy ? 30 : 1;
            SessionFailureKind kind = automatic
                ? host ? SessionFailureKind.HostExecutionFailed : SessionFailureKind.ClientStateMismatch
                : SessionFailureKind.Unknown;
            SessionRecoveryAction action = SessionFailurePolicy.Classify(kind,
                commandCommitted: true, hostStateTrusted: client,
                hasTrustedCheckpoint: _recoveryCheckpoint != null);
            SessionRecovery.Request(reason, action != SessionRecoveryAction.PauseForUser);
            ProductionLog.LogWarning("[recovery] " + reason + ": " + failure.Message);
            return true;
        }

        internal static bool IsRecoverableClientFailure(ClientFailureCode code)
            => code == ClientFailureCode.StateHashMismatch
                || code == ClientFailureCode.TargetMissing
                || code == ClientFailureCode.TargetRevisionMismatch
                || code == ClientFailureCode.TargetTombstoned
                || code == ClientFailureCode.HandlerRejected
                || code == ClientFailureCode.HandlerThrew
                || code == ClientFailureCode.BufferCapacityExceeded;

        private bool RequestTransportRecovery(TransportPumpOutcome outcome)
            => RequestRecovery(new NativeTransportTerminalException(
                outcome.NativeFault, outcome.FaultCause, outcome.Inner, "recovery"));

        internal void PollRecovery()
        {
            if (_recoveryRestarting) return;
            var recovery = SessionRecovery.Read();
            if (!recovery.IsActive) return;
            if (recovery.Phase == SessionRecoveryPhase.Restoring)
            {
                if (_state == SessionState.HostLive || _state == SessionState.ClientLive)
                {
                    SessionRecovery.Complete();
                    _recoveryView?.Restore();
                    _recoveryView = null;
                    _recoveryCheckpoint = null;
                    _recoveryCheckpoints = Array.Empty<CanonicalSnapshot>();
                    _hostRecoveryDeterministic = null;
                    BindRecoveryActions();
                    ProductionLog.Log("[recovery] restored world passed the session Ready barrier.");
                }
                else if ((Stopwatch.GetTimestamp() - _recoveryStartedAt)
                    / (double)Stopwatch.Frequency > 600)
                {
                    _root.WorldLoadDispatchGate.FailClosed();
                    SessionRecovery.Pause("The restored world did not finish validation within ten minutes.");
                }
                return;
            }
            // Allows the failed callback and peer-close notification to unwind.
            if ((Stopwatch.GetTimestamp() - _recoveryQueuedAt)
                / (double)Stopwatch.Frequency < _recoveryDelaySeconds) return;
            if (!SessionRecovery.TryStartAttempt()) return;
            _recoveryRestarting = true;
            _recoveryStartedAt = Stopwatch.GetTimestamp();
            try
            {
                if (_recoveryIsHost)
                {
                    string failure = BeginHostCheckpointRecovery(_recoveryCheckpoint);
                    if (!string.IsNullOrEmpty(failure))
                    {
                        _root.WorldLoadDispatchGate.FailClosed();
                        SessionRecovery.Pause(failure);
                    }
                }
                else
                {
                    ClientActivationRequest request = _recoveryClientRequest;
                    if (request == null)
                        throw new InvalidOperationException("The original host connection is unavailable.");
                    var receipt = _root.ReadLiveClientRuntime()?.CommandPlane?.Simulator?.AppliedReceipt;
                    if (receipt != null)
                        GridRecoveryEvents.Record("full-resync", "all", receipt.CompletedTick,
                            receipt.CanonicalGeneration.Value, "ReloadStarted");
                    RetireSessionForRecovery();
                    SessionActivationOutcome outcome = HandleClient(request);
                    if (outcome.Code == SessionActivationOutcomeCode.Rejected)
                        SessionRecovery.Pause(outcome.Detail);
                }
            }
            catch (Exception error)
            {
                _root.WorldLoadDispatchGate.FailClosed();
                SessionRecovery.Pause(error.Message);
                ProductionLog.LogError("[recovery] restore failed: " + error);
            }
            finally { _recoveryRestarting = false; }
        }

        private void RetireSessionForRecovery()
        {
            HandleTerminate();
            _root.ResetSession();
            if (_lastTeardownFailure != null)
                throw new InvalidOperationException(
                    "The previous session could not be safely retired.", _lastTeardownFailure);
        }

        private void BindRecoveryActions()
            => SessionRecovery.BindActions(
                (_recoveryIsHost ? _recoveryCheckpoint != null && _hostRecoveryDeterministic != null
                    : _recoveryClientRequest != null) ? (System.Action)RetryRecovery : null,
                ExitRecoveryRoom,
                _recoveryIsHost && _recoveryCheckpointIndex + 1 < _recoveryCheckpoints.Length
                    ? (System.Action)RecoverPreviousCheckpoint : null);

        private void ExitRecoveryRoom()
        {
            if (SteamLobby.InLobby) SteamLobby.LeaveLobby();
            TryTerminate();
        }

        private void RecoverPreviousCheckpoint()
        {
            if (!SessionRecovery.Read().IsPaused
                || !_recoveryIsHost
                || _recoveryCheckpointIndex + 1 >= _recoveryCheckpoints.Length) return;
            _recoveryCheckpoint = _recoveryCheckpoints[++_recoveryCheckpointIndex];
            BindRecoveryActions();
            RetryRecovery();
        }

        private void RetryRecovery()
        {
            if (!SessionRecovery.Read().IsPaused) return;
            _recoveryQueuedAt = Stopwatch.GetTimestamp();
            _recoveryDelaySeconds = 1;
            SessionRecovery.Retry();
        }

        internal static void PumpRecoveryFromUpdate()
        {
            if (MultiplayerRuntimeBootstrap.TryReadSessionActivation(out var activation)
                && activation is ProductionSessionActivationOwner owner)
                owner.PollRecovery();
        }
    }
}
