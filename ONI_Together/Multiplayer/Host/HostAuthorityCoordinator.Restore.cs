using System;
using System.Threading;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Host.Journal;
using ONI_Together.Multiplayer.Host.Simulation;
using ONI_Together.Multiplayer.Host.Transport;

namespace ONI_Together.Multiplayer.Host
{
    public sealed partial class HostAuthorityCoordinator
    {
        private RestoredAuthorityState RestoreRuntimeLocked()
        {
            RequireRestoreGate();
            long lastScheduledTick = LastScheduledTick(_seed);
            AuthoritativeCommandJournal journal = RestoreJournal();
            HostPeerAuthorityLeaseLedger leases = RestoreLeases();
            CanonicalCutCoordinator cut = RestoreCut(leases);
            var codec = new HostAuthorityCausalOutcomeCodec(
                _configuration.Codecs.Envelope,
                _configuration.Codecs.Command,
                _configuration.Registry);
            return new RestoredAuthorityState
            {
                HostAppliedReceipt = _seed.Position.HostAppliedReceipt,
                Admission = new CommandAdmissionService(
                    new ProposalRouter(_configuration.Proposals),
                    _configuration.Registry,
                    _ports.Admission.Validator,
                    _ports.Admission.Planners),
                Sequencer = new CommandSequencer(
                    _seed.Position.CanonicalGeneration,
                    _seed.JournalPrefix.LastPublishedCommandSequence,
                    lastScheduledTick),
                Scheduler = new HostTickScheduler(
                    _seed.Position,
                    _seed.Scheduler),
                Journal = journal,
                Frames = new AuthorityFrameFactory(
                    journal,
                    _configuration.Codecs.Envelope,
                    _configuration.Codecs.Command,
                    _configuration.Codecs.TickStart,
                    _configuration.Codecs.TickCompletion,
                    _configuration.Registry),
                CausalOutcomeCodec = codec,
                Leases = leases,
                Egress = new AuthorityEgressTransaction(
                    _gate,
                    _ports.Publication.Transport,
                    _terminalFence),
                Ready = new HostReadyHandoffService(
                    leases,
                    _ports.Publication.ReadyTokens,
                    _ports.Publication.ReadyPreparedCodec,
                    _ports.Publication.ReadyCommittedCodec),
                Cut = cut,
                SessionAdmission = RestoreSessionAdmission(journal, leases),
                NativeAuthorityOrdinal = _seed.NativeAuthorityOrdinal
            };
        }

        private void RequireRestoreGate()
        {
            if (!Monitor.IsEntered(_gate.SyncRoot))
                throw new InvalidOperationException(
                    "Host authority restoration requires the transaction gate.");
        }

        private AuthoritativeCommandJournal RestoreJournal()
            => new AuthoritativeCommandJournal(
                _seed.JournalPrefix,
                _seed.Position,
                _seed.Scheduler,
                _seed.Cut,
                _seed.PostCutTail,
                _configuration.Codecs.Envelope,
                _configuration.Codecs.Command,
                _configuration.Codecs.TickStart,
                _configuration.Codecs.TickCompletion,
                _configuration.Registry);

        private HostPeerAuthorityLeaseLedger RestoreLeases()
        {
            var leases = new HostPeerAuthorityLeaseLedger();
            foreach (HostPeerAuthorityLeaseSeed lease in _seed.AuthorityLeases)
                leases.AttachPersistedLease(lease);
            return leases;
        }

        private CanonicalCutCoordinator RestoreCut(
            HostPeerAuthorityLeaseLedger leases)
        {
            var cut = new CanonicalCutCoordinator(
                _seed.Cut,
                new CanonicalCutCoordinatorRestoreInputs(
                    _seed.Snapshot,
                    leases.Snapshot(),
                    _configuration.Proposals.Fingerprint,
                    _configuration.Registry.Fingerprint));
            if (!ReferenceEquals(cut.Published, _seed.Snapshot))
            {
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.InvalidStateTransition,
                    "Persisted CUT state did not restore the exact snapshot.");
            }
            return cut;
        }

        private IP13SessionAdmissionPort RestoreSessionAdmission(
            AuthoritativeCommandJournal journal,
            HostPeerAuthorityLeaseLedger leases)
        {
            var service = new P13SessionAdmissionService(
                _gate,
                _configuration,
                _ports.Admission.P13Session,
                _ports.Admission.ReconnectCredentials,
                leases,
                ReadP13AdmissionState,
                journal.ContainsCommitment,
                new System.Action(EnsureActive));
            return new CoordinatorP13SessionAdmissionPort(this, service);
        }

        private sealed class RestoredAuthorityState
        {
            internal AppliedSimulationReceipt HostAppliedReceipt { get; set; }
            internal CommandAdmissionService Admission { get; set; }
            internal CommandSequencer Sequencer { get; set; }
            internal HostTickScheduler Scheduler { get; set; }
            internal AuthoritativeCommandJournal Journal { get; set; }
            internal AuthorityFrameFactory Frames { get; set; }
            internal HostAuthorityCausalOutcomeCodec CausalOutcomeCodec { get; set; }
            internal HostPeerAuthorityLeaseLedger Leases { get; set; }
            internal AuthorityEgressTransaction Egress { get; set; }
            internal HostReadyHandoffService Ready { get; set; }
            internal CanonicalCutCoordinator Cut { get; set; }
            internal IP13SessionAdmissionPort SessionAdmission { get; set; }
            internal int NativeAuthorityOrdinal { get; set; }
        }
    }
}
