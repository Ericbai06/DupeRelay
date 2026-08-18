using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Host.Journal;

namespace ONI_Together.Multiplayer.Host
{
    public sealed partial class HostAuthorityCoordinator
    {
        public HostWorldActivationRecord CommitHostWorldActivation()
        {
            try
            {
                lock (_gate.SyncRoot)
                {
                    EnsureActive();
                    if (_hostActivation != null) return _hostActivation;
                    if (!_cut.IsLive)
                        throw new HostAuthorityTerminalException(
                            HostAuthorityFailureCode.InvalidStateTransition,
                            "Host world activation requires a live canonical cut.");
                    HostWorldActivationProof proof = CreateHostWorldActivationProof();
                    IHostWorldLifecycleActivationPort port = _ports.Simulation.WorldActivation;
                    if (!port.TryReserveNonReentrant(
                        proof, out IHostWorldActivationReservation reservation) || reservation == null)
                        throw new HostAuthorityTerminalException(
                            HostAuthorityFailureCode.InvalidStateTransition,
                            "Host world activation rejected the exact readiness proof.");
                    return PublishHostWorldActivation(proof, reservation);
                }
            }
            catch (HostAuthorityTerminalException exception)
            {
                TerminalizeOutsideGate(exception);
                throw;
            }
            catch (Exception exception)
            {
                HostAuthorityTerminalException terminal = new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.InvalidStateTransition,
                    "Host world activation publication failed: " + exception.Message,
                    exception);
                TerminalizeOutsideGate(terminal);
                throw terminal;
            }
        }

        private HostWorldActivationRecord PublishHostWorldActivation(
            HostWorldActivationProof proof,
            IHostWorldActivationReservation reservation)
        {
            using (reservation)
            {
                reservation.PublishActivatedWithoutCallbacksOrFailure();
                _hostActivation = new HostWorldActivationRecord(proof);
                return _hostActivation;
            }
        }

        private HostWorldActivationProof CreateHostWorldActivationProof()
        {
            CanonicalSnapshot snapshot = _cut.Published;
            JournalHead head = _journal.Head;
            AppliedSimulationReceipt receipt = _hostAppliedReceipt;
            if (snapshot == null || _activeTick != null
                || receipt.CanonicalGeneration != head.CanonicalGeneration
                || receipt.CompletedTick != _scheduler.CurrentTick
                || receipt.CompletedTick != head.AuthoritativeTick
                || receipt.LastExecutedSequence != _scheduler.LastExecutedSequence
                || !_journal.ContainsCommitment(
                    receipt.RequiredJournalCommitment))
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.ReceiptConflict,
                    "Host readiness does not match the exact applied journal frontier.");
            CommandPrefixAnchor cut = snapshot.Manifest.PrefixAnchor;
            if (cut.CanonicalGeneration != head.CanonicalGeneration
                || cut.MarkerOrdinal > head.FrameOrdinal)
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.ReceiptConflict,
                    "Published cut is not an ancestor of the host readiness frontier.");
            return new HostWorldActivationProof(head.CanonicalGeneration,
                snapshot.Manifest.SnapshotId, cut, receipt);
        }

    }
}
